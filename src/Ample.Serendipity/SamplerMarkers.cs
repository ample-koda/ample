using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One marker of the waveform of a sampler: the option it edits, its name and where it is in the file.</summary>
/// <param name="Path">The option (<c>play.start</c>, <c>loop.end</c>).</param>
/// <param name="Label">The short name drawn at the marker.</param>
/// <param name="Ms">The place in the file in milliseconds.</param>
/// <param name="Fixed">True for a marker that is shown but not dragged (equal slices follow the count).</param>
public sealed record SamplerMarker(string Path, string Label, double Ms, bool Fixed = false);

/// <summary>
/// The pure rules of the waveform of the sampler editor: where the markers of a block stand in the file, which x a time has, and what is written when a marker is
/// moved. The loop points are written from the start of the played part, so a loop marker is moved by the start of the part when it is read or written.
/// </summary>
public static class SamplerMarkers
{
    /// <summary>The markers of a sampler block, in the order of the file.</summary>
    /// <param name="block">The block.</param>
    /// <param name="fileMs">The length of the file in milliseconds.</param>
    /// <returns>The markers; a loop marker only when the loop is not off.</returns>
    public static IReadOnlyList<SamplerMarker> Of(BlockNode block, double fileMs)
    {
        ArgumentNullException.ThrowIfNull(block);
        IReadOnlyDictionary<string, string> values = SectionRows.Values(block);
        double start = Read(values, "play.start", 0), end = Read(values, "play.end", 0);
        if (end <= 0 || end > fileMs) end = fileMs;
        List<SamplerMarker> markers = [new("play.start", "start", Math.Min(start, end)), new("play.end", "end", end)];
        string mode = values.GetValueOrDefault("loop.mode", "off").Trim();
        if (mode is not ("" or "off"))
        {
            double loopStart = Read(values, "loop.start", 0), loopEnd = Read(values, "loop.end", 0);
            double from = Math.Min(start, end) + loopStart, to = loopEnd <= 0 ? end : Math.Min(Math.Min(start, end) + loopEnd, end);
            markers.Add(new SamplerMarker("loop.start", "loop", Math.Min(from, to)));
            markers.Add(new SamplerMarker("loop.end", "loop end", to));
        }

        markers.AddRange(Slices(values, Math.Min(start, end), end));
        return markers;
    }

    /// <summary>The marks of the slices: where each part after the first starts. Equal parts follow <c>count</c> and are not dragged; <c>points</c> are dragged.</summary>
    /// <param name="values">The written options by path.</param>
    /// <param name="start">The start of the played part.</param>
    /// <param name="end">The end of the played part.</param>
    /// <returns>The markers; paths are <c>slice1</c>, <c>slice2</c> and so on.</returns>
    public static IReadOnlyList<SamplerMarker> Slices(IReadOnlyDictionary<string, string> values, double start, double end)
    {
        ArgumentNullException.ThrowIfNull(values);
        // mode transients: the build finds the starts in the sound; the peaks here cannot, so no marks rather than wrong ones
        if (values.GetValueOrDefault("slices.mode", "grid").Trim() == "transients") return [];
        int firstKey = (int)Read(values, "slices.first-key", 36);
        List<double> offsets = [];
        bool equal = false;
        if (values.TryGetValue("slices.points", out string? points) && points.Trim().Trim('"').Length > 0)
        {
            foreach (string word in points.Trim().Trim('"').Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                if (SectionRows.Number(word) is double ms && ms > 0) offsets.Add(ms);
            }
        }
        else if (Read(values, "slices.count", 0) is double count and > 1)
        {
            equal = true;
            double length = Math.Max(0, end - start);
            for (int i = 1; i < (int)Math.Min(count, 36); i++) offsets.Add(length * i / Math.Min(count, 36));
        }

        List<SamplerMarker> marks = [];
        for (int i = 0; i < offsets.Count; i++)
        {
            string name = "slice" + (i + 1).ToString(CultureInfo.InvariantCulture), key = "k" + (firstKey + i + 1).ToString(CultureInfo.InvariantCulture);
            marks.Add(new SamplerMarker(name, key, Math.Min(start + offsets[i], end), equal));
        }
        return marks;
    }

