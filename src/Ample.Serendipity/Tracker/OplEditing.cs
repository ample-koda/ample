using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Tracker.Foundations;

namespace Ample.Serendipity.Tracker;

/// <summary>The edits of the opl panel on the text of a song: a value of an operator, the connection, a preset, or the bytes of a whole sound. The twin of
/// web/lib/tracker-host/opl-editing.mjs; both are compared with spec-tests/opl/editing.json.</summary>
public static partial class OplEditing
{
    private const string Shared = "shares its line with other text: change it in the source.";
    private const string NoLines = "The block has no closing line of its own: change it in the source.";

    // the options of an operator that are numbers, and the field of the chip each one is
    private static readonly (string Option, string Field)[] Numbers =
    [
        ("ratio", "multiplier"), ("level", "level"), ("attack", "attack"), ("decay", "decay"), ("sustain", "sustain"), ("release", "release"), ("wave", "wave"),
        ("key-scale-level", "key-scale"),
    ];

    private static readonly string[] Flags = ["tremolo", "vibrato", "sustained", "scale-rate"];

    [GeneratedRegex(@"^\s*(file|preset)\s+(?=\S)")]
    private static partial Regex Source();

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\s+#")]
    private static partial Regex Hash();

    /// <summary>The part of the chip that is operator 1 to 4, as the fields are named.</summary>
    internal static string Part(int n) => (n % 2 == 1 ? "modulator" : "carrier") + (n > 2 ? "2-" : "-");

