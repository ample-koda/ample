using System.Globalization;
using System.Runtime.CompilerServices;
using Ample.Tracker;

namespace Ample.Language;

/// <summary>Where something of a module stands.</summary>
/// <param name="File">The file in the project, or null for this song.</param>
/// <param name="At">The place, counted from 1.</param>
public sealed record TrackerDefinition(string? File, Location At);

/// <summary>
/// The help of the editors at a tracker block: completion, help text, going to a definition, renaming and the colours inside <c>source { }</c>, and the lines that name channels,
/// instruments and orders of the module. What stands inside the text is answered by the tracker itself (<see cref="TrackerText"/>); this puts its answers at the place in the song.
/// Every editor (the native Studio, the web editor, VS Code, Visual Studio) comes here through <see cref="Queries"/>. Lines and columns count from 1.
/// </summary>
public static partial class TrackerLanguage
{
    // the music of a block, read once: a block belongs to one parse of the song
    private static readonly ConditionalWeakTable<BlockNode, Kept> Known = [];

    // a sample file that nobody opens here: a file without bytes lets the core read the text with a silent sample (null would refuse the text)
    internal static readonly TrackerSampleBytes Silent = new(default, string.Empty);

    /// <summary>Whether a line belongs to the text of a module that is kept in the song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <returns>True when it does.</returns>
    public static bool InSource(AmpleDocument doc, int line) => SourceAt(doc, line) is not null;

