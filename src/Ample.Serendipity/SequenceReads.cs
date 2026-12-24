using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// What the sequencer workspace reads from a <see cref="SequenceFile"/> to draw and to play it (plan/native-studio-gaps.md I1): the length of the playlist, what plays at a bar, the
/// notes of a row, the problems the engine would report. The edits are <see cref="SequenceEdits"/> in Ample.Language.
/// </summary>
public static partial class SequenceReads
{
    /// <summary>Whether a channel is muted (<c>mute=on</c>, the only word the build takes).</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True when it is.</returns>
    public static bool IsMuted(SeqChannel channel) => channel?.Get("mute") == "on";

    /// <summary>Whether the build plays a channel: it is not muted, and when a channel has solo on, it is one of those.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>True when it is heard.</returns>
    public static bool IsHeard(SequenceFile seq, SeqChannel channel)
    {
        ArgumentNullException.ThrowIfNull(seq);
        ArgumentNullException.ThrowIfNull(channel);
        return !IsMuted(channel) && (channel.Get("solo") == "on" || seq.Channels.All(c => c.Get("solo") != "on"));
    }

    /// <summary>The bars the playlist covers (the end of the last clip), at least 1.</summary>
    /// <param name="seq">The sequence.</param>
    /// <returns>The bars.</returns>
    public static int SongBars(SequenceFile seq) => Math.Max(1, seq?.Clips.Select(c => c.At + c.Bars - 1).DefaultIfEmpty(0).Max() ?? 0);

    /// <summary>The playlist tracks to show: the highest track in use, at least <paramref name="min"/>.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="min">The fewest tracks.</param>
    /// <returns>The count.</returns>
    public static int TrackCount(SequenceFile seq, int min = 4) => Math.Max(min, seq?.Clips.Select(c => c.Track).DefaultIfEmpty(0).Max() ?? 0);

    /// <summary>
    /// What plays at a point of the playlist (a song bar, 1-based with a fraction): the first clip that covers it and the bar of its pattern (0-based with the fraction),
    /// or null where nothing plays. The loop of the playlist is applied first (the range repeats).
    /// </summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="bar">The bar of the song, from 1.</param>
    /// <returns>The clip index, its pattern and the position in the pattern, or null.</returns>
    public static (int Clip, string Pattern, double PatternBar)? PlayingAt(SequenceFile seq, double bar)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (bar < 1) return null;
        int whole = (int)Math.Floor(bar);
        double source = seq.SourceBar(whole) + (bar - whole);
        for (int i = 0; i < seq.Clips.Count; i++)
        {
            SeqClip c = seq.Clips[i];
            if (source < c.At || source >= c.At + c.Bars) continue;
            if (seq.Patterns.FirstOrDefault(p => p.Name == c.Pattern) is not { } p) continue;
            double into = source - c.At;
            return (i, p.Name, into % p.Bars);
        }

