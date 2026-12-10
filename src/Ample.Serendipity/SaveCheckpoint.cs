using System.Globalization;

namespace Ample.Serendipity;

/// <summary>The short automatic name of the checkpoint that Save all makes (todo N2): the time and the files that were saved ("Save all 14:05: a.amplet, b.lyr +2").</summary>
public static class SaveCheckpoint
{
    /// <summary>The most file names the name lists; the rest is counted.</summary>
    public const int ShownFiles = 3;

    /// <summary>Makes the name.</summary>
    /// <param name="at">The local time of the save.</param>
    /// <param name="files">The project paths (or names) of the saved files.</param>
    /// <returns>The name.</returns>
    public static string Name(DateTimeOffset at, IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        string time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        List<string> names = [.. files.Select(f => System.IO.Path.GetFileName(f.Replace('\\', '/'))).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (names.Count == 0) return "Save all " + time;
        string shown = string.Join(", ", names.Take(ShownFiles));
        return $"Save all {time}: {shown}" + (names.Count > ShownFiles ? " +" + (names.Count - ShownFiles).ToString(CultureInfo.InvariantCulture) : string.Empty);
    }
}
