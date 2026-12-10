using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One zone of a sampler as written: the file, the key and velocity range, the root and the choke groups.</summary>
/// <param name="Path">The section path (<c>zone1</c>).</param>
/// <param name="File">The file of the zone, or empty.</param>
/// <param name="KeyLow">The lowest key.</param>
/// <param name="KeyHigh">The highest key.</param>
/// <param name="VelocityLow">The lowest velocity.</param>
/// <param name="VelocityHigh">The highest velocity.</param>
/// <param name="Root">The key at which the file sounds as recorded.</param>
/// <param name="Group">The choke group of the zone, a number or a name (<see cref="ChokeGroup"/>; empty: none).</param>
/// <param name="Cuts">The group the zone cuts (empty: none).</param>
public sealed record SamplerZone(string Path, string File, int KeyLow, int KeyHigh, int VelocityLow, int VelocityHigh, int Root, string Group, string Cuts)
{
    /// <summary>Gets the line of the zone list: the file name, the ranges and the root.</summary>
    public string Line =>
        string.Create(CultureInfo.InvariantCulture, $"{Path}  {System.IO.Path.GetFileName(File)}  keys {KeyLow}-{KeyHigh}  vel {VelocityLow}-{VelocityHigh}  root {Root}")
        + (Group.Length > 0 ? $"  group {Group}" : string.Empty) + (Cuts.Length > 0 ? $"  cuts {Cuts}" : string.Empty);
}

/// <summary>The pure rules of the zone list and the key map of the sampler editor.</summary>
public static class SamplerZones
{
    /// <summary>The zones of a block, in the order of the song.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The zones (none for a block without zones).</returns>
    public static IReadOnlyList<SamplerZone> Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        List<SamplerZone> zones = [];
        foreach (SectionNode s in block.Sections.Where(x => x.Kind == "zone"))
        {
            string Value(string name) => s.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim() ?? string.Empty;
            (int keyLow, int keyHigh) = Range(Value("keys"), 0, 127);
            (int velocityLow, int velocityHigh) = Range(Value("velocity"), 1, 127);
            zones.Add(new SamplerZone(s.Path, Value("file").Trim('"'), keyLow, keyHigh, velocityLow, velocityHigh, Int(Value("root"), 60), ChokeGroup.Of(s, "group"), ChokeGroup.Of(s, "cuts")));
        }

        return zones;
    }

    /// <summary>The file of the SFZ section of a block, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The project path, or null.</returns>
    public static string? SfzFile(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        SectionNode? sfz = block.Sections.FirstOrDefault(x => x.Kind == "sfz");
        string? file = sfz?.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"');
        return string.IsNullOrEmpty(file) ? null : file;
    }

    /// <summary>Reads a range written as <c>36-48</c> or one number; anything else gives the whole range.</summary>
    /// <param name="text">The text.</param>
    /// <param name="low">The lowest allowed.</param>
    /// <param name="high">The highest allowed.</param>
    /// <returns>The range, low not above high, inside the allowed range.</returns>
    public static (int Low, int High) Range(string text, int low, int high)
    {
        string[] parts = (text ?? string.Empty).Trim().Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length == 1 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int one)) return (Math.Clamp(one, low, high), Math.Clamp(one, low, high));
        CultureInfo inv = CultureInfo.InvariantCulture;
        if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, inv, out int a) && int.TryParse(parts[1], NumberStyles.None, inv, out int b))
        {
            a = Math.Clamp(a, low, high);
            b = Math.Clamp(b, low, high);
            return (Math.Min(a, b), Math.Max(a, b));
        }

        return (low, high);
    }

    /// <summary>The rectangle of a zone on the map: keys across, velocity up.</summary>
    /// <param name="zone">The zone.</param>
    /// <param name="width">The width of the map (128 keys).</param>
    /// <param name="height">The height of the map (127 velocities).</param>
    /// <returns>Left, top, width and height.</returns>
    public static (double X, double Y, double Width, double Height) Rect(SamplerZone zone, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(zone);
        double keyWidth = width / 128, step = height / 127;
        return (zone.KeyLow * keyWidth, height - (zone.VelocityHigh * step), (zone.KeyHigh - zone.KeyLow + 1) * keyWidth, ((zone.VelocityHigh - zone.VelocityLow) * step) + step);
    }

    private static int Int(string text, int fallback) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
}
