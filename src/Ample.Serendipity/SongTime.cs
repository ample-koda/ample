using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The times the windows of the Studio work with (twin: web/app/song-time.js), asked of the composition line that plays or is shown. A song with one tempo and one meter gives the plain
/// numbers it always gave; one with later tempos or meters is read by its clock.
/// </summary>
public static class SongTime
{
    /// <summary>The composition line as a block sees it: the tempo and the meter of the bar where it starts, and the later ones counted from there.</summary>
    /// <param name="doc">The song, or null.</param>
    /// <param name="block">The name of the block.</param>
    /// <returns>The line; the song's own one when nothing changes, null without a song.</returns>
    public static ProjectInfo? Here(AmpleDocument? doc, string? block)
    {
        if (!SongPlaces.Changes(doc?.Project)) return doc?.Project;
        BlockNode? node = doc!.Blocks.FirstOrDefault(b => b.Name == block);
        return node is null ? doc.Project : SongPlaces.From(doc.Project, SongPlaces.Origin(node));
    }

    /// <summary>The seconds from bar 1 to a place, as a time of the player.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bar">The place, from 1.</param>
    /// <returns>The time.</returns>
    public static TimeSpan At(ProjectInfo? project, double bar) => TimeSpan.FromSeconds(Math.Max(0, SongPlaces.SecondsAt(project, bar)));

    /// <summary>The time a loop range of whole bars starts and ends.</summary>
    /// <param name="range">The bars.</param>
    /// <param name="project">The composition line, or null.</param>
    /// <returns>The region.</returns>
    public static PlayRegion Region(LoopRange range, ProjectInfo? project) => SongPlaces.Changes(project)
        ? new PlayRegion(SongPlaces.SecondsAt(project, range.Start), SongPlaces.SecondsAt(project, range.End + 1))
        : PlayRegion.FromBars(range, project?.Tempo ?? 120, project?.BeatsPerBar ?? 4);

    /// <summary>The whole bars a region covers (both ends on a bar line, within a millisecond), or null when it is free.</summary>
    /// <param name="region">The region.</param>
    /// <param name="project">The composition line, or null.</param>
    /// <returns>The bars, or null.</returns>
    public static LoopRange? Bars(PlayRegion region, ProjectInfo? project)
    {
        if (!SongPlaces.Changes(project)) return region.AsBars(project?.Tempo ?? 120, project?.BeatsPerBar ?? 4);
        int first = (int)Math.Round(SongPlaces.BarsAt(project, region.From)), after = (int)Math.Round(SongPlaces.BarsAt(project, region.To));
        bool On(double seconds, int bar) => Math.Abs(SongPlaces.SecondsAt(project, bar) - seconds) <= 0.001;
        return first >= 1 && after > first && On(region.From, first) && On(region.To, after) ? new LoopRange(first, after - 1) : null;
    }

    /// <summary>The first bar line at or after a time.</summary>
    /// <param name="project">The composition line.</param>
    /// <param name="seconds">The time from bar 1.</param>
    /// <returns>The time of the line.</returns>
    public static double NextBar(ProjectInfo? project, double seconds) =>
        SongPlaces.SecondsAt(project, Math.Ceiling(SongPlaces.BarsAt(project, Math.Max(0, seconds)) - 1e-9));

    /// <summary>The nearest beat (a quarter note) to a time.</summary>
    /// <param name="project">The composition line.</param>
    /// <param name="seconds">The time from bar 1.</param>
    /// <returns>The time of the beat.</returns>
    public static double NearestBeat(ProjectInfo? project, double seconds)
    {
        double quarters = Math.Round(SongPlaces.QuartersAt(project, SongPlaces.BarsAt(project, Math.Max(0, seconds))));
        return SongPlaces.SecondsAt(project, SongPlaces.BarsOfQuarters(project, quarters));
    }

    /// <summary>How many whole bars a sound fills from a bar on (at least 1).</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="seconds">The length of the sound.</param>
    /// <param name="bar">The bar it starts in, from 1.</param>
    /// <returns>The bars.</returns>
    public static int BarsOf(ProjectInfo? project, double seconds, int bar)
    {
        if (!SongPlaces.Changes(project)) return FileBlocks.BarsOf(seconds, project?.Tempo ?? 120, project?.BeatsPerBar ?? 4);
        if (!double.IsFinite(seconds) || seconds <= 0) return 1;
        double end = SongPlaces.BarsAt(project, SongPlaces.SecondsAt(project, bar) + seconds);
        return (int)Math.Clamp(Math.Ceiling(end - bar - 1e-6), 1, TimelineEdits.MaxBar);
    }

    /// <summary>How many whole bars notes fill from a bar on (at least 1).</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="quarters">Where the last of them ends, in quarter notes.</param>
    /// <param name="bar">The bar they start in, from 1.</param>
    /// <returns>The bars.</returns>
    public static int BarsOfQuarters(ProjectInfo? project, double quarters, int bar = 1) => SongPlaces.Changes(project)
        ? Math.Max(1, (int)Math.Ceiling(SongPlaces.BarsOfQuarters(project, SongPlaces.QuartersAt(project, bar) + quarters) - bar - 1e-6))
        : Math.Max(1, (int)Math.Ceiling(quarters / (project?.BeatsPerBar ?? 4)));
}
