using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>A word of the song and its value.</summary>
internal sealed class SongPair
{
    /// <summary>Makes it.</summary>
    internal SongPair(string key, string value)
    {
        Key = key;
        Value = value;
    }

    /// <summary>The word, such as <c>tempo</c>.</summary>
    internal string Key { get; }

    /// <summary>Its value as it is written.</summary>
    internal string Value { get; set; }
}

/// <summary>What each statement of a text says when it is written anew. Two modules differ in the statements whose lines differ.</summary>
internal static class Statements
{
    /// <summary>Every kind of statement, in the order of a new text.</summary>
    internal static readonly string[] Kinds =
    [
        "tracker", "title", "artist", "made-with", "origin", "format", "profile", "song", "flags", "message", "channel", "sample", "instrument", "pattern", "sequence", "tuning",
        "plugin", "macros", "midi-map", "history", "chunk", "raw-periods",
    ];

    /// <summary>The kinds that are there once.</summary>
    internal static readonly string[] Single =
        ["title", "artist", "made-with", "origin", "format", "profile", "flags", "message", "macros", "midi-map", "history"];

    /// <summary>The kinds with a number.</summary>
    internal static readonly string[] Numbered = ["channel", "sample", "instrument", "pattern", "sequence", "tuning", "plugin", "raw-periods"];

    /// <summary>The lowest number of a kind.</summary>
    internal static int First(string kind) => kind == "pattern" || kind == "raw-periods" ? 0 : 1;

    /// <summary>The highest number of a kind.</summary>
    internal static int Last(TrackerModule m, string kind) => kind switch
    {
        "channel" => m.Channels.Length,
        "sample" => m.Samples.Length,
        "instrument" => m.Instruments.Length,
        "sequence" => m.Sequences.Length,
        "tuning" => m.Tunings.Length,
        "plugin" => m.Plugins.Length == 0 ? 0 : m.Plugins[m.Plugins.Length - 1].Slot,
        _ => m.Patterns.Length - 1,
    };

    private static int TempoOf(TrackerModule m) => m.Sequences.Length > 0 ? m.Sequences[0].Tempo : 1250000;

    private static int SpeedOf(TrackerModule m) => m.Sequences.Length > 0 ? m.Sequences[0].Speed : 6;

    /// <summary>The values of the song that are written, by word; the flags are not among them.</summary>
    internal static List<SongPair> Song(TrackerModule m)
    {
        List<SongPair> pairs = [];
        foreach (string line in SongWriter.Song(m.Profile, TempoOf(m), SpeedOf(m)))
        {
            if (line.StartsWith("flags", StringComparison.Ordinal)) continue;
            string[] words = line.Replace("  ", " ", StringComparison.Ordinal).Split(' ');
            for (int i = 0; i + 1 < words.Length; i += 2) pairs.Add(new SongPair(words[i], words[i + 1]));
        }

        return pairs;
    }

    /// <summary>The line of the flags; empty when all are as usual.</summary>
    internal static string Flags(TrackerModule m)
    {
        foreach (string line in SongWriter.Song(m.Profile, TempoOf(m), SpeedOf(m)))
        {
            if (line.StartsWith("flags", StringComparison.Ordinal)) return line;
        }

        return "";
    }

    private static List<string> OrNothing(string line) => line.Length == 0 ? [] : [line];

    /// <summary>The lines of a statement that is there once; none when it says nothing.</summary>
    internal static List<string> Once(TrackerModule m, string kind)
    {
        TrackerProfile p = m.Profile;
        switch (kind)
        {
            case "title":
                return OrNothing(m.Title.Length > 0 ? "title " + Lexer.Quoted(m.Title) : "");
            case "artist":
                return OrNothing(m.Artist.Length > 0 ? "artist " + Lexer.Quoted(m.Artist) : "");
            case "made-with":
                string saved = m.SavedWith.Length > 0 ? " saved-with " + Lexer.Quoted(m.SavedWith) : "";
                return OrNothing(m.MadeWith.Length > 0 || saved.Length > 0 ? "made-with " + Lexer.Quoted(m.MadeWith) + saved : "");
            case "origin":
                return m.Provenance is null ? [] : [SongWriter.Origin(m.Provenance)];
            case "format":
                return ["format " + TextWords.Formats[(int)p.Format]];
            case "profile":
                return [SongWriter.Profile(p)];
            case "flags":
                return OrNothing(Flags(m));
            case "message":
                return m.Message.Length > 0 ? SongWriter.Bars("message", m.Message.Split('\n')) : [];
            case "macros":
                return SongWriter.Macros(m.Macros);
            case "midi-map":
                return m.MidiMappings.Length > 0 ? SongWriter.Block("midi-map", m.MidiMappings.Span, "") : [];
            default:
                return m.EditHistory.Length > 0 ? SongWriter.Bars("history", [.. m.EditHistory]) : [];
        }
    }

    /// <summary>The slot of a module, or null.</summary>
    internal static TrackerPlugin? PluginAt(TrackerModule m, int slot)
    {
        foreach (TrackerPlugin p in m.Plugins)
        {
            if (p.Slot == slot) return p;
        }

        return null;
    }

    /// <summary>The lines of a statement with a number, to compare: with another number in them, and every value written out. None
    /// when nothing would be written.</summary>
    internal static List<string> Compared(TrackerModule m, string kind, int number)
    {
        if (number < First(kind) || number > Last(m, kind)) return [];
        if (kind == "sequence") return SongWriter.Sequence(1, m.Sequences[number - 1], -1, -1);
        List<string> lines = Lines(m, kind, number, 1, "", false);
        if (kind == "sample" && lines.Count > 0 && IsAway(m.Samples[number - 1])) lines.Add("away " + m.Samples[number - 1].TextPath);
        return lines;
    }

