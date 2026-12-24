namespace Ample.Language;

/// <summary>
/// Places of a song in seconds, quarter notes and bars for the views and the texts around the sound: rulers, tips, a cursor, a length. With one tempo and one meter these are the
/// plain formulas they always were; a song with later ones is asked through its <see cref="SongClock"/>. Bars count from 1; 2.5 is halfway bar 2.
/// </summary>
public static class SongPlaces
{
    private const int Rate = 48_000;

    // the clock of the song that is shown: a view asks it for every line it draws
    [ThreadStatic]
    private static (ProjectInfo Project, SongClock Clock)? last;

    /// <summary>Whether the tempo or the meter changes in the song.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <returns>True for a song with later tempos or meters.</returns>
    public static bool Changes(ProjectInfo? project) => project?.Timeline is { Entries.Count: > 0 };

    /// <summary>The seconds from the start of the song to a place.</summary>
    /// <param name="project">The composition line, or null (120 beats per minute in 4/4).</param>
    /// <param name="bars">The place; below 1 it is before the song.</param>
    /// <returns>The seconds.</returns>
    public static double SecondsAt(ProjectInfo? project, double bars) =>
        Changes(project) && bars >= 1 ? Clock(project!).FrameAt(bars) / Rate : (bars - 1) * BeatsPerBar(project) * 60 / Tempo(project);   // this order of work, as the plain songs always had

    /// <summary>The place at a number of seconds from the start of the song.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="seconds">The seconds.</param>
    /// <returns>The place; 1 is the start.</returns>
    public static double BarsAt(ProjectInfo? project, double seconds) =>
        Changes(project) && seconds >= 0 ? Clock(project!).BarsAt(seconds * Rate) : 1 + (seconds / BarSeconds(project));

    /// <summary>The quarter notes from the start of the song to a place.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bars">The place.</param>
    /// <returns>The quarter notes.</returns>
    public static double QuartersAt(ProjectInfo? project, double bars)
    {
        if (!Changes(project) || bars < 1) return (bars - 1) * BeatsPerBar(project);
        int bar = (int)Math.Floor(bars);
        ClipBars clip = Clock(project!).ClipBars();
        return (clip.Start(bar) / 1_000_000.0) + ((bars - bar) * clip.Beats(bar));
    }

    /// <summary>The place at a number of quarter notes from the start of the song.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="quarters">The quarter notes.</param>
    /// <returns>The place.</returns>
    public static double BarsOfQuarters(ProjectInfo? project, double quarters)
    {
        if (!Changes(project) || quarters < 0) return 1 + (quarters / BeatsPerBar(project));
        ClipBars clip = Clock(project!).ClipBars();
        (int bar, long into) = clip.Place((long)Math.Round(quarters * 1_000_000));
        return bar + (into / 1_000_000.0 / clip.Beats(bar));
    }

    /// <summary>The quarter notes of a bar.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bar">The bar.</param>
    /// <returns>4 in 4/4, 3.5 in 7/8.</returns>
    public static double BeatsIn(ProjectInfo? project, int bar) => Changes(project) ? Clock(project!).BeatsInBar(Math.Max(1, bar)) : BeatsPerBar(project);

    /// <summary>The quarter notes of the first bar of a block: what its steps and its patterns count with.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="block">The block.</param>
    /// <returns>The quarter notes.</returns>
    public static double BeatsOf(ProjectInfo? project, BlockNode block) => ClipBars.Of(project, block).FirstBeats;

    /// <summary>The tempo at a place.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bars">The place.</param>
    /// <returns>Beats per minute.</returns>
    public static double TempoAt(ProjectInfo? project, double bars) =>
        Changes(project) && bars >= 1 ? Clock(project!).TempoAt((long)Clock(project!).FrameAt(bars)) : project?.Tempo ?? 120;

    /// <summary>The tempo where a block starts.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="block">The block.</param>
    /// <returns>Beats per minute.</returns>
    public static double TempoOf(ProjectInfo? project, BlockNode block) => TempoAt(project, Origin(block));

    /// <summary>The meter of a bar.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bar">The bar.</param>
    /// <returns>The numbers above and below the line.</returns>
    public static (int Top, int Bottom) MeterAt(ProjectInfo? project, int bar) =>
        Changes(project) ? Clock(project!).MeterAt(Math.Max(1, bar)) : (project?.MeterNumerator ?? 4, project?.MeterDenominator ?? 4);

    /// <summary>The bar of the song where a block starts.</summary>
    /// <param name="block">The block.</param>
    /// <returns>Its first placement, or 1.</returns>
    public static int Origin(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parts.Count > 0 ? Math.Max(1, block.Parts.Min(p => p.At)) : 1;
    }

    /// <summary>The composition line as a block sees it that starts later: the tempo and the meter there, and the later ones counted from there.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="origin">The bar where it starts.</param>
    /// <returns>The line; the same one when nothing changes.</returns>
    public static ProjectInfo? From(ProjectInfo? project, int origin)
    {
        if (!Changes(project) || origin <= 1) return project;
        (int top, int bottom) = MeterAt(project, origin);
        List<TimelineEntry> later = [];
        foreach (TimelineEntry e in project!.Timeline!.Entries)
        {
            // a glide that is under way goes on from the tempo it has there; the rest of it is as long as it was
            int end = e.Bar + e.OverBars;
            if (e.Bar >= origin && !(e.Bar == origin && e.Beat.Value <= 1 && e.OverBars == 0)) later.Add(e with { Bar = e.Bar - origin + 1 });
            else if (!e.IsMeter && end > origin) later.Add(e with { Bar = 1, Beat = Ample.Tracker.Rational.One, OverBars = end - origin });
        }

        return project with
        {
            Tempo = Math.Round(TempoAt(project, origin), 4),
            MeterNumerator = top,
            MeterDenominator = bottom,
            Timeline = later.Count == 0 ? null : new SongTimeline(later),
        };
    }

    private static double BeatsPerBar(ProjectInfo? project) => project is { BeatsPerBar: > 0 } p && double.IsFinite(p.BeatsPerBar) ? p.BeatsPerBar : 4;

    private static double BarSeconds(ProjectInfo? project) => BeatsPerBar(project) * 60 / Tempo(project);

    private static double Tempo(ProjectInfo? project) => project is { Tempo: > 0 } p ? p.Tempo : 120;

    private static SongClock Clock(ProjectInfo project)
    {
        if (last is { } kept && ReferenceEquals(kept.Project, project)) return kept.Clock;
        SongClock made = SongClock.Of(project, Rate);
        last = (project, made);
        return made;
    }
}
