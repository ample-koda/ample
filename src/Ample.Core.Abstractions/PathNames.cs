namespace Ample.Core.Abstractions;

/// <summary>
/// The one rule for comparing file paths as the file system does: without case on Windows, with case elsewhere. Every dictionary, set or comparison
/// of full paths uses it, so two places cannot disagree on whether two paths name the same file.
/// </summary>
public static class PathNames
{
    /// <summary>Gets the comparer for full paths (keys of dictionaries and sets).</summary>
    public static StringComparer Comparer { get; } = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Gets the comparison for full paths (<see cref="string.Equals(string, string, StringComparison)"/>, <see cref="string.StartsWith(string, StringComparison)"/>).</summary>
    public static StringComparison Comparison { get; } = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