    /// <summary>The part of the file under a place and the key that plays it: a slice, or the whole played part.</summary>
    /// <param name="block">The block.</param>
    /// <param name="fileMs">The length of the file.</param>
    /// <param name="ms">The place.</param>
    /// <returns>The key and the part, or null where nothing plays or where only the build knows the slices.</returns>
    public static (int Pitch, double From, double To)? PartAt(BlockNode block, double fileMs, double ms)
    {
        ArgumentNullException.ThrowIfNull(block);
        IReadOnlyDictionary<string, string> values = SectionRows.Values(block);
        bool sliced = block.Sections.Any(s => s.Kind == "slices");
        if (sliced && values.GetValueOrDefault("slices.mode", "grid").Trim() == "transients") return null;
        IReadOnlyList<SamplerMarker> all = Of(block, fileMs);
        double start = all.First(m => m.Path == "play.start").Ms, end = all.First(m => m.Path == "play.end").Ms;
        if (ms < start || ms >= end) return null;
        if (!sliced)
        {
            string root = block.Parameters.LastOrDefault(p => p.Name == "root")?.Value ?? string.Empty;
            return ((int)Math.Clamp(SectionRows.Number(root) ?? 60, 0, 127), start, end);
        }

        List<double> starts = [start, .. all.Where(m => m.Path.StartsWith("slice", StringComparison.Ordinal)).Select(m => m.Ms)];
        int at = starts.FindLastIndex(s => s <= ms), pitch = (int)Read(values, "slices.first-key", 36) + at;
        return pitch is < 0 or > 127 ? null : (pitch, starts[at], at + 1 < starts.Count ? starts[at + 1] : end);
    }

    /// <summary>What a moved slice point writes: the whole list of points, ascending, each kept between its neighbours.</summary>
    /// <param name="path">The marker (<c>slice2</c>).</param>
    /// <param name="ms">The new place in the file.</param>
    /// <param name="all">The markers as they stand.</param>
    /// <returns>The option (<c>slices.points</c>) and the text of the list.</returns>
    public static (string Path, string Text) WriteSlice(string path, double ms, IReadOnlyList<SamplerMarker> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        double start = all.FirstOrDefault(m => m.Path == "play.start")?.Ms ?? 0;
        List<SamplerMarker> slices = [.. all.Where(m => m.Path.StartsWith("slice", StringComparison.Ordinal))];
        int at = slices.FindIndex(m => m.Path == path);
        List<double> offsets = [.. slices.Select(m => m.Ms - start)];
        if (at >= 0)
        {
            double low = at == 0 ? 1 : offsets[at - 1] + 1, high = at == offsets.Count - 1 ? double.MaxValue : offsets[at + 1] - 1;
            offsets[at] = Math.Clamp(ms - start, low, Math.Max(low, high));
        }

        return ("slices.points", string.Join(' ', offsets.Select(o => Math.Round(o).ToString(CultureInfo.InvariantCulture))));
    }

    /// <summary>The x of a time.</summary>
    /// <param name="ms">The time.</param>
    /// <param name="fileMs">The length of the file.</param>
    /// <param name="width">The width of the view.</param>
    /// <returns>The x, from 0 to width.</returns>
    public static double X(double ms, double fileMs, double width) => fileMs <= 0 || width <= 0 ? 0 : Math.Clamp(ms / fileMs, 0, 1) * width;

    /// <summary>The time at an x.</summary>
    /// <param name="x">The x.</param>
    /// <param name="fileMs">The length of the file.</param>
    /// <param name="width">The width of the view.</param>
    /// <returns>Whole milliseconds, from 0 to the length.</returns>
    public static double Ms(double x, double fileMs, double width) => width <= 0 ? 0 : Math.Round(Math.Clamp(x / width, 0, 1) * fileMs);

    /// <summary>What a marker moved to a time writes: the option path and its value. A loop point is written from the start of the played part.</summary>
    /// <param name="path">The option the marker edits.</param>
    /// <param name="ms">The new place in the file.</param>
    /// <param name="all">The markers as they stand, to keep the order (start before end, the loop inside the part).</param>
    /// <returns>The option and its text.</returns>
    public static (string Path, string Text) Write(string path, double ms, IReadOnlyList<SamplerMarker> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        double At(string p, double fallback) => all.FirstOrDefault(m => m.Path == p)?.Ms ?? fallback;
        if (path.StartsWith("slice", StringComparison.Ordinal)) return WriteSlice(path, ms, all);
        double start = At("play.start", 0), end = At("play.end", ms);
        double value = path switch
        {
            "play.start" => Math.Min(ms, end - 1),
            "play.end" => Math.Max(ms, start + 1),
            "loop.start" => Math.Clamp(ms, start, end) - start,
            _ => Math.Clamp(ms, start, end) - start,
        };
        return (path, Math.Max(0, Math.Round(value)).ToString(CultureInfo.InvariantCulture) + " ms");
    }

    private static double Read(IReadOnlyDictionary<string, string> values, string path, double fallback) =>
        values.TryGetValue(path, out string? text) && SectionRows.Number(text) is double v ? v : fallback;
}
