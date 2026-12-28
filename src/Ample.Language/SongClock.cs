using System.Globalization;
using Ample.Tracker.Foundations;

namespace Ample.Language;

/// <summary>
/// The clock of a song: where a bar and a beat fall in frames, and which tempo holds there. One rule for the build, live play, the rulers and the exports.
/// A song without later tempos and meters is <see cref="IsConstant"/>: every value is then the formula of before (the samples of a bar rounded down, times the bars),
/// so old songs keep every sample. A song with them asks <see cref="TempoMeterMap"/>, where every place is a fraction that is rounded down once.
/// Immutable; safe from any thread. Twin: web/lib/song-clock.mjs.
/// </summary>
public sealed class SongClock
{
    private readonly TempoMeterMap? map;
    private readonly int barFrames;            // a constant song: the frames of a bar
    private readonly double tempo;
    private readonly long barMicros;           // a constant song: the millionths of a quarter note in a bar
    private readonly int numerator;
    private readonly int denominator;
    private readonly int first;                // the bar of the song that bar 1 of this clock is, less one
    private readonly long zero;                // the frame of the song that frame 0 of this clock is
    private readonly Stretch[] stretches;      // a map: the pieces of one tempo or one ramp, for the quarter notes at a frame
    private readonly SongTimeline? timeline;

    private SongClock(ProjectInfo? project, int rate, SongTimeline? timeline, TempoMeterMap? map, Stretch[] stretches, int first, long zero)
    {
        Rate = rate;
        this.map = map;
        this.timeline = timeline;
        this.stretches = stretches;
        this.first = first;
        this.zero = zero;
        tempo = project?.Tempo ?? 92;
        numerator = project?.MeterNumerator ?? 4;
        denominator = project?.MeterDenominator ?? 4;
        barFrames = SamplesPerBar(rate, (long)((tempo * 1000) + 0.5), numerator, denominator);
        barMicros = 4_000_000L * numerator / denominator;
        Identity = map is null ? string.Empty : map.Identity + (first == 0 ? string.Empty : ";from" + (first + 1).ToString(CultureInfo.InvariantCulture));
    }

    // a stretch of the song: its first frame, the quarter notes before it, and the quarter notes of a frame at its start and how much that grows per frame
    private readonly record struct Stretch(double Frame, double Quarter, double PerFrame, double Growth);

    /// <summary>Gets the frame after which the tempo does not change any more: 0 with one tempo, or when the last change is before this clock starts.</summary>
    public long SteadyFrom => map is null ? 0 : Math.Max(0, (long)Math.Ceiling(stretches[^1].Frame) - zero);

    /// <summary>Gets the frames per second.</summary>
    public int Rate { get; }

    /// <summary>Gets a value indicating whether the song has one tempo and one meter.</summary>
    public bool IsConstant => map is null;

    /// <summary>Gets what decides the frames, as text for the keys of takes and segments; empty for a constant song, so the keys of before stay.</summary>
    public string Identity { get; }

    /// <summary>The samples of a bar of a constant song, rounded down (the rule since the first version).</summary>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="tempoMilli">The tempo in thousandths of a beat per minute.</param>
    /// <param name="numerator">The top number of the meter.</param>
    /// <param name="denominator">The bottom number of the meter.</param>
    /// <returns>The samples.</returns>
    public static int SamplesPerBar(int sampleRate, long tempoMilli, int numerator, int denominator) =>
        (int)(4L * numerator * 60 * sampleRate * 1000 / (denominator * tempoMilli));

    /// <summary>The clock of a song.</summary>
    /// <param name="project">The composition line, or null (92 bpm in 4/4, as a song without one is read).</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <returns>The clock.</returns>
    public static SongClock Of(ProjectInfo? project, int sampleRate)
    {
        if (project?.Timeline is not { Entries.Count: > 0 } timeline) return new SongClock(project, sampleRate, null, null, [], 0, 0);
        IReadOnlyList<TempoEntry> tempos = timeline.Tempos(project.Tempo);
        IReadOnlyList<MeterEntry> meters = timeline.Meters(project.MeterNumerator, project.MeterDenominator);
        // later entries that all say what already holds change nothing: the song keeps the clock and the takes it has without them
        bool changes = tempos.Any(t => t.TempoTenThousandths != tempos[0].TempoTenThousandths)
            || meters.Any(m => m.Numerator != meters[0].Numerator || m.Denominator != meters[0].Denominator);
        if (!changes) return new SongClock(project, sampleRate, null, null, [], 0, 0);
        TempoMeterMap map = TempoMeterMap.Create(tempos, meters, sampleRate);
        return map.IsConstant
            ? new SongClock(project, sampleRate, null, null, [], 0, 0)
            : new SongClock(project, sampleRate, timeline, map, StretchesOf(project, timeline, map), 0, 0);
    }

