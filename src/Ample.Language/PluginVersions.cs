using System.Globalization;

namespace Ample.Language;

/// <summary>What the <c>version</c> line of a plugin block asks for: one rule for the pick of the plugin and for the take that is kept.</summary>
public static class PluginVersions
{
    /// <summary>Whether a version satisfies what a song asks for: nothing (any), the start of a version (<c>2</c>, <c>2.1</c>) or the least one (<c>&gt;=2.1</c>).</summary>
    /// <param name="version">The version, three numbers.</param>
    /// <param name="requirement">What the song asks for.</param>
    /// <returns>True when it fits.</returns>
    public static bool Satisfies(string version, string? requirement)
    {
        string wanted = (requirement ?? string.Empty).Trim();
        if (wanted.Length == 0) return true;
        bool atLeast = wanted.StartsWith(">=", StringComparison.Ordinal);
        if (atLeast) wanted = wanted[2..].Trim();
        if (Numbers(wanted) is not { Length: > 0 and <= 3 } want || Numbers(version) is not { Length: 3 } have) return false;
        if (!atLeast) return !want.Where((n, i) => have[i] != n).Any();
        for (int i = 0; i < 3; i++)
        {
            int n = i < want.Length ? want[i] : 0;
            if (have[i] != n) return have[i] > n;
        }

        return true;
    }

    /// <summary>Whether a version is one of three numbers.</summary>
    /// <param name="version">The text.</param>
    /// <returns>True when it is.</returns>
    public static bool IsVersion(string version) => Numbers(version) is { Length: 3 };

    private static int[]? Numbers(string text)
    {
        string[] parts = text.Split('.');
        int[] values = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return null;
        }

        return values;
    }
}
