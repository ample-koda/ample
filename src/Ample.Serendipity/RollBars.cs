using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The bars of a piano roll, from the start of its clip: all of one length, or following the meter changes of the song (<see cref="ClipBars"/>). Places are beats
/// (quarter notes) from the start of bar 1, bars count from 1, and a fraction of a bar is a part of that bar's own length. A number of beats per bar is taken as bars of
/// that length, so a song in one meter counts as it always did.
/// </summary>
public sealed class RollBars
{
    private const double Micro = 1_000_000;

    private readonly double same;
    private readonly ClipBars? bars;

    private RollBars(double beatsPerBar) => same = double.IsFinite(beatsPerBar) && beatsPerBar > 0 ? beatsPerBar : 4;

    private RollBars(ClipBars bars)
    {
        this.bars = bars;
        same = bars.FirstBeats;
    }

    /// <summary>Gets whether the bars have different lengths.</summary>
    public bool Changes => bars is not null;

    /// <summary>Gets the beats of bar 1.</summary>
    public double First => same;

    /// <summary>Gets what tells these bars from others: two rolls with the same text here have their bar lines at the same places.</summary>
    public string Identity => bars?.Identity ?? same.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Bars of one length.</summary>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The bars.</returns>
    public static RollBars Of(double beatsPerBar) => new(beatsPerBar);

    /// <summary>The bars of a clip of a song: from the bar where its first part starts.</summary>
    /// <param name="project">The composition line, or null (4/4).</param>
    /// <param name="block">The clip, or null for the bars from the start of the song.</param>
    /// <returns>The bars.</returns>
    public static RollBars Of(ProjectInfo? project, BlockNode? block)
    {
        if (!SongPlaces.Changes(project)) return new RollBars(project?.BeatsPerBar ?? 4);
        ClipBars found = block is null ? ClipBars.Of(project, 1) : ClipBars.Of(project, block);
        return found.Same ? new RollBars(found.FirstBeats) : new RollBars(found);
    }

    /// <summary>A number of beats per bar, as bars of that length.</summary>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    public static implicit operator RollBars(double beatsPerBar) => new(beatsPerBar);

    /// <summary>Where a bar starts.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>The beats from bar 1.</returns>
    public double Start(int bar) => bars is null ? (bar - 1) * same : bars.Start(Math.Max(1, bar)) / Micro;

    /// <summary>The length of a bar.</summary>
    /// <param name="bar">From 1.</param>
    /// <returns>The beats.</returns>
    public double Beats(int bar) => bars?.Beats(Math.Max(1, bar)) ?? same;

    /// <summary>Where a place in bars lies.</summary>
    /// <param name="bar">From 1, with a fraction.</param>
    /// <returns>The beats from bar 1.</returns>
    public double At(double bar)
    {
        if (bars is null) return (bar - 1) * same;
        int whole = (int)Math.Floor(Math.Clamp(bar, 1, int.MaxValue / 2));
        return Start(whole) + ((bar - whole) * Beats(whole));
    }

    /// <summary>The bar a place lies in; a place on a bar line (within a rounding) lies in the bar that starts there.</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <returns>From 1.</returns>
    public int BarOf(double beat) => bars is null
        ? (int)Math.Floor((beat + 1e-9) / same) + 1
        : bars.Place((long)Math.Round(Math.Max(0, beat) * Micro, MidpointRounding.AwayFromZero)).Bar;

    /// <summary>A place as bars with a fraction (the play position of a click on the ruler).</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <returns>From 1.</returns>
    public double BarsAt(double beat)
    {
        if (bars is null) return 1 + (beat / same);
        int bar = BarOf(beat);
        return bar + ((beat - Start(bar)) / Beats(bar));
    }

    /// <summary>The bar line after a place.</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <returns>The beats from bar 1.</returns>
    public double End(double beat) => Start(BarOf(beat) + 1);

    /// <summary>How many whole bars a length from the start needs.</summary>
    /// <param name="beats">The length.</param>
    /// <returns>The bars; 0 for nothing.</returns>
    public int Count(double beats)
    {
        if (bars is null) return Math.Max(0, (int)Math.Ceiling((beats - 1e-9) / same));
        return beats <= 1e-9 ? 0 : bars.Count((long)Math.Round(beats * Micro, MidpointRounding.AwayFromZero));
    }

    /// <summary>Whether a bar starts at a place.</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <returns>True on a bar line.</returns>
    public bool IsLine(double beat)
    {
        if (bars is null) return Math.Abs((beat / same) - Math.Round(beat / same)) < 1e-6;
        return Math.Abs(beat - Start(BarOf(beat))) < 1e-6;
    }

    /// <summary>The grid line at or before a place: from the start of the clip, and from every bar line where the meter changes (a step that does not fit in a bar
    /// starts again at the next one).</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <param name="step">The step of the grid in beats.</param>
    /// <returns>The beats from bar 1.</returns>
    public double Down(double beat, double step)
    {
        if (bars is null) return Math.Floor((beat / step) + 1e-9) * step;
        double from = Start(BarOf(beat));
        return from + (Math.Floor(((beat - from) / step) + 1e-9) * step);
    }

    /// <summary>The grid line nearest to a place, counted as <see cref="Down"/> counts; a bar line is one too.</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <param name="step">The step of the grid in beats.</param>
    /// <returns>The beats from bar 1.</returns>
    public double Snap(double beat, double step)
    {
        if (bars is null) return WebRounding.HalfUp(beat / step) * step;
        double from = Start(BarOf(beat)), at = from + (WebRounding.HalfUp((beat - from) / step) * step), end = End(beat);
        return at > end || end - beat < Math.Abs(beat - at) ? end : at;
    }

    /// <summary>The bar line nearest to a place.</summary>
    /// <param name="beat">The beats from bar 1.</param>
    /// <returns>The beats from bar 1.</returns>
    public double Nearest(double beat)
    {
        if (bars is null) return WebRounding.HalfUp(beat / same) * same;
        int bar = BarOf(beat);
        double left = Start(bar), right = Start(bar + 1);
        return beat - left <= right - beat ? left : right;
    }
}
