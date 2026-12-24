using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The bars of a song on a screen (twin: web/lib/bar-axis.mjs). A bar is as wide as it is long in quarter notes: bars of one meter are all of one width, a bar of 7/8 in a song in 4/4 is
/// an eighth narrower. A tempo changes no width: the axis is musical time, and seconds are asked of the clock of the song. A view keeps its scroll and its zoom in measures, the width of
/// a bar in the meter the song starts with, so a song in one meter keeps its plain arithmetic. Bars count from 0 here, as the views do (0 is the start of bar 1).
/// </summary>
public sealed class BarAxis
{
    private readonly double first;

    /// <summary>Initializes a new instance of the <see cref="BarAxis"/> class.</summary>
    /// <param name="project">The composition line, or null (120 beats per minute in 4/4).</param>
    public BarAxis(ProjectInfo? project)
    {
        Project = project;
        first = SongPlaces.BeatsIn(project, 1);
        Changes = SongPlaces.Changes(project);
        Even = !Changes || !project!.Timeline!.Entries.Any(e => e.IsMeter);
    }

    /// <summary>Gets the composition line the axis was made for.</summary>
    public ProjectInfo? Project { get; }

    /// <summary>Gets whether the song has later tempos or meters: time is then not a plain number of seconds per bar.</summary>
    public bool Changes { get; }

    /// <summary>Gets whether every bar has the same width.</summary>
    public bool Even { get; }

    /// <summary>The measures from the start of the song to a bar.</summary>
    /// <param name="bar0">The bar, from 0, with a fraction.</param>
    /// <returns>The measures.</returns>
    public double Measures(double bar0) => Even ? bar0 : SongPlaces.QuartersAt(Project, bar0 + 1) / first;

    /// <summary>The bar at a number of measures.</summary>
    /// <param name="measures">The measures from the start of the song.</param>
    /// <returns>The bar, from 0, with a fraction.</returns>
    public double BarAt(double measures) => Even ? measures : SongPlaces.BarsOfQuarters(Project, measures * first) - 1;

    /// <summary>The quarter notes of a bar.</summary>
    /// <param name="bar0">The bar, from 0.</param>
    /// <returns>The quarter notes.</returns>
    public double BeatsIn(int bar0) => Even ? first : SongPlaces.BeatsIn(Project, bar0 + 1);

    /// <summary>The seconds from the start of the song to a bar.</summary>
    /// <param name="bar0">The bar, from 0, with a fraction.</param>
    /// <returns>The seconds.</returns>
    public double SecondsAt(double bar0) => SongPlaces.SecondsAt(Project, bar0 + 1);

    /// <summary>The bar that sounds at a number of seconds from the start of the song.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <returns>The bar, from 0, with a fraction.</returns>
    public double BarAtSeconds(double seconds) => SongPlaces.BarsAt(Project, seconds) - 1;

    /// <summary>The bars of a range that get a number on a ruler: every <paramref name="step"/> bars, and every bar where the meter changes.</summary>
    /// <param name="from">The first bar, from 0.</param>
    /// <param name="to">The last bar.</param>
    /// <param name="step">The bars between two numbers.</param>
    /// <returns>The bars, with the meter where it changes (else null).</returns>
    public IEnumerable<(int Bar, string? Meter)> Labels(int from, int to, int step)
    {
        for (int bar = Math.Max(0, from); bar <= to; bar++)
        {
            bool changed = !Even && bar > 0 && SongPlaces.MeterAt(Project, bar + 1) != SongPlaces.MeterAt(Project, bar);
            if (changed) yield return (bar, MeterText(bar));
            else if (bar % step == 0) yield return (bar, null);
        }
    }

    /// <summary>The meter of a bar as it is written.</summary>
    /// <param name="bar0">The bar, from 0.</param>
    /// <returns>For example 7/8.</returns>
    public string MeterText(int bar0)
    {
        (int top, int bottom) = SongPlaces.MeterAt(Project, bar0 + 1);
        return $"{top}/{bottom}";
    }

    /// <summary>The numbers on the ruler of a view, with the room each has up to the next one: every bar where the meter changes says its meter.</summary>
    /// <param name="view">The view.</param>
    /// <param name="from">The first bar, from 0.</param>
    /// <param name="to">The last bar.</param>
    /// <param name="step">The bars between two numbers.</param>
    /// <returns>The x of the bar line, the pixels for the text and the text.</returns>
    public IReadOnlyList<(double X, double Room, string Text)> Ruler(IBarView view, int from, int to, int step)
    {
        ArgumentNullException.ThrowIfNull(view);
        List<(int Bar, string? Meter)> bars = [.. Labels(from, to + step, step)];
        List<(double, double, string)> found = [];
        for (int i = 0; i + 1 < bars.Count; i++)
        {
            string number = (bars[i].Bar + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            double x = view.XOfBar(bars[i].Bar);
            found.Add((x, view.XOfBar(bars[i + 1].Bar) - x - 6, bars[i].Meter is { } meter ? $"{number}  {meter}" : number));
        }

        return found;
    }

    /// <summary>The seconds of a take that a clip shows: a take starts at <paramref name="takeStart"/>, and the left edge of the clip shows the sound of <paramref name="soundAt"/>.</summary>
    /// <param name="soundAt">The bar (from 1) whose sound the left edge shows.</param>
    /// <param name="length">The bars of the clip.</param>
    /// <param name="takeStart">The bar (from 1) where the take starts.</param>
    /// <returns>The start and the end in seconds of the take.</returns>
    public (double From, double To) TakeSpan(double soundAt, double length, int takeStart)
    {
        double origin = SecondsAt(takeStart - 1);
        return (SecondsAt(soundAt - 1) - origin, SecondsAt(soundAt - 1 + length) - origin);
    }

    /// <summary>Where the sound of a take lies on a view of a song with later tempos or meters.</summary>
    /// <param name="view">The view.</param>
    /// <param name="takeStart">The bar (from 1) where the take starts.</param>
    /// <param name="shift">The bars that the clip stands away from its sound, while it is dragged.</param>
    /// <returns>The x of a time of the take and the time at an x, or null when time runs evenly over the view: a waveform then needs no map.</returns>
    public WaveMap? MapOf(IBarView view, int takeStart, int shift)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (!Changes) return null;
        double origin = SecondsAt(takeStart - 1);
        return new WaveMap(t => view.XOfBar(BarAtSeconds(origin + t) + shift), x => SecondsAt(view.BarOfX(x) - shift) - origin);
    }
}

/// <summary>Where the time of a take lies on a view whose bars are not all as long in time as they are wide.</summary>
/// <param name="XOf">The x of a time in the take, in seconds.</param>
/// <param name="TimeAt">The time at an x.</param>
public sealed record WaveMap(Func<double, double> XOf, Func<double, double> TimeAt);
