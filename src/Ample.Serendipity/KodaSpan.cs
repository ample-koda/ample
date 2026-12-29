using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A stretch of bars as a thing for Koda (pure): the clips, sections and markers in it, and the tempo and meter of the song.</summary>
public static class KodaSpan
{
    private const int MostNames = 40;

    /// <summary>The bars of a song as Koda says them.</summary>
    /// <param name="song">The parsed song.</param>
    /// <param name="clips">The clips as the Playlist places them.</param>
    /// <param name="range">The bars.</param>
    public static KodaItem Of(AmpleDocument song, IEnumerable<PlaylistClip> clips, LoopRange range)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(clips);
        double end = range.End + 1;   // the bar line after the last bar: a clip that begins there is not in it, one that ends at the first bar line neither
        List<string> placed = [.. clips.Where(c => c.Start < end && c.Start + c.Span > range.Start)
            .Select(c => c.Source == c.Block ? c.Block : $"{c.Block} (played by {c.Source})").Distinct(StringComparer.Ordinal)];
        List<string> parts = [.. SongSections.Read(song.Lines).Where(s => s.At <= range.End && s.Last >= range.Start).Select(s => $"{s.Name} (bars {s.At} to {s.Last})")];
        List<string> markers = [.. SongMarkers.Read(song.Lines).Where(m => m.At >= range.Start && m.At <= range.End).Select(m => $"{m.Name} at bar {m.At}")];
        return KodaItems.Span(range.Start, range.End, Some(placed), Some(parts), Some(markers), Clock(song.Project));
    }

    private static string Some(List<string> names) =>
        string.Join(", ", names.Take(MostNames)) + (names.Count > MostNames ? $" and {names.Count - MostNames} more" : string.Empty);

    private static string Clock(ProjectInfo? project) => project is null ? string.Empty
        : project.Timeline is not null ? "The tempo or the meter changes in this song: its composition block says where."
        : string.Create(CultureInfo.InvariantCulture, $"The song runs at {SongPlaces.TempoAt(project, 1):0.##} BPM in {SongPlaces.MeterAt(project, 1).Top}/{SongPlaces.MeterAt(project, 1).Bottom}.");
}
