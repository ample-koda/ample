using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>
/// The sections, markers and loop of a sequence edited by mouse and dialog (plan/native-studio-gaps.md I1, the twin of <c>addSection</c> … <c>setLoop</c> in
/// <c>web/lib/seq-model.mjs</c>): every edit returns a new sequence and keeps the comments of what it does not touch.
/// </summary>
public static partial class SequenceEdits
{
    /// <summary>A name of a section or marker as the file keeps it: white space becomes -, an empty one the fallback.</summary>
    /// <param name="name">The name as typed.</param>
    /// <param name="fallback">The name when nothing is left.</param>
    public static string TimelineName(string? name, string fallback)
    {
        string[] words = (name ?? string.Empty).Replace("\"", string.Empty, StringComparison.Ordinal).Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        string joined = string.Join('-', words);
        return joined.Length == 0 ? fallback : joined;
    }

    /// <summary>A section added (its first bar and bars at least 1).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The name.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="bars">The bars.</param>
    /// <param name="color">The colour (#rrggbb) or empty.</param>
    public static SequenceFile AddSection(SequenceFile seq, string? name, int at, int bars, string color = "")
    {
        ArgumentNullException.ThrowIfNull(seq);
        return Timeline(seq, sections: [.. seq.Sections, new SeqSection(TimelineName(name, "Section"), Math.Max(1, at), Math.Max(1, bars), color ?? string.Empty)]);
    }

    /// <summary>A section changed; a part that is null stays.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="index">The section.</param>
    /// <param name="name">The new name, or null.</param>
    /// <param name="at">The new first bar, or null.</param>
    /// <param name="bars">The new bars, or null.</param>
    /// <param name="color">The new colour, or null.</param>
    public static SequenceFile UpdateSection(SequenceFile seq, int index, string? name = null, int? at = null, int? bars = null, string? color = null)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (index < 0 || index >= seq.Sections.Count) return seq;
        return Timeline(seq, sections: [.. seq.Sections.Select((s, i) => i != index ? s : s with
        {
            Name = name is null ? s.Name : TimelineName(name, s.Name),
            At = at is int a ? Math.Max(1, a) : s.At,
            Bars = bars is int b ? Math.Max(1, b) : s.Bars,
            Color = color ?? s.Color,
        })]);
    }

    /// <summary>The sequence without a section.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="index">The section.</param>
    public static SequenceFile RemoveSection(SequenceFile seq, int index)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return Timeline(seq, sections: [.. seq.Sections.Where((_, i) => i != index)]);
    }

    /// <summary>A marker added at a bar (at least 1).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The name.</param>
    /// <param name="at">The bar.</param>
    public static SequenceFile AddMarker(SequenceFile seq, string? name, int at)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return Timeline(seq, markers: [.. seq.Markers, new SeqMarker(TimelineName(name, "marker"), Math.Max(1, at))]);
    }

    /// <summary>A marker changed; a part that is null stays.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="index">The marker.</param>
    /// <param name="name">The new name, or null.</param>
    /// <param name="at">The new bar, or null.</param>
    public static SequenceFile UpdateMarker(SequenceFile seq, int index, string? name = null, int? at = null)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (index < 0 || index >= seq.Markers.Count) return seq;
        return Timeline(seq, markers: [.. seq.Markers.Select((m, i) => i != index ? m : m with
        {
            Name = name is null ? m.Name : TimelineName(name, m.Name),
            At = at is int a ? Math.Max(1, a) : m.At,
        })]);
    }

    /// <summary>The sequence without a marker.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="index">The marker.</param>
    public static SequenceFile RemoveMarker(SequenceFile seq, int index)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return Timeline(seq, markers: [.. seq.Markers.Where((_, i) => i != index)]);
    }

    /// <summary>The loop of the file set (its first bar and bars at least 1), or taken away (null).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="loop">The loop, or null.</param>
    public static SequenceFile SetLoop(SequenceFile seq, (int At, int Bars)? loop)
    {
        ArgumentNullException.ThrowIfNull(seq);
        SeqLoop? next = loop is { } l
            ? (seq.Loop ?? new SeqLoop(1, 1)) with { At = Math.Max(1, l.At), Bars = Math.Max(1, l.Bars) }
            : null;
        return Timeline(seq, loop: next, setLoop: true);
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

    // a copy with the timeline lists replaced (the channels, patterns, clips and comments stay)
    private static SequenceFile Timeline(
        SequenceFile seq, IReadOnlyList<SeqSection>? sections = null, IReadOnlyList<SeqMarker>? markers = null, SeqLoop? loop = null, bool setLoop = false) => new()
        {
            Channels = seq.Channels,
            Patterns = seq.Patterns,
            Clips = seq.Clips,
            Sections = sections ?? seq.Sections,
            Markers = markers ?? seq.Markers,
            Loop = setLoop ? loop : seq.Loop,
            Intro = seq.Intro,
            PlaylistNotes = seq.PlaylistNotes,
            Footer = seq.Footer,
        };
}