    /// <summary>The clock as it runs from a bar on: bar 1 of the result is that bar and frame 0 its first frame. A constant clock is the same everywhere.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>The clock.</returns>
    public SongClock From(int bar)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bar, 1);
        if (map is null || bar == 1) return this;
        ProjectInfo line = new(string.Empty, tempo, 0, 0, null, numerator, denominator);
        return new SongClock(line, Rate, timeline, map, stretches, first + bar - 1, map.BarStart(first + bar));
    }

    /// <summary>The clock from the first bar of the song, whatever bar this clock starts at: what a free phase counts on.</summary>
    /// <returns>The clock; the same one when it starts with the song or is constant.</returns>
    public SongClock Root()
    {
        if (map is null || first == 0) return this;
        ProjectInfo line = new(string.Empty, tempo, 0, 0, null, numerator, denominator);
        return new SongClock(line, Rate, timeline, map, stretches, 0, 0);
    }

    /// <summary>The first frame of a bar.</summary>
    /// <param name="bar">From 1; bar 0 and lower lie before the start, at bars of the first length.</param>
    /// <returns>The frame.</returns>
    public long BarStart(int bar)
    {
        if (map is null) return (bar - 1L) * barFrames;
        return first + bar >= 1 ? map.BarStart(first + bar) - zero : ((first + bar - 1L) * map.BarStart(2)) - zero;
    }

    /// <summary>The frames of a bar.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>The frames.</returns>
    public int BarFrames(int bar) => map is null ? barFrames : (int)(BarStart(bar + 1) - BarStart(bar));

    /// <summary>The frames of so many bars from a bar on.</summary>
    /// <param name="bar">From 1.</param>
    /// <param name="bars">How many.</param>
    /// <returns>The frames.</returns>
    public long Frames(int bar, int bars) => map is null ? (long)bars * barFrames : BarStart(bar + bars) - BarStart(bar);

    /// <summary>The length of a bar in quarter notes.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>For example 3.5 in 7/8.</returns>
    public double BeatsInBar(int bar) => map is null ? 4.0 * numerator / denominator : map.BeatsInBar(Math.Max(1, first + bar));

    /// <summary>The bars as a clip counts them (<see cref="Language.ClipBars"/>).</summary>
    /// <returns>The bars from bar 1 of this clock on.</returns>
    public ClipBars ClipBars() =>
        Language.ClipBars.Of(new ProjectInfo(string.Empty, tempo, 0, 0, null, numerator, denominator) { Timeline = timeline }, first + 1);

    /// <summary>The meter of a bar.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>Both numbers.</returns>
    public (int Numerator, int Denominator) MeterAt(int bar)
    {
        TimelineEntry? last = timeline?.Entries.LastOrDefault(e => e.IsMeter && e.Bar <= first + bar);
        return last is null ? (numerator, denominator) : (last.Numerator, last.Denominator);
    }

    /// <summary>The frame of a place, rounded down from the exact start of the bar.</summary>
    /// <param name="bar">From 1.</param>
    /// <param name="microbeats">Millionths of a quarter note from the start of the bar, from 0; past the bar it goes on in the next.</param>
    /// <returns>The frame.</returns>
    public long FrameOf(int bar, long microbeats) =>
        map is null ? BarStart(bar) + (long)((Int128)microbeats * barFrames / barMicros) : map.FrameOf(first + bar, microbeats) - zero;

    /// <summary>The place of a frame: the earliest one that <see cref="FrameOf"/> puts at this frame or later.</summary>
    /// <param name="frame">From 0.</param>
    /// <returns>The bar and the millionths of a quarter note from its start.</returns>
    public (int Bar, long Microbeats) PlaceOf(long frame)
    {
        if (map is not null)
        {
            BarPlace place = map.Place(frame + zero);
            return place.Bar <= first ? (1, 0) : (place.Bar - first, place.Microbeats);
        }

        if (frame <= 0) return (1, 0);
        long bars = Math.DivRem(frame, barFrames, out long rest);
        long micro = (long)((((Int128)rest * barMicros) + barFrames - 1) / barFrames);
        return micro >= barMicros ? ((int)bars + 2, 0) : ((int)bars + 1, micro);
    }

    /// <summary>The bar that a frame lies in.</summary>
    /// <param name="frame">From 0.</param>
    /// <returns>From 1.</returns>
    public int BarAt(long frame)
    {
        if (frame <= 0) return 1;
        if (map is null) return (int)Math.Min(int.MaxValue - 1, (frame / barFrames) + 1);
        int bar = PlaceOf(frame).Bar;
        while (bar > 1 && BarStart(bar) > frame) bar--;
        while (BarStart(bar + 1) <= frame) bar++;
        return bar;
    }

    /// <summary>The bar and how far into it a frame lies, as rulers and bar counters show it.</summary>
    /// <param name="frame">From 0.</param>
    /// <returns>1.0 at the start; 2.5 halfway bar 2.</returns>
    public double BarsAt(double frame)
    {
        if (map is null) return 1 + (frame / barFrames);
        int bar = BarAt((long)Math.Floor(Math.Max(0, frame)));
        long start = BarStart(bar);
        return bar + ((frame - start) / Math.Max(1, BarStart(bar + 1) - start));
    }

    /// <summary>The frame of a place given in bars with a fraction (<see cref="BarsAt"/> the other way round), not rounded.</summary>
    /// <param name="bars">1.0 is the start; 2.5 halfway bar 2.</param>
    /// <returns>The frame.</returns>
    public double FrameAt(double bars)
    {
        if (map is null) return (bars - 1) * barFrames;
        int bar = (int)Math.Floor(bars);
        long start = BarStart(bar);
        return start + ((bars - bar) * (BarStart(bar + 1) - start));
    }

    /// <summary>The tempo at a frame.</summary>
    /// <param name="frame">From 0.</param>
    /// <returns>Beats per minute.</returns>
    public double TempoAt(long frame) => map is null ? tempo : map.TempoAt(Math.Max(0, frame + zero));

    /// <summary>The frames of a quarter note at a frame.</summary>
    /// <param name="frame">From 0.</param>
    /// <returns>The frames, with a fraction.</returns>
    public double FramesPerQuarterAt(long frame) => map is null ? barFrames / (4.0 * numerator / denominator) : Rate * 60.0 / TempoAt(frame);

    /// <summary>The quarter notes that have passed at a frame, counted from frame 0. This is what a phase that follows the song runs on.</summary>
    /// <param name="frame">From 0; may have a fraction.</param>
    /// <returns>The quarter notes, never falling as the frame rises.</returns>
    public double QuartersAt(double frame)
    {
        if (map is null) return frame / FramesPerQuarterAt(0);
        return Quarters(frame + zero) - (zero == 0 ? 0 : Quarters(zero));
    }

    /// <summary>The frames of the longest quarter note of the song: the room an echo that follows the tempo needs.</summary>
    /// <returns>The frames, with a fraction.</returns>
    public double LongestQuarter() => map is null ? FramesPerQuarterAt(0) : stretches.Max(s => 1 / s.PerFrame);

    /// <summary>
    /// The piece of the tempo a frame lies in: the frame where it starts, the frames of a quarter note just before that and whether the tempo moved there, and whether it
    /// moves in it. What may not jump when the tempo does (the time of an echo) slides from the one to the other after <c>Since</c>.
    /// </summary>
    /// <param name="frame">From 0.</param>
    /// <returns>The piece; the first one starts long ago, so nothing slides at the start of a song.</returns>
    public (double Since, double QuarterBefore, bool MovedBefore, bool Moves) TempoPieceAt(long frame)
    {
        if (map is null) return (double.NegativeInfinity, FramesPerQuarterAt(0), false, false);
        int at = StretchAt(frame + zero);
        Stretch s = stretches[at];
        if (at == 0) return (double.NegativeInfinity, 1 / s.PerFrame, s.Growth != 0, s.Growth != 0);
        Stretch before = stretches[at - 1];
        return (s.Frame - zero, 1 / (before.PerFrame + (2 * before.Growth * (s.Frame - before.Frame))), before.Growth != 0, s.Growth != 0);
    }

    private int StretchAt(double frame)
    {
        int low = 0, high = stretches.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (stretches[middle].Frame <= frame) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    private double Quarters(double frame)
    {
        Stretch s = stretches[StretchAt(frame)];
        double t = frame - s.Frame;
        return s.Quarter + (t * (s.PerFrame + (s.Growth * t)));
    }

    // the pieces of the map in doubles: a tempo b (in ten thousandths) plays b / (600,000 * rate) quarter notes a frame, and a ramp goes there in a straight line of time
    private static Stretch[] StretchesOf(ProjectInfo project, SongTimeline timeline, TempoMeterMap map)
    {
        double unit = 1 / (600_000.0 * map.Rate);
        double from = Math.Floor((project.Tempo * 10000) + 0.5);
        IReadOnlyList<TimelineEntry> meters = [.. timeline.Entries.Where(e => e.IsMeter)];
        List<Stretch> made = [new Stretch(0, 0, from * unit, 0)];
        foreach (TimelineEntry e in timeline.Entries)
        {
            if (e.IsMeter) continue;

            // the quarter notes of a place are exact in a double; its frame is rounded down, so they are at most one frame ahead there
            double at = map.Frame(e.Bar, e.Beat), quarter = SongTimeline.Quarters(e.Bar, project, meters) + e.Beat.Value - 1;
            if (e.OverBars > 0)
            {
                // the end of the ramp is the place so many bars on; Frame takes a beat past the end of its bar into the next one
                double end = map.Frame(e.Bar + e.OverBars, e.Beat), length = Math.Max(1, end - at);
                made.Add(new Stretch(at, quarter, from * unit, (e.TempoTenThousandths - from) * unit / (2 * length)));
                (at, quarter) = (end, SongTimeline.Quarters(e.Bar + e.OverBars, project, meters) + e.Beat.Value - 1);
            }

            made.Add(new Stretch(at, quarter, e.TempoTenThousandths * unit, 0));
            from = e.TempoTenThousandths;
        }

        return [.. made];
    }
}
