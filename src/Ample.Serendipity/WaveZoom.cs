namespace Ample.Serendipity;

/// <summary>
/// The part of the song that the player strip shows: where it starts and how many seconds it spans. Zooming keeps the moment under the mouse in its place, scrolling moves
/// the window, and both stay inside the song. No window is needed.
/// </summary>
/// <param name="Start">The first second that is shown.</param>
/// <param name="Span">How many seconds are shown.</param>
public readonly record struct WaveZoom(double Start, double Span)
{
    /// <summary>The fewest seconds the strip zooms in to.</summary>
    public const double MinSpan = 1;

    /// <summary>Gets the whole song.</summary>
    /// <param name="total">The length of the song.</param>
    /// <returns>The view of all of it.</returns>
    public static WaveZoom All(double total) => new(0, Math.Max(0, total));

    /// <summary>Gets the last second that is shown.</summary>
    public double End => Start + Span;

    /// <summary>Tells whether the view shows less than the whole song.</summary>
    /// <param name="total">The length of the song.</param>
    /// <returns>True when zoomed in.</returns>
    public bool IsZoomed(double total) => total > 0 && Span < total * 0.999;

    /// <summary>Holds a view inside a song of a length: the span between <see cref="MinSpan"/> (or the song when shorter) and the song, the start inside it.</summary>
    /// <param name="total">The length of the song.</param>
    /// <returns>The view.</returns>
    public WaveZoom Clamp(double total)
    {
        if (total <= 0 || !double.IsFinite(Start) || !double.IsFinite(Span)) return All(Math.Max(0, total));
        double span = Math.Clamp(Span, Math.Min(MinSpan, total), total);
        return new WaveZoom(Math.Clamp(Start, 0, total - span), span);
    }

    /// <summary>Zooms around a moment, which stays at the same place on the strip.</summary>
    /// <param name="factor">More than 1 zooms in (shows less), less than 1 zooms out.</param>
    /// <param name="anchor">The moment that stays put (the one under the mouse).</param>
    /// <param name="total">The length of the song.</param>
    /// <returns>The new view.</returns>
    public WaveZoom ZoomAround(double factor, double anchor, double total)
    {
        if (factor <= 0 || !double.IsFinite(factor) || Span <= 0) return Clamp(total);
        double share = Math.Clamp((anchor - Start) / Span, 0, 1);
        double span = Math.Clamp(Span / factor, Math.Min(MinSpan, total), total);
        return new WaveZoom(anchor - share * span, span).Clamp(total);
    }

    /// <summary>Moves the view by a number of seconds.</summary>
    /// <param name="seconds">Positive moves later.</param>
    /// <param name="total">The length of the song.</param>
    /// <returns>The new view.</returns>
    public WaveZoom ScrollBy(double seconds, double total) => (this with { Start = Start + seconds }).Clamp(total);

    /// <summary>Centres the view on a moment, keeping its span.</summary>
    /// <param name="seconds">The moment.</param>
    /// <param name="total">The length of the song.</param>
    /// <returns>The new view.</returns>
    public WaveZoom CentreOn(double seconds, double total) => (this with { Start = seconds - Span / 2 }).Clamp(total);

    /// <summary>Keeps a moment (the play position) in view: when it is outside, the view turns the page so the moment is a tenth in.</summary>
    /// <param name="seconds">The moment.</param>
    /// <param name="total">The length of the song.</param>
    /// <returns>The view, the same when the moment is already in it.</returns>
    public WaveZoom Follow(double seconds, double total) =>
        seconds >= Start && seconds <= End ? this : (this with { Start = seconds - Span / 10 }).Clamp(total);

    /// <summary>Gets the position on a strip of a moment (not held inside the strip: a moment outside the view is outside it).</summary>
    /// <param name="seconds">The moment.</param>
    /// <param name="width">The width of the strip.</param>
    /// <returns>The position in pixels.</returns>
    public double XOf(double seconds, double width) => Span <= 0 || !double.IsFinite(seconds) ? 0 : (seconds - Start) / Span * width;

    /// <summary>Gets the moment that a position on the strip stands for (held inside the view).</summary>
    /// <param name="x">The position.</param>
    /// <param name="width">The width of the strip.</param>
    /// <returns>The moment in seconds.</returns>
    public double SecondsAt(double x, double width) =>
        width <= 0 || Span <= 0 || !double.IsFinite(x) ? Start : Start + Math.Clamp(x / width, 0, 1) * Span;
}

/// <summary>
/// The peaks of a waveform at several resolutions, each level half the columns of the one before, so a view draws about one column per pixel whatever the zoom
/// (the drawing costs the width of the strip, never the length of the song).
/// </summary>
public sealed class WavePyramid
{
    private readonly List<(float[] Min, float[] Max)> levels = [];

    /// <summary>Initializes a new instance of the <see cref="WavePyramid"/> class from the finest peaks.</summary>
    /// <param name="peaks">The peaks.</param>
    public WavePyramid(WavePeaks peaks)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        Seconds = peaks.Seconds;
        float[] min = peaks.Min, max = peaks.Max;
        levels.Add((min, max));
        while (min.Length > 64)
        {
            int n = (min.Length + 1) / 2;
            float[] nextMin = new float[n], nextMax = new float[n];
            for (int i = 0; i < n; i++)
            {
                int a = 2 * i, b = Math.Min(2 * i + 1, min.Length - 1);
                nextMin[i] = Math.Min(min[a], min[b]);
                nextMax[i] = Math.Max(max[a], max[b]);
            }

            levels.Add((nextMin, nextMax));
            min = nextMin;
            max = nextMax;
        }
    }

    /// <summary>Gets the length of the audio in seconds.</summary>
    public double Seconds { get; }

    /// <summary>Gets the number of levels.</summary>
    public int Levels => levels.Count;

    /// <summary>Gets the columns of a level.</summary>
    /// <param name="level">The level (0 is the finest).</param>
    /// <returns>The lowest and the highest sample of each column.</returns>
    public (float[] Min, float[] Max) Level(int level) => levels[Math.Clamp(level, 0, levels.Count - 1)];

    /// <summary>Picks the coarsest level that still has at least one column per pixel for a view (the finest when none has).</summary>
    /// <param name="span">The seconds that are shown.</param>
    /// <param name="width">The pixels they are shown on.</param>
    /// <returns>The level.</returns>
    public int LevelFor(double span, double width)
    {
        if (span <= 0 || width <= 0 || Seconds <= 0) return levels.Count - 1;
        double needed = width * Seconds / span;   // columns over the whole song for one column per pixel
        for (int level = levels.Count - 1; level >= 0; level--)
        {
            if (levels[level].Min.Length >= needed) return level;
        }

        return 0;
    }
}