    /// <summary>The words of every module text in the song with their kinds, for the colours. A word never goes over the end of a line. Lines and columns count from 0.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>The words, in the order of the song.</returns>
    public static IEnumerable<(int Line, int Column, int Length, TrackerTokenKind Kind)> Tokens(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type == "tracker"))
        {
            if (TrackerSource.Of(doc, block) is not { } source) continue;
            foreach (TrackerToken word in TrackerText.Tokens(source.Text))
            {
                Location at = source.At(new TextSpan(word.Start, word.Length));
                if (at.EndCol > at.Col) yield return (at.Line - 1, at.Col - 1, at.EndCol - at.Col, word.Kind);
            }
        }
    }

    /// <summary>The help text at a place, or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The text, in Markdown.</returns>
    public static string? HoverAt(AmpleDocument doc, int line, int col)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (SourceAt(doc, line) is { } source)
        {
            return TrackerText.Hover(source.Text, source.Offset(line - 1, col - 1)) is { } help ? $"`{help.Title}`\n\n{help.Body}" : null;
        }

        if (StatementAt(doc, line, col) is not { } s || col < s.ValueAt || MusicOf(doc, s.Block) is not { } music) return null;
        return s.Name switch
        {
            "start" or "stop" => OrderHelp(doc, s, music),
            "tempo" or "speed" => TempoHelp(music),
            "subsong" when Subsong(s.Block, music) is { } n => SequenceName(music, n),
            _ when TrackerRouting.Parameters.Contains(s.Name) || s.Name == "instrument" => ItemAt(s, col) is { } item ? ItemHelp(music, item) : null,
            _ => null,
        };
    }

    /// <summary>Where the thing named at a place stands: the file of a <c>file</c> line, the channel or instrument of a list, the pattern of an order.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The place, or null.</returns>
    public static TrackerDefinition? DefinitionAt(AmpleDocument doc, int line, int col)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (SourceAt(doc, line) is { } source)
        {
            if (MusicOf(doc, source.Block) is not { Map: { } map } inline) return null;
            return Target(doc, source.Block, inline, InText(inline, map, source.Offset(line - 1, col - 1)));
        }

        if (StatementAt(doc, line, col) is not { } s || col < s.ValueAt || col > s.End) return null;
        if (s.Name == "file")
        {
            string path = s.Value.Trim('"').Trim();
            return path.Length == 0 ? null : new TrackerDefinition(path, new Location(1, 1, 1));
        }

        if (MusicOf(doc, s.Block) is not { } music) return null;
        Thing? thing = s.Name switch
        {
            "start" or "stop" => Order(s.Value, out int order, out _) && PatternOf(s.Block, music, order) is { } pattern ? new Thing(Kind.Pattern, pattern) : null,
            "subsong" => Subsong(s.Block, music) is { } n ? new Thing(Kind.Sequence, n + 1) : null,
            _ when TrackerRouting.Parameters.Contains(s.Name) || s.Name == "instrument" => ItemAt(s, col) is { } item ? First(music, item) : null,
            _ => null,
        };
        return Target(doc, s.Block, music, thing);
    }

    /// <summary>The music of a block, or null when it has none that can be read.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The music.</returns>
    public static TrackerScore? MusicOf(AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        return Known.GetValue(block, b => new Kept(Read(doc, b))).Music;
    }

    // where only the texts of a project can be read (the browser sends them along): a .ampletracker text, never a module file
    internal static TrackerScore? FromText(BlockNode block, Func<string, string?> read)
    {
        string path = FileOf(block);
        return path.Length > 0 && read(path) is { } text && TrackerText.LooksLike(text) ? TrackerScore.OfText(text, path) : null;
    }

    private static TrackerScore? Read(AmpleDocument doc, BlockNode block)
    {
        Func<BlockNode, TrackerScore?>? project = doc.TrackerMusic;
        if (TrackerSource.Of(doc, block) is { } source)
        {
            return TrackerScore.OfText(source.Text, null) with { Play = () => project?.Invoke(block)?.Play?.Invoke() };
        }

        return project?.Invoke(block);
    }

    private static TrackerSource? SourceAt(AmpleDocument doc, int line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return TrackerAt(doc, line) is { } block && TrackerSource.Of(doc, block) is { } source && source.Holds(line - 1) ? source : null;
    }

    private static BlockNode? TrackerAt(AmpleDocument doc, int line) =>
        doc.Blocks.FirstOrDefault(b => b.Type == "tracker" && b.Line <= line - 1 && (b.CloseLine < 0 ? line <= doc.Lines.Count : b.CloseLine >= line - 1));

    // the statement of a tracker block at a place; it is read from the line itself, so it is there while the person still writes it
    private static Statement? StatementAt(AmpleDocument doc, int line, int col)
    {
        if (TrackerAt(doc, line) is not { } block || line > doc.Lines.Count) return null;
        string raw = doc.Lines[line - 1];
        int start = 0, end = raw.Length, caret = Math.Clamp(col - 1, 0, raw.Length);
        bool quoted = false;
        // The statement is found by the rule of the song language, as the parser splits the line. The lists inside it (Pieces below, TrackerRouting.Split)
        // have no escape, so a name that ends in a backslash ends in two places for the two; such a name is never written by the tracker.
        for (int i = 0; i < raw.Length; i++)
        {
            if (Quotes.EscapeFrom4(raw, ref i, quoted)) continue;
            char c = raw[i];
            if (c == '"') quoted = !quoted;
            if (quoted) continue;
            bool comment = c == '#' && (i == 0 || raw[i - 1] is ' ' or '\t');
            if (c is not (';' or '{' or '}') && !comment) continue;
            if (i >= caret)
            {
                end = i;
                break;
            }

            if (comment) return null;
            start = i + 1;
        }

        while (start < end && raw[start] is ' ' or '\t') start++;
        int word = start;
        while (word < end && (char.IsAsciiLetterOrDigit(raw[word]) || raw[word] == '-')) word++;
        if (word == start || word >= raw.Length || raw[word] is not (' ' or '\t')) return null;
        int value = word;
        while (value < end && raw[value] is ' ' or '\t') value++;
        return new Statement(block, raw[start..word], raw, value + 1, end + 1);
    }

    // the item of a list under a place: what stands between the spaces, plus signs and equals signs
    private static TrackerItem? ItemAt(Statement s, int col)
    {
        foreach ((int from, int to) in Pieces(s))
        {
            if (col - 1 < from || col - 1 > to) continue;
            string piece = s.Raw[from..to];
            if (s.Name == "instrument") return TrackerRouting.ItemOf("ins:" + piece);
            if (s.Name == "controls") return Follows(piece);
            if (s.Name == "note-channels") return piece.StartsWith("ins", StringComparison.OrdinalIgnoreCase) ? TrackerRouting.ItemOf("ins:" + piece[3..].TrimStart(':')) : null;
            if (Opens(s, to)) return null;      // lane3 of lane3=ins:4
            return TrackerRouting.ItemOf(piece) ?? (piece.Contains('"', StringComparison.Ordinal) ? null : TrackerRouting.ItemOf($"\"{piece}\""));
        }

        return null;
    }

    // volume:3, pan:3 and macro:3 follow a channel
    private static TrackerItem? Follows(string piece)
    {
        string[] words = piece.Split(':');
        return words.Length == 2 && words[0].ToLowerInvariant() is "volume" or "pan" or "macro" ? TrackerRouting.ItemOf(words[1]) : null;
    }

    private static bool Opens(Statement s, int to) => to < s.Raw.Length && s.Raw[to] == '=';

    private static IEnumerable<(int From, int To)> Pieces(Statement s)
    {
        int from = s.ValueAt - 1;
        bool quoted = false;
        for (int i = from; i < s.End; i++)
        {
            bool over = i >= s.End - 1;
            // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
            if (!over && s.Raw[i] == '"') quoted = !quoted;
            if (!over && (quoted || s.Raw[i] is not (' ' or '\t' or '+' or '='))) continue;
            if (i > from) yield return (from, i);
            from = i + 1;
        }
    }

    // an order, or order:row
    private static bool Order(string value, out int order, out int row)
    {
        string text = value.Trim('"').Trim();
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        row = 0;
        return int.TryParse(colon < 0 ? text : text[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out order)
            && (colon < 0 || int.TryParse(text[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out row));
    }

    // the sequence a block plays, counted from 0: a number or a name
    private static int? Subsong(BlockNode block, TrackerScore music)
    {
        string text = Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == "subsong")?.Value ?? "0").Trim().Trim('"').Trim();
        int count = music.Module.Sequences.Length;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return n < count ? n : null;
        int[] named = [.. Enumerable.Range(0, count).Where(i => music.Module.Sequences[i].Name == text)];
        return named.Length == 1 ? named[0] : null;
    }

    private static int? PatternOf(BlockNode block, TrackerScore music, int order)
    {
        if (Subsong(block, music) is not { } sequence) return null;
        ushort[] orders = [.. music.Module.Sequences[sequence].Orders];
        return order < orders.Length && orders[order] < music.Module.Patterns.Length ? orders[order] : null;
    }

    private static Thing? First(TrackerScore music, TrackerItem item)
    {
        bool instrument = TrackerRouting.IsInstrument(item);
        if (item.Kind is TrackerItemKind.All or TrackerItemKind.Rest) return null;
        IReadOnlyList<string> names = instrument ? music.Instruments : music.Channels;
        int number = item.Name.Length == 0 ? item.From : 1 + names.ToList().IndexOf(item.Name);
        if (number < 1 || number > names.Count) return null;
        return new Thing(!instrument ? Kind.Channel : music.Module.ByInstruments ? Kind.Instrument : Kind.Sample, number);
    }

    // what a place inside a text points at: the pattern of an order, the instrument of a cell, the sample of an instrument
    private static Thing? InText(TrackerScore music, TrackerTextMap map, int offset)
    {
        TrackerPlace place = map.PlaceAt(offset);
        string text = music.Text!;
        int from = offset, to = offset;
        while (from > 0 && char.IsAsciiDigit(text[from - 1])) from--;
        while (to < text.Length && char.IsAsciiDigit(text[to])) to++;
        if (to == from || !int.TryParse(text.AsSpan(from, to - from), NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return null;
        if (place.Row >= 0)
        {
            bool instrument = map.SpanOfCell(place.Pattern, place.Row, place.Channel, TrackerColumn.Instrument) is { } cell && cell.Start <= from && to <= cell.Start + cell.Length;
            return instrument && number > 0 ? new Thing(music.Module.ByInstruments ? Kind.Instrument : Kind.Sample, number) : null;
        }

        if (place.Field == "sequence" && place.Order >= 0) return new Thing(Kind.Pattern, number);
        string before = text[..from].TrimEnd(' ');
        return before.EndsWith(" sample", StringComparison.Ordinal) ? new Thing(Kind.Sample, number) : null;
    }

    private static TrackerDefinition? Target(AmpleDocument doc, BlockNode block, TrackerScore music, Thing? thing)
    {
        if (thing is not { } what) return null;
        if (music.Map is not { } map) return music.File is null ? null : new TrackerDefinition(music.File, new Location(1, 1, 1));
        if (SpanOf(map, what) is not { } span) return null;
        if (music.File is null) return TrackerSource.Of(doc, block) is { } source ? new TrackerDefinition(null, source.At(span)) : null;
        return new TrackerDefinition(music.File, InFile(music.Text!, span));
    }

    /// <summary>A span of a text as a line and columns, counted from 1; it ends with the line on which it begins.</summary>
    /// <param name="text">The text.</param>
    /// <param name="span">The span.</param>
    /// <returns>The place.</returns>
    public static Location InFile(string text, TextSpan span)
    {
        ArgumentNullException.ThrowIfNull(text);
        int start = span.Start == 0 ? 0 : text.LastIndexOf('\n', span.Start - 1) + 1, stop = text.IndexOf('\n', span.Start);
        if (stop < 0) stop = text.Length;
        if (stop > span.Start && text[stop - 1] == '\r') stop--;
        return new Location(1 + text.AsSpan(0, span.Start).Count('\n'), span.Start - start + 1, Math.Min(stop, span.Start + span.Length) - start + 1);
    }

    private static TextSpan? SpanOf(TrackerTextMap map, Thing thing) => thing.Kind switch
    {
        Kind.Channel => map.SpanOfChannel(thing.Number),
        Kind.Instrument => map.SpanOfInstrument(thing.Number),
        Kind.Sample => map.SpanOfSample(thing.Number),
        Kind.Pattern => map.SpanOfPattern(thing.Number),
        _ => map.SpanOfSequence(thing.Number - 1),
    };

    private enum Kind
    {
        Channel,
        Instrument,
        Sample,
        Pattern,
        Sequence,
    }

    // a numbered thing of a module, with the number the text writes
    private readonly record struct Thing(Kind Kind, int Number);

    // a statement on a line: the columns of its value count from 1, End is behind it
    private sealed record Statement(BlockNode Block, string Name, string Raw, int ValueAt, int End)
    {
        public string Value => Raw[(ValueAt - 1)..Math.Max(ValueAt - 1, End - 1)].Trim();
    }

    private sealed record Kept(TrackerScore? Music);
}
