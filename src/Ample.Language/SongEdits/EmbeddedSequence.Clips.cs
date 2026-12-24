using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The edits of the clips of a sequence that is kept in the song, as the Playlist makes them: a clip is found by its place among the clip lines of the playlist part, which is the
/// order of <see cref="SequenceFile.Clips"/>. Only the words that change are written again; the rest of the line and of the song stays as it is.
/// </summary>
public static partial class EmbeddedSequence
{
    private static IEnumerable<KeyValuePair<string, SongEditRule>> ClipRules =>
    [
        new("kept.clip-set", (text, op, c) => SetClip(text, c.Parse, op.Text("block"), op.Whole("index"), op.WholeOrNull("at"), op.WholeOrNull("bars"), op.TextOrNull("pattern"),
            op.WholeOrNull("track"))),
        new("kept.clip-remove", (text, op, c) => RemoveClip(text, c.Parse, op.Text("block"), op.Whole("index"))),
        new("kept.clip-add", (text, op, c) => AddClip(text, c.Parse, op.Text("block"), op.Text("pattern"), op.Whole("track"), op.Whole("at"), op.Whole("bars"))),
    ];

    /// <summary>Gives a clip another place, length or pattern; what is null stays.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser of the project.</param>
    /// <param name="block">The sequencer block.</param>
    /// <param name="index">The clip (its place among the clips).</param>
    /// <param name="at">The first bar inside the sequence (from 1), or null.</param>
    /// <param name="bars">The length in bars, or null.</param>
    /// <param name="pattern">The pattern, or null.</param>
    /// <param name="track">The track, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SetClip(
        string text, Func<string, AmpleDocument> parse, string block, int index, int? at = null, int? bars = null, string? pattern = null, int? track = null) =>
        Clips(text, parse, block, SequenceEdits.PlaceProblem(at, bars, track), playlist =>
    {
        if (index < 0 || index >= playlist.Clips.Count || (pattern is not null && !playlist.Patterns.Contains(pattern))) return null;
        string line = playlist.Lines[playlist.Clips[index]];
        if ((at is not null && !AtWord().IsMatch(line)) || (bars is not null && !ForWord().IsMatch(line))) return null;
        if (at is { } a) line = AtWord().Replace(line, "at=" + a.ToString(CultureInfo.InvariantCulture), 1);
        if (bars is { } b) line = ForWord().Replace(line, "for=" + b.ToString(CultureInfo.InvariantCulture), 1);
        if (track is { } t)
        {
            string word = "track=" + t.ToString(CultureInfo.InvariantCulture);
            // a clip that does not say its track is on the first one: the word comes behind the pattern
            line = TrackWord().IsMatch(line) ? TrackWord().Replace(line, word, 1) : PatternWord().Replace(line, m => m.Value + " " + word, 1);
        }

        if (pattern is not null) line = PatternWord().Replace(line, m => m.Groups[1].Value + pattern, 1);
        playlist.Lines[playlist.Clips[index]] = line;
        return playlist.Lines;
    });

    /// <summary>Takes a clip out.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser of the project.</param>
    /// <param name="block">The sequencer block.</param>
    /// <param name="index">The clip.</param>
    /// <returns>The result.</returns>
    public static SongEditResult RemoveClip(string text, Func<string, AmpleDocument> parse, string block, int index) => Clips(text, parse, block, null, playlist =>
    {
        if (index < 0 || index >= playlist.Clips.Count) return null;
        playlist.Lines.RemoveAt(playlist.Clips[index]);
        return playlist.Lines;
    });

    /// <summary>Puts a new clip after the last clip, or right under the playlist line.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser of the project.</param>
    /// <param name="block">The sequencer block.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="track">The track.</param>
    /// <param name="at">The first bar inside the sequence (from 1).</param>
    /// <param name="bars">The length in bars.</param>
    /// <returns>The result.</returns>
    public static SongEditResult AddClip(string text, Func<string, AmpleDocument> parse, string block, string pattern, int track, int at, int bars) =>
        Clips(text, parse, block, SequenceEdits.PlaceProblem(at, bars, track), playlist =>
    {
        if (!playlist.Patterns.Contains(pattern)) return null;
        int after = playlist.Clips.Count > 0 ? playlist.Clips[^1] : playlist.Head;
        string line = playlist.Lines[after], indent = line[..IndentOf(line)] + (playlist.Clips.Count > 0 ? string.Empty : "  ");
        playlist.Lines.Insert(after + 1, string.Create(CultureInfo.InvariantCulture, $"{indent}clip {pattern} track={track} at={at} for={bars}"));
        return playlist.Lines;
    });

    // the lines of the song, the line of the last playlist, the lines of the clips in order, and the patterns a clip can name (another name would stop the build)
    private sealed record Playlist(List<string> Lines, int Head, List<int> Clips, HashSet<string> Patterns);

    private static SongEditResult Clips(string text, Func<string, AmpleDocument> parse, string block, string? problem, Func<Playlist, List<string>?> edit)
    {
        string? refused = null;
        SongEditResult result = OfBlock(text, parse, block, part =>
        {
            if (part.Open < 0) return null;
            Playlist playlist = PlaylistOf([.. part.Lines], part);
            refused = playlist.Head < 0 ? "This sequencer has no playlist to put the clip in." : problem;
            if (refused is null && edit(playlist) is { } lines) return string.Join('\n', lines);
            refused ??= $"{block}: that clip cannot be changed here.";
            return string.Join('\n', part.Lines);
        });
        return refused is null ? result : SongEditResult.Refuse(refused);
    }

    // as SequenceFile reads the lines: a line without an indent of its own ends or starts the playlist, a row of a pattern may be called clip
    private static Playlist PlaylistOf(List<string> lines, Part part)
    {
        int own = IndentOf(part.Lines[part.Open]) + 2, head = -1;
        bool inside = false;
        List<int> clips = [];
        HashSet<string> patterns = new(StringComparer.Ordinal);
        for (int i = part.Open + 1; i < part.Close; i++)
        {
            string line = part.Lines[i].Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            string[] words = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            string word = words[0];
            if (IndentOf(part.Lines[i]) <= own)
            {
                inside = word == "playlist";
                if (inside) head = i;
                if (word == "pattern" && words.Length > 1) patterns.Add(words[1]);
            }
            else if (inside && word == "clip")
            {
                clips.Add(i);
            }
        }

        return new Playlist(lines, head, clips, patterns);
    }

    [GeneratedRegex(@"\bat=\d+")]
    private static partial Regex AtWord();

    [GeneratedRegex(@"\bfor=\d+")]
    private static partial Regex ForWord();

    [GeneratedRegex(@"\btrack=\d+")]
    private static partial Regex TrackWord();

    [GeneratedRegex(@"^(\s*clip\s+)\S+")]
    private static partial Regex PatternWord();
}
