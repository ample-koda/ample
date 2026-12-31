using System.Globalization;
using Ample.Tracker;

namespace Ample.Language;

/// <summary>What a rename of a channel, an instrument, a sample, a pattern or a sequence changes, or why it cannot be done.</summary>
/// <param name="Song">The changes of the song.</param>
/// <param name="File">The tracker file that changes too, as a path in the project, or null.</param>
/// <param name="InFile">The changes of that file.</param>
/// <param name="Error">The refusal, or null.</param>
public sealed record TrackerRename(IReadOnlyList<TextEdit> Song, string? File, IReadOnlyList<TextEdit> InFile, string? Error);

/// <content>
/// A name of the module stands at one place in its text and, for channels, instruments and sequences, in the lists of every block that plays it. A rename changes all of them; a word
/// that only looks the same is not touched.
/// </content>
public static partial class TrackerLanguage
{
    /// <summary>The name at a place that can be renamed, without its quotes, or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The name and where it stands.</returns>
    public static (string Name, Location At)? NameAt(AmpleDocument doc, int line, int col) => Symbol(doc, line, col) is { } s ? (s.Word, s.At) : null;

    /// <summary>The name at a place of a tracker file that can be renamed, without its quotes, or null.</summary>
    /// <param name="text">The text of the file.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The name and where it stands.</returns>
    public static (string Name, Location At)? NameInFile(string text, int line, int col)
    {
        TrackerScore music = TrackerScore.OfText(text, null);
        return InStatement(music, OffsetOf(text, line, col)) is { } found ? (Plain(text, found.Span), InFile(text, Inner(found.Span))) : null;
    }

    /// <summary>Renames what stands at a place of a song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <param name="newName">The new name, without quotes.</param>
    /// <returns>The changes, or null when no name of a module stands there.</returns>
    public static TrackerRename? Rename(AmpleDocument doc, int line, int col, string newName)
    {
        ArgumentNullException.ThrowIfNull(newName);
        if (Symbol(doc, line, col) is not { } symbol) return null;
        TrackerScore music = symbol.Music;
        if (music.Map is null || music.Text is null) return Refuse($"The name stands in the module file \"{music.File}\". Make the module editable first (Edit in the Tracker editor).");
        if (Problem(newName) is { } wrong) return Refuse(wrong);
        BlockNode[] players = music.File is null ? [symbol.Block] : [.. doc.Blocks.Where(b => b.Type == "tracker" && TrackerSource.Of(doc, b) is null && FileOf(b) == music.File)];
        List<TextEdit> song = [];
        if (Lists(doc, players, music, symbol.What, symbol.Word, newName, song) is { } refusal) return Refuse(refusal);
        if (TrackerScore.NameIn(music.Text, SpanOf(music.Map, symbol.What)) is not { } name) return Refuse("The text of the module has no name there.");
        if (music.File is not null) return new TrackerRename(song, music.File, [Edit(InFile(music.Text, Inner(name)), newName)], null);
        song.Add(Edit(TrackerSource.Of(doc, symbol.Block)!.At(Inner(name)), newName));
        return new TrackerRename([.. song.OrderBy(e => e.StartLine).ThenBy(e => e.StartCol)], null, [], null);
    }

    /// <summary>Renames what stands at a place of a tracker file.</summary>
    /// <param name="text">The text of the file.</param>
    /// <param name="file">Its path in the project.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <param name="newName">The new name, without quotes.</param>
    /// <returns>The changes of the file, or null when no name stands there. The songs that play the file are changed with <see cref="RenameInSong"/>.</returns>
    public static TrackerRename? RenameInFile(string text, string file, int line, int col, string newName)
    {
        ArgumentNullException.ThrowIfNull(newName);
        TrackerScore music = TrackerScore.OfText(text, file);
        if (InStatement(music, OffsetOf(text, line, col)) is not { } found) return null;
        return Problem(newName) is { } wrong ? Refuse(wrong) : new TrackerRename([], file, [Edit(InFile(text, Inner(found.Span)), newName)], null);
    }

