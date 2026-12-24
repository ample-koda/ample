namespace Ample.Audio.Engine;

/// <summary>
/// The places a renderer counts from the bar lines itself: the steps of a pattern and the note values of a grid. In a song with one tempo and one meter it is the division of
/// a bar into equal parts, with the same rounding as always; in a song with later tempos or meters it asks the clock of the song, so step 5 lies where step 5 of that very bar
/// is.
/// </summary>
internal static class BarSteps
{
    private const long QuarterMicros = 1_000_000;

    /// <summary>The first frame of a step of a bar.</summary>
    /// <param name="r">The request.</param>
    /// <param name="bar">The bar of the block, from 0.</param>
    /// <param name="step">The step, from 0; the number of steps is the next bar line.</param>
    /// <param name="steps">How many equal steps the bar has.</param>
    /// <returns>The frame from the start of the take.</returns>
    public static long Start(RenderRequest r, int bar, int step, int steps)
    {
        if (r.Span is not { } span) return ((long)bar * r.SamplesPerBar) + ((long)step * r.SamplesPerBar / steps);
        return step >= steps ? span.Clock.BarStart(bar + 2) : span.Clock.FrameOf(bar + 1, (long)Math.Round(span.Clock.BeatsInBar(bar + 1) * QuarterMicros * step / steps));
    }

    /// <summary>The frame of a number of quarter notes from the start of the block, over the bar lines.</summary>
    /// <param name="span">The bars of the block.</param>
    /// <param name="quarters">The quarter notes.</param>
    /// <returns>The frame.</returns>
    public static long Quarter(SongSpan span, double quarters) => span.Clock.FrameOf(1, (long)Math.Round(quarters * QuarterMicros));

    /// <summary>How many steps a bar has when a step is a note value: 16 sixteenths in 4/4, 14 in 7/8.</summary>
    /// <param name="r">The request.</param>
    /// <param name="bar">The bar of the block, from 1.</param>
    /// <param name="perQuarter">The steps of one quarter note (4 is a sixteenth note).</param>
    /// <returns>At least 1.</returns>
    public static int Count(RenderRequest r, int bar, int perQuarter) => Math.Max(1, (int)Math.Round(perQuarter * r.BeatsOf(bar)));
}

/// <summary>
/// The steps of the bars of a block that plays a pattern of its own (drums, a strum): which bars, how many steps each has, and where every step is. In a song with one tempo
/// and one meter all bars have the same steps, with the rounding they always had; in a song with later meters a bar has as many steps as fit it, so a pattern longer than the
/// bar is cut at the bar line (AMP7133) and starts again in the next bar.
/// </summary>
/// <param name="r">The request.</param>
/// <param name="steps">The steps of a bar where the block starts.</param>
internal sealed class BarGrid(RenderRequest r, int steps)
{
    private readonly int whole = r.Span is null ? r.SamplesPerBar / steps : 0;

    /// <summary>Gets the steps of a bar where the block starts: what a pattern of one bar is written in.</summary>
    public int Steps => steps;

    /// <summary>Gets the first frame of bar 1, seen from the start of the take (0 in a full build).</summary>
    public int First => r.Span is null ? (1 - r.FirstBar) * r.SamplesPerBar : 0;

    /// <summary>The bars that play, in order.</summary>
    /// <param name="before">Whether the bars before the range come too, and one after it: a hit of them may ring or start inside the range.</param>
    /// <returns>The bars, from 1.</returns>
    public IEnumerable<int> Bars(bool before) => r.Span is { } span
        ? span.Active.Where(b => b >= 1 && b <= span.Bars).Order()
        : r.ActiveBars.Where(b => before ? b <= r.FirstBar + r.BarCount : b >= r.FirstBar && b < r.FirstBar + r.BarCount).Order();

    /// <summary>The first frame of a bar.</summary>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The frame in the take.</returns>
    public int Start(int bar) => r.Span is { } span ? (int)span.Clock.BarStart(bar) : (bar - r.FirstBar) * r.SamplesPerBar;

