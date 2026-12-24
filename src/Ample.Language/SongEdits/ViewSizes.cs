namespace Ample.Language;

/// <summary>
/// The size lines of the <c>view { }</c> block of a song (<c>size "llama:llama" 0.75</c>), the same lines web/lib/view-lines.mjs writes; the Delay Llama avatar keeps its size
/// there (plan/native-studio-gaps.md S2), 1 when there is no line. A change touches only that size line: pins, groups, sections and the rest of the view block stay.
/// </summary>
public static class ViewSizes
{
    /// <summary>The smallest size of a llama.</summary>
    public const double MinLlama = 0.5;

    /// <summary>The largest size of a llama.</summary>
    public const double MaxLlama = 1.25;

    /// <summary>The key of the size of the llama of a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The key.</returns>
    public static string LlamaKey(string block) => "llama:" + block;

    /// <summary>A size held between the limits of a llama, in steps of 0.05.</summary>
    /// <param name="scale">The size.</param>
    /// <returns>The size it gets.</returns>
    public static double SnapLlama(double scale) => double.IsFinite(scale) ? Math.Clamp(Snap(scale), MinLlama, MaxLlama) : 1;

    /// <summary>The size of a key as it is written: in steps of 0.05, as the handles of both Studios give it.</summary>
    /// <param name="scale">The size.</param>
    /// <returns>The size in steps.</returns>
    public static double Snap(double scale) => WebRounding.HalfUp(scale * 20) / 20;

    /// <summary>The size written for a key, or null when there is no line.</summary>
    /// <param name="text">The song.</param>
    /// <param name="key">The key (<see cref="LlamaKey"/> for a llama).</param>
    /// <returns>The size, or null.</returns>
    public static double? Read(string text, string key) => ViewLines.Parse(text).Sizes.TryGetValue(key, out double scale) ? scale : null;

    // the line of a key gets its new size (null or 1: it goes); an older comment line of the key goes too, for it would still count
    internal static string? Set(List<string> lines, string key, double? scale)
    {
        string? written = scale is { } s && Snap(s) != 1 ? "  size " + ViewLines.Word(key) + " " + ViewLines.NumberText(Snap(s)) : null;
        lines.RemoveAll(l => LegacyKey(l) == key);
        ViewBlockLines.Replace(lines, [.. ViewBlockLines.Rows(lines, "size").Where(r => r.Words.Count == 3 && r.Words[1] == key).Select(r => r.Index)], written);
        return null;
    }

    private static string? LegacyKey(string line)
    {
        string row = ViewLines.JsTrim(line);
        int cut = row.LastIndexOf(' ');
        return row.StartsWith(ViewLines.LegacySize, StringComparison.Ordinal) && cut > ViewLines.LegacySize.Length ? row[ViewLines.LegacySize.Length..cut] : null;
    }
}