    /// <summary>Sets one value of the chip.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">Reads a song.</param>
    /// <param name="block">The block.</param>
    /// <param name="patch">The sound the block has now.</param>
    /// <param name="field">A name of <see cref="OplPatch.Fields"/>.</param>
    /// <param name="value">The value.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static (string? Text, string? Error) SetField(string text, Func<string, AmpleDocument> parse, string block, OplPatch patch, string field, int value)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(field);
        if (OnOneLine(text)) return SpreadText.Around(text, t => SetField(t, parse, block, patch, field, value));
        if (field == "feedback") return Options(text, parse, block, "voice", null, [("feedback", Number(value))]);
        if (field is "additive" or "additive2") return SetConnection(text, parse, block, OplPresets.ConnectionOf(patch.With(field, value)));
        Song song = new(text, parse, block);
        if (song.Node is null) return (null, NotThere(text, block));
        if (song.Sources(song.Close).ContainsKey("file")) return WriteSound(text, parse, block, "file \"" + patch.With(field, value).ToHex() + "\"", null);
        int n = Enumerable.Range(1, 4).FirstOrDefault(i => field.StartsWith(Part(i), StringComparison.Ordinal));
        string word = n > 0 ? field[Part(n).Length..] : string.Empty;
        string? option = Numbers.FirstOrDefault(x => x.Field == word).Option;
        bool flag = Flags.Contains(word);
        if (option is null && !flag) return (null, $"{field} is not a value of the opl block.");
        return Options(text, parse, block, "op", Number(n), [(option ?? word, flag ? value != 0 ? "on" : "off" : Number(value))]);
    }

    /// <summary>Sets how the operators are joined. The sections of operators 3 and 4 go when two operators are left, and so does a number of voices that four do not
    /// have.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">Reads a song.</param>
    /// <param name="block">The block.</param>
    /// <param name="word">The connection.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static (string? Text, string? Error) SetConnection(string text, Func<string, AmpleDocument> parse, string block, string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (OnOneLine(text)) return SpreadText.Around(text, t => SetConnection(t, parse, block, word));
        bool four = word.StartsWith("4op", StringComparison.Ordinal);
        if (!four)
        {
            (string? taken, string? error) = Without(text, parse, block, s => s.Kind == "op" && s.Label is "3" or "4");
            if (taken is null) return (null, error);
            text = taken;
        }

        return Options(text, parse, block, "voice", null, four && VoicesOf(new Song(text, parse, block)) > 9 ? [("connection", word), ("voices", "9")] : [("connection", word)]);
    }

    /// <summary>Gives the block a preset: its file and its op sections go.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">Reads a song.</param>
    /// <param name="block">The block.</param>
    /// <param name="name">The preset.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static (string? Text, string? Error) SetPreset(string text, Func<string, AmpleDocument> parse, string block, string name) =>
        OplPresets.Find(name) is { } patch ? WriteSound(text, parse, block, "preset " + name, patch) : (null, $"There is no preset {name}.");

    /// <summary>Gives the block the bytes of a sound: its preset and its op sections go.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">Reads a song.</param>
    /// <param name="block">The block.</param>
    /// <param name="patch">The sound.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static (string? Text, string? Error) SetBytes(string text, Func<string, AmpleDocument> parse, string block, OplPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        return WriteSound(text, parse, block, "file \"" + patch.ToHex() + "\"", patch);
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // the edits here work with the lines of the block: a block on one line is written over several lines first, in the same change
    private static bool OnOneLine(string text) => SpreadText.Of(text) is not null;

    // a block on one line that cannot be read (a comment between its braces) is looked for in the text
    private static string NotThere(string text, string block) =>
        Regex.IsMatch(text, @"^[ \t]*opl[ \t]+" + Regex.Escape(block) + @"\b[^\r\n{]*\{[^\r\n]*\}", RegexOptions.Multiline, TimeSpan.FromSeconds(1)) ? NoLines : $"There is no block {block}.";

    private static string Bare(string line) => Quoted().Replace(line, m => new string('"', m.Length));

    // the comment at the end of a line, with the space before it
    private static string CommentOf(string line) => Hash().Match(Bare(line)) is { Success: true } m ? line[m.Index..] : string.Empty;

    private static int IndentOf(string line) => line.Length - line.TrimStart().Length;

    private static double VoicesOf(Song song)
    {
        string? written = song.Voice?.Parameters.LastOrDefault(p => p.Name == "voices")?.Value;
        return double.TryParse(written?.Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : double.NaN;
    }

    // writes options of a section, which is made at the end of the block when it is not there
    private static (string? Text, string? Error) Options(
        string text, Func<string, AmpleDocument> parse, string block, string kind, string? label, IReadOnlyList<(string Name, string Value)> values)
    {
        foreach ((string name, string value) in values)
        {
            Song song = new(text, parse, block);
            if (song.Node is null) return (null, NotThere(text, block));
            if (song.Node.Sections.FirstOrDefault(s => s.Kind == kind && (label is null || s.Label == label)) is { } section)
            {
                text = Edits.Apply(text, [.. Sections.SetOption(song.Lines, section, name, value)]);
                continue;
            }

            if (song.Close < 0) return (null, NoLines);
            List<string> lines = [.. song.Lines];
            lines.Insert(song.Close, new string(' ', IndentOf(lines[song.Node.Line]) + 2) + kind + (label is null ? string.Empty : " " + label) + " { " + name + " " + value + " }");
            text = string.Join('\n', lines);
        }

        return (text, null);
    }

    private static (string? Text, string? Error) Without(string text, Func<string, AmpleDocument> parse, string block, Func<SectionNode, bool> goes)
    {
        while (true)
        {
            Song song = new(text, parse, block);
            if (song.Node is null) return (null, NotThere(text, block));
            if (song.Node.Sections.FirstOrDefault(goes) is not { } s) return (text, null);
            if (song.Lines[s.Line][..s.Column].Trim().Length > 0 || song.Lines[s.CloseLine][(s.CloseColumn + 1)..].Trim().Length > 0) return (null, $"{s.Path} {Shared}");
            text = string.Join('\n', song.Lines.Where((_, i) => i < s.Line || i > s.CloseLine));
        }
    }

    // `written` is the one line that says where the sound comes from. With a patch, the op sections go and what the voice section says of the sound follows it
    private static (string? Text, string? Error) WriteSound(string text, Func<string, AmpleDocument> parse, string block, string written, OplPatch? patch)
    {
        if (OnOneLine(text)) return SpreadText.Around(text, t => WriteSound(t, parse, block, written, patch));
        if (patch is not null)
        {
            (string? taken, string? error) = Without(text, parse, block, s => s.Kind == "op");
            if (taken is null) return (null, error);
            Song before = new(taken, parse, block);
            int most = patch.FourOperators ? 9 : 18;
            List<(string Name, string Value)> follow = [];
            if (before.Voice?.Parameters.Any(p => p.Name == "connection") == true) follow.Add(("connection", OplPresets.ConnectionOf(patch)));
            if (before.Voice?.Parameters.Any(p => p.Name == "feedback") == true) follow.Add(("feedback", Number(patch.Get("feedback"))));
            if (VoicesOf(before) > most) follow.Add(("voices", Number(most)));
            (string? followed, error) = Options(taken, parse, block, "voice", null, follow);
            if (followed is null) return (null, error);
            text = followed;
        }

        Song song = new(text, parse, block);
        if (song.Node is null) return (null, NotThere(text, block));
        if (song.Close < 0) return (null, NoLines);
        Dictionary<string, int> found = song.Sources(song.Close);
        List<string> lines = [.. song.Lines];
        if (found.Values.Any(i => Bare(lines[i])[..(lines[i].Length - CommentOf(lines[i]).Length)].Contains(';', StringComparison.Ordinal))) return (null, "The sound " + Shared);
        if (found.Count == 0)
        {
            lines.Insert(song.Node.Line + 1, new string(' ', IndentOf(lines[song.Node.Line]) + 2) + written);
            return (string.Join('\n', lines), null);
        }

        int at = found.TryGetValue("file", out int file) ? file : found["preset"];
        lines[at] = lines[at][..IndentOf(lines[at])] + written + CommentOf(lines[at]);
        return (string.Join('\n', lines.Where((_, i) => i == at || !found.ContainsValue(i))), null);
    }

    // a song with the block that is changed
    private sealed class Song
    {
        public Song(string text, Func<string, AmpleDocument> parse, string block)
        {
            Lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            Node = parse(text).Blocks.FirstOrDefault(b => b.Name == block);
        }

        public string[] Lines { get; }

        public BlockNode? Node { get; }

        public SectionNode? Voice => Node?.Sections.FirstOrDefault(s => s.Kind == "voice");

        // the line of the closing brace, or -1 (also for a block on one line)
        public int Close => Node is null || Node.CloseLine <= Node.Line || Bare(Lines[Node.Line]).Contains('}', StringComparison.Ordinal) ? -1 : Node.CloseLine;

        // the lines of the options `file` and `preset` of the block itself
        public Dictionary<string, int> Sources(int close)
        {
            Dictionary<string, int> found = new(StringComparer.Ordinal);
            for (int i = (Node?.Line ?? 0) + 1; i < close; i++)
            {
                if (Node!.Sections.Any(s => s.Line <= i && i <= s.CloseLine)) continue;
                if (Source().Match(Lines[i]) is { Success: true } m) found[m.Groups[1].Value] = i;
            }

            return found;
        }
    }
}