        return null;
    }

    /// <summary>The bars that "play the pattern" repeats: the first place of the pattern on the playlist, or null when it is not placed.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The first bar and the length, or null.</returns>
    public static (int At, int Bars)? PatternRange(SequenceFile seq, string? pattern)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (seq.Patterns.FirstOrDefault(p => p.Name == pattern) is not { } p) return null;
        SeqClip? first = seq.Clips.Where(c => c.Pattern == p.Name).OrderBy(c => c.At).FirstOrDefault();
        return first is null ? null : (first.At, Math.Min(first.Bars, p.Bars));
    }

    /// <summary>The problems the engine would report about the playlist and the rows (a clip of a pattern that is not there, a row of a channel that is not there).</summary>
    /// <param name="seq">The sequence.</param>
    /// <returns>The problems in words.</returns>
    public static IReadOnlyList<string> Check(SequenceFile seq)
    {
        ArgumentNullException.ThrowIfNull(seq);
        List<string> problems = [];
        foreach (SeqClip c in seq.Clips.Where(c => seq.Patterns.All(p => p.Name != c.Pattern))) problems.Add($"a clip names the pattern '{c.Pattern}', which is not defined");
        foreach (SeqPattern p in seq.Patterns)
        {
            foreach (string k in p.Rows.Keys)
            {
                string channel = k.EndsWith(".events", StringComparison.Ordinal) ? k[..^".events".Length] : k;
                if (seq.Channels.All(c => c.Name != channel)) problems.Add($"the pattern '{p.Name}' has a row for '{k}', which is not a channel");
            }
        }

        return problems;
    }

    /// <summary>The notes of a row written as <c>bar:beat:length:pitch:velocity</c> entries (bar from 1, beat and length in beats); a formula or drum steps give none.</summary>
    /// <param name="row">The text of the row.</param>
    /// <returns>The notes.</returns>
    public static IReadOnlyList<(int Bar, double Beat, double Length, int Pitch, int Velocity)> NotesOf(string? row)
    {
        if (string.IsNullOrWhiteSpace(row) || row.TrimStart().StartsWith('=')) return [];
        List<(int, double, double, int, int)> notes = [];
        foreach (Match m in SafeRegex.Matches(NoteEntry(), row))
        {
            if (notes.Count >= 4096) break;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int bar)
                || !double.TryParse(m.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double beat)
                || !double.TryParse(m.Groups[3].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double length)
                || !int.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int pitch)
                || !int.TryParse(m.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int velocity))
            {
                continue;   // twenty digits do not overflow: such an entry is not a note
            }

            notes.Add((bar, beat, length, pitch, velocity));
        }

        return notes;
    }

    /// <summary>
    /// The channels that sound at a point of a pattern (its channel lights): a drum row with a hit on that step, a notes row with a note that covers that beat, a loop or a
    /// guitar while its pattern plays. A channel the build does not play (<see cref="IsHeard"/>) never lights.
    /// </summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern that plays.</param>
    /// <param name="patternBar">The position in the pattern (0-based bars with the fraction).</param>
    /// <param name="beatsPerBar">Quarter beats per bar.</param>
    /// <returns>The names of the channels that sound.</returns>
    public static IReadOnlySet<string> LitChannels(SequenceFile seq, string pattern, double patternBar, double beatsPerBar = 4)
    {
        ArgumentNullException.ThrowIfNull(seq);
        HashSet<string> lit = new(StringComparer.Ordinal);
        if (seq.Patterns.FirstOrDefault(p => p.Name == pattern) is not { } p || patternBar < 0) return lit;
        IReadOnlyDictionary<string, string> rows = seq.RowsOf(p);
        int bar = Math.Min(p.Bars - 1, (int)Math.Floor(patternBar));
        double into = patternBar - Math.Floor(patternBar);
        int sixteenths = SequenceSteps.PerBar(beatsPerBar);
        foreach (SeqChannel c in seq.Channels)
        {
            if (!IsHeard(seq, c) || !rows.TryGetValue(c.Name, out string? row) || row.Trim() is "" or "-") continue;
            if (c.Type is "loop" or "guitar")
            {
                lit.Add(c.Name);   // a loop or a strum plays through the pattern
            }
            else if (c.Type == "drum")
            {
                string steps = SequenceSteps.BarsOfRow(row, p.Bars, sixteenths)[bar];
                if (SequenceSteps.IsHit(steps[Math.Min(steps.Length - 1, (int)Math.Floor(into * steps.Length))])) lit.Add(c.Name);
            }
            else
            {
                double beat = into * beatsPerBar;
                if (NotesOf(row).Any(n => n.Bar - 1 == bar && beat >= n.Beat && beat < n.Beat + Math.Max(0.25, n.Length))) lit.Add(c.Name);
            }
        }

        return lit;
    }

    /// <summary>The section that covers a bar (the last one written wins), or -1.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="bar">The bar (1 first, may be a part of a bar).</param>
    public static int SectionAt(SequenceFile seq, double bar)
    {
        ArgumentNullException.ThrowIfNull(seq);
        for (int i = seq.Sections.Count - 1; i >= 0; i--)
        {
            SeqSection s = seq.Sections[i];
            if (bar >= s.At && bar < s.At + s.Bars) return i;
        }

        return -1;
    }

    /// <summary>The marker nearest a bar within a distance (in bars), or -1.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="bar">The bar (may be a part of a bar).</param>
    /// <param name="within">The distance.</param>
    public static int MarkerNear(SequenceFile seq, double bar, double within)
    {
        ArgumentNullException.ThrowIfNull(seq);
        int best = -1;
        for (int i = 0; i < seq.Markers.Count; i++)
        {
            double d = Math.Abs(seq.Markers[i].At - bar);
            if (d <= within && (best < 0 || d < Math.Abs(seq.Markers[best].At - bar))) best = i;
        }

        return best;
    }

    /// <summary>The whole bars a drag on the ruler covers, from where it began to where it is (either way), at least one bar.</summary>
    /// <param name="from">The bar where it began (a part of a bar).</param>
    /// <param name="to">The bar where it is.</param>
    public static (int At, int Bars) RulerRange(double from, double to)
    {
        int a = Math.Max(1, (int)Math.Floor(Math.Min(from, to)));
        int b = Math.Max(a + 1, (int)Math.Ceiling(Math.Max(from, to)));
        return (a, b - a);
    }

    /// <summary>The names of the variations of a pattern.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The base pattern.</param>
    public static IReadOnlyList<string> VariationsOf(SequenceFile seq, string name)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return [.. seq.Patterns.Where(p => p.From == name).Select(p => p.Name)];
    }

    // (?<!\d): an entry starts at the beginning of a run of digits, not at every digit of it (the same matches, but a long run of digits is read once, not once per digit)
    [GeneratedRegex(@"(?<!\d)(\d+):([\d.]+):([\d.]+):(\d+):(\d+)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoteEntry();
}