    /// <summary>The changes of the lists of a song when a name in a tracker file is renamed.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="text">The text of the file before the change.</param>
    /// <param name="file">Its path in the project.</param>
    /// <param name="line">The line of the name in the file.</param>
    /// <param name="col">The column.</param>
    /// <param name="newName">The new name.</param>
    /// <returns>The changes, or the reason why the song would no longer know which one is meant.</returns>
    public static EditResult RenameInSong(AmpleDocument doc, string text, string file, int line, int col, string newName)
    {
        ArgumentNullException.ThrowIfNull(doc);
        TrackerScore music = TrackerScore.OfText(text, file);
        if (InStatement(music, OffsetOf(text, line, col)) is not { } found) return new EditResult([], null);
        BlockNode[] players = [.. doc.Blocks.Where(b => b.Type == "tracker" && TrackerSource.Of(doc, b) is null && FileOf(b) == file)];
        List<TextEdit> song = [];
        return Lists(doc, players, music, found.What, Plain(text, found.Span), newName, song) is { } refusal ? new EditResult([], refusal) : new EditResult(song, null);
    }

    private static TrackerRename Refuse(string why) => new([], null, [], why);

    private static string? Problem(string name) =>
        name.Trim().Length == 0 ? "A name needs at least one character."
        : name.IndexOfAny(['"', '\\']) >= 0 || name.Any(char.IsControl) ? "A name cannot have quotes, backslashes or line breaks: the lists of the song write it between quotes."
        : null;

