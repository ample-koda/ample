using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One chip of the tempo lane: a tempo or a meter of the song, at its place on the bars.</summary>
/// <param name="IsMeter">Whether it is a meter.</param>
/// <param name="Entry">The later tempo or meter, or null for the one the song starts with.</param>
/// <param name="Place">Where it begins: a bar from 0, with a fraction.</param>
/// <param name="Until">Where a tempo that takes its time has arrived; else the place itself.</param>
/// <param name="Label">What the chip says.</param>
/// <param name="Tip">The sentence that explains it.</param>
public sealed record TempoLaneItem(bool IsMeter, TimelineEntry? Entry, double Place, double Until, string Label, string Tip);

/// <summary>What the tempo lane and the tempo box show and ask for, without a window (twin: web/lib/tempo-lane.mjs). The song is written by the timeline edits of the language.</summary>
public static class TempoLaneItems
{
    /// <summary>The chips of the lane, in the order of the song: the tempo and the meter it starts with, and every later one.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <returns>The chips.</returns>
    public static IReadOnlyList<TempoLaneItem> Of(ProjectInfo? project)
    {
        string tempo = Number(project?.Tempo ?? 120), meter = $"{project?.MeterNumerator ?? 4}/{project?.MeterDenominator ?? 4}";
        List<TempoLaneItem> items =
        [
            new(false, null, 0, 0, tempo, $"The song starts at {tempo} BPM."),
            new(true, null, 0, 0, meter, $"The song starts in {meter}."),
        ];
        foreach (TimelineEntry e in project?.Timeline?.Entries ?? [])
        {
            double place = Place(project, e);
            if (e.IsMeter)
            {
                items.Add(new TempoLaneItem(true, e, place, place, $"{e.Numerator}/{e.Denominator}", $"{e.Numerator}/{e.Denominator} from bar {e.Bar}."));
                continue;
            }

            string glide = e.OverBars == 0 ? string.Empty : $" It gets there in {e.OverBars} bar{(e.OverBars == 1 ? string.Empty : "s")}.";
            items.Add(new TempoLaneItem(false, e, place, place + e.OverBars, Number(e.Tempo), $"{Number(e.Tempo)} BPM from bar {e.Bar}.{glide}"));
        }

        return [.. items.OrderBy(i => i.Place)];
    }

    /// <summary>Where an entry begins.</summary>
    /// <param name="project">The composition line.</param>
    /// <param name="entry">The entry.</param>
    /// <returns>A bar from 0, with a fraction.</returns>
    public static double Place(ProjectInfo? project, TimelineEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        double beats = entry.Beat.Value - 1;
        return beats == 0 ? entry.Bar - 1 : SongPlaces.BarsOfQuarters(project, SongPlaces.QuartersAt(project, entry.Bar) + beats) - 1;
    }

    /// <summary>An entry at another bar; its beat stays.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The moved entry, or null when nothing changes.</returns>
    public static TimelineEntry? Moved(TimelineEntry entry, int bar)
    {
        ArgumentNullException.ThrowIfNull(entry);
        int to = Math.Clamp(bar, 1, Ample.Language.SongTimeline.LastBar);
        return to == entry.Bar ? null : entry with { Bar = to };
    }

    /// <summary>The number the tempo box shows for a bar: the tempo written there, not the one halfway to it.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The number.</returns>
    public static string TempoAt(ProjectInfo? project, int bar) => Number(Ample.Language.SongTimeline.InForce(project, bar, false)?.Tempo ?? project?.Tempo ?? 120);

    /// <summary>What a new number in the tempo box changes, with the cursor in a bar.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The sentence.</returns>
    public static string TempoTip(ProjectInfo? project, int bar) => Ample.Language.SongTimeline.InForce(project, bar, false) is { } entry
        ? $"The tempo in bar {bar}: this changes \"{entry}\"."
        : $"The tempo in bar {bar}: this changes the tempo the song starts with.";

    /// <summary>A tempo as the song writes it.</summary>
    /// <param name="tempo">Beats per minute.</param>
    /// <returns>At most four decimals.</returns>
    public static string Number(double tempo) => tempo.ToString("0.####", CultureInfo.InvariantCulture);
}
