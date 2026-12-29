using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The lengths of the bars of a clip, from the bar it is placed at, in a song that may change its meter. The notes of a clip are written as a bar and a beat; a note pipeline
/// counts quarter notes that go on over the bar lines. This is the one place where the two are converted. Twin: web/lib/clip-bars.mjs.
/// </summary>
public sealed class ClipBars
{
    private readonly (int Bar, long Start, long Length)[] stretches;

    private ClipBars((int Bar, long Start, long Length)[] stretches) => this.stretches = stretches;

    /// <summary>Gets a value indicating whether every bar has the same length.</summary>
    public bool Same => stretches.Length == 1;

    /// <summary>Gets the length of the first bar in millionths of a quarter note: what a length written in bars (<c>repeat 2bars</c>, a tail) is counted in.</summary>
    public long First => stretches[0].Length;

    /// <summary>Gets the length of the shortest bar in millionths of a quarter note.</summary>
    internal long Shortest => stretches.Min(s => s.Length);

    /// <summary>Gets the length of the first bar in quarter notes.</summary>
    public double FirstBeats => First / (double)NotePipeline.Beat;

    /// <summary>Gets a text that is the same for the same bars.</summary>
    public string Identity => string.Join(' ', stretches.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Bar}:{s.Length}")));

    /// <summary>Bars that all have one length.</summary>
    /// <param name="beatsPerBar">The quarter notes of a bar.</param>
    /// <returns>The bars.</returns>
    public static ClipBars Of(double beatsPerBar) => new([(1, 0, Micros(beatsPerBar))]);

    /// <summary>The bars of a clip in a song.</summary>
    /// <param name="project">The composition line, or null (4/4).</param>
    /// <param name="block">The clip: its first bar is the first bar it is placed at, or bar 1.</param>
    /// <returns>The bars.</returns>
    public static ClipBars Of(ProjectInfo? project, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Of(project, block.Parts.Count > 0 ? block.Parts.Min(p => p.At) : 1);
    }

    /// <summary>The bars from a bar of the song on.</summary>
    /// <param name="project">The composition line, or null (4/4).</param>
    /// <param name="origin">The bar of the song that is bar 1 of the clip.</param>
    /// <returns>The bars.</returns>
    public static ClipBars Of(ProjectInfo? project, int origin)
    {
        double beats = project?.BeatsPerBar ?? 4.0;
        if (project?.Timeline is not { } timeline || !timeline.Entries.Any(e => e.IsMeter)) return Of(beats);
        List<(int Bar, long Start, long Length)> list = [(1, 0, Micros(beats))];
        foreach (TimelineEntry e in timeline.Entries.Where(e => e.IsMeter).OrderBy(e => e.Bar))
        {
            long length = Micros(4.0 * e.Numerator / e.Denominator);
            (int bar, long start, long before) = list[^1];
            if (e.Bar <= origin) list[0] = (1, 0, length);
            else if (length != before) list.Add((e.Bar - origin + 1, start + ((e.Bar - origin + 1L - bar) * before), length));
        }

        return new([.. list]);
    }

    /// <summary>The length of a bar.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>In millionths of a quarter note.</returns>
    public long Length(int bar) => At(bar).Length;

    /// <summary>The length of a bar in quarter notes.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>3.5 in 7/8.</returns>
    public double Beats(int bar) => Length(bar) / (double)NotePipeline.Beat;

    /// <summary>Where a bar starts, counted from the start of the clip.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>In millionths of a quarter note.</returns>
    public long Start(int bar)
    {
        (int first, long start, long length) = At(bar);
        return start + ((bar - (long)first) * length);
    }

    /// <summary>The bar and the beat of a time in the clip.</summary>
    /// <param name="at">In millionths of a quarter note, from 0.</param>
    /// <returns>The bar from 1 and the place in it.</returns>
    public (int Bar, long In) Place(long at)
    {
        (int first, long start, long length) = stretches[0];
        for (int i = 1; i < stretches.Length && stretches[i].Start <= at; i++) (first, start, length) = stretches[i];
        long bars = Math.DivRem(at - start, length, out long rest);
        return (checked(first + (int)bars), rest);
    }

    /// <summary>How many whole bars a length from the start of the clip needs.</summary>
    /// <param name="length">In millionths of a quarter note.</param>
    /// <returns>At least 1.</returns>
    public int Count(long length)
    {
        if (length <= 0) return 1;
        (int bar, long rest) = Place(length);
        return rest == 0 ? Math.Max(1, bar - 1) : bar;
    }

    /// <summary>
    /// Moves a note by whole bars: it keeps its bar line and its beat. In a shorter bar a note that ends past the bar is cut at its end, and one that starts past it has no place.
    /// </summary>
    /// <param name="at">The start of the note, in millionths of a quarter note.</param>
    /// <param name="length">Its length.</param>
    /// <param name="bars">The bars to move by; below 0 is earlier.</param>
    /// <returns>The new start and length, or null when it has no place.</returns>
    public (long At, long Length)? Move(long at, long length, int bars)
    {
        (int bar, long rest) = Place(at);
        if (rest >= Length(bar + bars)) return null;
        (int last, long end) = Place(at + length);
        if (end == 0 && last > bar) end = Length(--last);   // it ends on a bar line: at the end of the bar before
        long start = Start(bar + bars) + rest;
        return (start, Math.Max(1, Start(last + bars) + Math.Min(end, Length(last + bars)) - start));
    }

    private (int Bar, long Start, long Length) At(int bar)
    {
        (int Bar, long Start, long Length) found = stretches[0];
        for (int i = 1; i < stretches.Length && stretches[i].Bar <= bar; i++) found = stretches[i];
        return found;
    }

    private static long Micros(double beats) => Math.Max(1, (long)((decimal)beats * NotePipeline.Beat));
}