    /// <summary>The steps of a bar.</summary>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>At least 1.</returns>
    public int Count(int bar) => r.Span is null ? steps : Math.Max(1, (int)Math.Round(steps * r.BeatsOf(bar) / r.BaseBeats));

    /// <summary>The first frame of a step.</summary>
    /// <param name="bar">The bar, from 1.</param>
    /// <param name="step">The step, from 0.</param>
    /// <returns>The frame in the take.</returns>
    public int At(int bar, int step) => r.Span is null ? Start(bar) + (step * whole) : (int)BarSteps.Start(r, bar - 1, step, Count(bar));

    /// <summary>The frames of a step.</summary>
    /// <param name="bar">The bar, from 1.</param>
    /// <param name="step">The step, from 0.</param>
    /// <returns>The frames.</returns>
    public int Length(int bar, int step) => r.Span is null ? whole : Math.Max(1, At(bar, step + 1) - At(bar, step));

    /// <summary>The bar a frame lies in.</summary>
    /// <param name="frame">The frame in the take.</param>
    /// <returns>The bar, from 1.</returns>
    public int BarOf(int frame) => r.Span is { } span
        ? Math.Clamp(span.Clock.BarAt(Math.Max(0, frame)), 1, span.Bars)
        : r.FirstBar + Math.Clamp(frame / r.SamplesPerBar, 0, r.BarCount - 1);

    /// <summary>The first frame of a quarter note of a bar.</summary>
    /// <param name="r">The request.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <param name="beat">The quarter note, from 0.</param>
    /// <returns>The frame in the take.</returns>
    public static int Beat(RenderRequest r, int bar, int beat) => r.Span is { } span
        ? (int)Math.Min(span.Clock.BarStart(bar + 1), span.Clock.FrameOf(bar, beat * 1_000_000L))
        : ((bar - r.FirstBar) * r.SamplesPerBar) + (beat * (int)(r.SamplesPerBar / r.BeatsPerBar));

    /// <summary>The warning that a pattern is cut at a shorter bar (AMP7133): one for the block, about the first such bar.</summary>
    /// <param name="pattern">The steps of the longest pattern of the block.</param>
    /// <returns>The sentence, or null when every bar has room.</returns>
    public string? Cut(int pattern)
    {
        if (r.Span is null) return null;
        int wanted = Math.Min(pattern, steps), bar = Bars(before: false).FirstOrDefault(b => Count(b) < wanted);
        return bar == 0
            ? null
            : $"AMP7133: {r.Block.Name}: the pattern has {wanted} steps and bar {bar} of the block has room for {Count(bar)}; it is cut at that bar line";
    }

    /// <summary>The notes a block got, by the bars of the song: what a renderer that asks for the notes of one bar reads.</summary>
    /// <param name="r">The request.</param>
    /// <returns>The same request in a song with one tempo and one meter.</returns>
    public static RenderRequest InBars(RenderRequest r) => r.Span is { } span ? r with { Inputs = span.Inputs } : r;

    /// <summary>Adds the warning of <see cref="Cut"/> to what a block made.</summary>
    /// <param name="made">What the block made.</param>
    /// <param name="pattern">The steps of the longest pattern of the block.</param>
    /// <returns>The same with the warning, or as it was.</returns>
    public IReadOnlyList<RenderOutput> Warned(IReadOnlyList<RenderOutput> made, int pattern)
    {
        if (Cut(pattern) is not { } text) return made;
        RenderOutput? before = made.FirstOrDefault(o => o.Role == "warnings");
        if (before is { Data.Length: > 0 }) text = System.Text.Encoding.UTF8.GetString(before.Data) + "\n" + text;
        return [.. made.Where(o => o.Role != "warnings"), new RenderOutput("warnings", System.Text.Encoding.UTF8.GetBytes(text))];
    }
}