    /// <summary>Whether the sound of a sample stands in a file that was not read.</summary>
    internal static bool IsAway(TrackerSample s) => s.Missing && s.TextPath.Length > 0;

    /// <summary>The lines of a statement with a number, as they are written. A path is that of data beside the text.</summary>
    internal static List<string> Lines(TrackerModule m, string kind, int number, int shown, string path, bool hash)
    {
        bool last = number == Last(m, kind);
        switch (kind)
        {
            case "channel":
                return [SongWriter.Channel(shown, m.Channels[number - 1])];
            case "sample":
                TrackerSample s = m.Samples[number - 1];
                string line = SoundWriter.Sample(shown, s, s.TextPath, hash);
                return last || line != $"sample {shown} empty" ? [line] : [];
            case "instrument":
                List<string> one = SoundWriter.Instrument(shown, m.Instruments[number - 1]);
                return last || one.Count > 1 || one[0] != $"instrument {shown} {{ }}" ? one : [];
            case "pattern":
                TrackerPattern p = m.Patterns[number];
                return last || !SoundWriter.IsNothing(p) ? SoundWriter.Pattern(shown, p, m.Profile.Format) : [];
            case "sequence":
                return SongWriter.Sequence(shown, m.Sequences[number - 1], TempoOf(m), SpeedOf(m));
            case "tuning":
                List<string> scale = SongWriter.Tuning(shown, m.Tunings[number - 1]);
                return last || scale[0] != $"tuning {shown} type general {{ }}" ? scale : [];
            case "plugin":
                TrackerPlugin? plugin = PluginAt(m, number);
                return plugin is null ? [] : SongWriter.Plugin(plugin with { Slot = shown }, path);
            default:
                List<RawPeriod> periods = [];
                foreach (RawPeriod r in m.RawPeriods)
                {
                    if (r.Pattern == number) periods.Add(r);
                }

                return periods.Count == 0 ? [] : SongWriter.Periods(shown, periods);
        }
    }

    private static bool Same(List<string> a, List<string> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i]) return false;
        }

        return true;
    }

    /// <summary>Whether a statement of one module says what one of another says. A number below the first one is no statement.</summary>
    internal static bool SameNumbered(TrackerModule a, int from, TrackerModule b, int to, string kind)
    {
        bool lasts = (from == Last(a, kind)) == (to == Last(b, kind));
        if (from >= First(kind) && from <= Last(a, kind) && to <= Last(b, kind) && lasts)
        {
            // Most of a module is untouched by an edit, and then it is the same object.
            if (kind == "pattern" && ReferenceEquals(a.Patterns[from], b.Patterns[to]) && a.Profile.Format == b.Profile.Format) return true;
            if (kind == "sample" && ReferenceEquals(a.Samples[from - 1], b.Samples[to - 1])) return true;
            if (kind == "instrument" && ReferenceEquals(a.Instruments[from - 1], b.Instruments[to - 1])) return true;
        }

        return Same(Compared(a, kind, from), Compared(b, kind, to));
    }

    /// <summary>Whether a statement that is there once says the same in two modules.</summary>
    internal static bool SameOnce(TrackerModule a, TrackerModule b, string kind) => Same(Once(a, kind), Once(b, kind));

    /// <summary>The value of a word of the song, or an empty text.</summary>
    internal static string ValueOf(List<SongPair> pairs, string key)
    {
        foreach (SongPair p in pairs)
        {
            if (p.Key == key) return p.Value;
        }

        return "";
    }

    /// <summary>The words of the song that do not have the same value.</summary>
    internal static List<string> SongChanges(TrackerModule a, TrackerModule b)
    {
        List<SongPair> one = Song(a), two = Song(b);
        List<string> keys = [];
        foreach (SongPair p in one)
        {
            if (ValueOf(two, p.Key) != p.Value) keys.Add(p.Key);
        }

        foreach (SongPair p in two)
        {
            if (ValueOf(one, p.Key).Length == 0) keys.Add(p.Key);
        }

        return keys;
    }

    /// <summary>A kept part, to compare or to write.</summary>
    internal static List<string> ChunkLines(TrackerModule m, int index, string path) => index < m.Extras.Length ? SongWriter.Chunk(m.Extras[index], path) : [];

    /// <summary>Whether a kept part is the same in two modules.</summary>
    internal static bool SameChunk(TrackerModule a, TrackerModule b, int index) => Same(ChunkLines(a, index, ""), ChunkLines(b, index, ""));

    /// <summary>Every statement in which two modules differ, such as <c>pattern 3</c>, <c>title</c> or <c>song tempo</c>.</summary>
    internal static List<string> Changes(TrackerModule a, TrackerModule b)
    {
        List<string> keys = [];
        foreach (string kind in Single)
        {
            if (!SameOnce(a, b, kind)) keys.Add(kind);
        }

        foreach (string key in SongChanges(a, b)) keys.Add("song " + key);
        foreach (string kind in Numbered)
        {
            for (int n = First(kind); n <= Math.Max(Last(a, kind), Last(b, kind)); n++)
            {
                if (!SameNumbered(a, n, b, n, kind)) keys.Add($"{kind} {n}");
            }
        }

        for (int i = 0; i < Math.Max(a.Extras.Length, b.Extras.Length); i++)
        {
            if (!SameChunk(a, b, i)) keys.Add($"chunk {i}");
        }

        return keys;
    }
}