    private static string FileOf(BlockNode block) =>
        Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == "file")?.Value ?? string.Empty).Trim().Trim('"').Trim();

    private static TextEdit Edit(Location at, string text) => new(at.Line, at.Col, at.Line, at.EndCol, text);

    private static TextSpan Inner(TextSpan quoted) => new(quoted.Start + 1, quoted.Length - 2);

    private static string Plain(string text, TextSpan quoted) => text.Substring(quoted.Start + 1, quoted.Length - 2);

    // the name of a statement of the text at a place; the caret may stand on the quotes
    private static (Thing What, TextSpan Span)? InStatement(TrackerScore music, int offset)
    {
        TrackerPlace place = music.Map!.PlaceAt(offset);
        Thing? what = place.Pattern >= 0 ? new Thing(Kind.Pattern, place.Pattern)
            : place.Field == "sequence" && place.Sequence >= 0 ? new Thing(Kind.Sequence, place.Sequence + 1)
            : NumberOf(place.Field, "channel ") is { } channel ? new Thing(Kind.Channel, channel)
            : NumberOf(place.Field, "instrument ") is { } instrument ? new Thing(Kind.Instrument, instrument)
            : NumberOf(place.Field, "sample ") is { } sample ? new Thing(Kind.Sample, sample) : null;
        if (what is not { } thing || TrackerScore.NameIn(music.Text!, SpanOf(music.Map, thing)) is not { } name) return null;
        return offset >= name.Start && offset <= name.Start + name.Length ? (thing, name) : null;
    }

    private static int? NumberOf(string? field, string word) =>
        field is not null && field.StartsWith(word, StringComparison.Ordinal) && int.TryParse(field.AsSpan(word.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;

    private static Found? Symbol(AmpleDocument doc, int line, int col)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (SourceAt(doc, line) is { } source)
        {
            if (MusicOf(doc, source.Block) is not { Map: not null } inline || InStatement(inline, source.Offset(line - 1, col - 1)) is not { } found) return null;
            return new Found(source.Block, inline, found.What, Plain(source.Text, found.Span), source.At(Inner(found.Span)));
        }

        if (StatementAt(doc, line, col) is not { } s || col < s.ValueAt || MusicOf(doc, s.Block) is not { } music) return null;
        if (s.Name == "subsong")
        {
            string text = s.Value;
            if (text.Length < 3 || text[0] != '"' || Subsong(s.Block, music) is not { } n || music.Module.Sequences[n].Name != text[1..^1]) return null;
            return new Found(s.Block, music, new Thing(Kind.Sequence, n + 1), text[1..^1], new Location(line, s.ValueAt + 1, s.ValueAt + text.Length - 1));
        }

        if (!TrackerRouting.Parameters.Contains(s.Name) || ItemAt(s, col) is not { Name.Length: > 0 } item || First(music, item) is not { } what) return null;
        (int from, int to) = Pieces(s).First(p => col - 1 >= p.From && col - 1 <= p.To);
        int start = s.Raw.IndexOf(item.Name, from, to - from, StringComparison.Ordinal);
        return start < 0 ? null : new Found(s.Block, music, what, item.Name, new Location(line, start + 1, start + 1 + item.Name.Length));
    }

    // the lists that write the name; a refusal when a list would no longer say which one it means
    private static string? Lists(AmpleDocument doc, IReadOnlyList<BlockNode> players, TrackerScore music, Thing what, string old, string name, List<TextEdit> edits)
    {
        IReadOnlyList<string> names = what.Kind switch
        {
            Kind.Channel => music.Channels,
            Kind.Instrument when music.Module.ByInstruments => music.Instruments,
            Kind.Sample when !music.Module.ByInstruments => music.Instruments,
            Kind.Sequence => [.. music.Module.Sequences.Select(s => s.Name)],
            _ => [],
        };
        if (old == name || names.Count(n => n == old) != 1) return null;       // a name that is there twice is not in a list that can be played
        foreach (BlockNode block in players)
        {
            foreach (Parameter p in block.Parameters.Where(p => p.Line >= 0 && (what.Kind == Kind.Sequence ? p.Name == "subsong" : TrackerRouting.Parameters.Contains(p.Name))))
            {
                for (int line = p.Line; line <= Math.Min(p.EndLine, doc.Lines.Count - 1); line++) InLine(doc, line, p.Name, what, old, name, edits);
            }
        }

        return edits.Count > 0 && names.Contains(name) ? $"The module already has \"{name}\", and a list of the song names \"{old}\": it would no longer say which one it means." : null;
    }

    private static void InLine(AmpleDocument doc, int line, string parameter, Thing what, string old, string name, List<TextEdit> edits)
    {
        string raw = doc.Lines[line];
        int word = WordOf(raw, parameter);
        if (word < 0 || StatementAt(doc, line + 1, word + parameter.Length + 2) is not { } s || s.Name != parameter) return;
        if (what.Kind == Kind.Sequence)
        {
            if (s.Value == $"\"{old}\"" || s.Value == old) edits.Add(new TextEdit(line + 1, s.ValueAt, line + 1, s.ValueAt + s.Value.Length, $"\"{name}\""));
            return;
        }

        // the quotes around a whole value: one channel, without quotes as well
        if (s.Value == old && what.Kind == Kind.Channel && parameter is "mute" or "solo")
        {
            edits.Add(new TextEdit(line + 1, s.ValueAt, line + 1, s.ValueAt + old.Length, $"\"{name}\""));
            return;
        }

        foreach ((int from, int to) in Pieces(s))
        {
            if (Opens(s, to) || TrackerRouting.ItemOf(raw[from..to]) is not { } item || item.Name != old) continue;
            if (TrackerRouting.IsInstrument(item) != (what.Kind != Kind.Channel)) continue;
            edits.Add(new TextEdit(line + 1, to - old.Length, line + 1, to, name));
        }
    }

    // where a parameter stands on a line: as the first word of a statement
    private static int WordOf(string raw, string parameter)
    {
        bool quoted = false, first = true;
        for (int i = 0; i < raw.Length; i++)
        {
            if (Quotes.EscapeFrom4(raw, ref i, quoted)) continue;
            char c = raw[i];
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            if (first && raw.AsSpan(i).StartsWith(parameter, StringComparison.Ordinal) && i + parameter.Length < raw.Length && raw[i + parameter.Length] is ' ' or '\t') return i;
            if (c is ';' or '{') first = true;
            else if (c is not (' ' or '\t')) first = false;
        }

        return -1;
    }

    private sealed record Found(BlockNode Block, TrackerScore Music, Thing What, string Word, Location At);
}
