using Ample.Core.Abstractions;
using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>The rules for the names of branches and tags.</summary>
public static class HistoryNames
{
    /// <summary>Says what is wrong with a name the person typed, or null when it can be used.</summary>
    /// <param name="name">The name.</param>
    /// <param name="what">"branch" or "tag".</param>
    /// <param name="taken">The names that exist already (a dropped branch keeps its name).</param>
    /// <returns>The reason, or null.</returns>
    public static string? Problem(string? name, string what, IEnumerable<string> taken)
    {
        string wanted = (name ?? string.Empty).Trim();
        if (wanted.Length == 0) return $"Give the {what} a name.";
        if (wanted.Any(char.IsControl)) return "A name is one line of text.";
        return taken.Contains(wanted, StringComparer.Ordinal) ? $"There is already a {what} called {wanted}." : null;
    }

    /// <summary>Gets the name without the spaces around it, or refuses an empty one.</summary>
    /// <param name="name">The name.</param>
    /// <param name="what">"branch" or "tag".</param>
    /// <returns>The name.</returns>
    public static string Need(string? name, string what) =>
        Problem(name, what, []) is { } problem ? throw new AmpleException("AMP5243", problem) : name!.Trim();

    /// <summary>The name the fork dialog starts with, as in the web ("garage-3"), and never one that exists.</summary>
    /// <param name="lines">The branches.</param>
    /// <returns>The name.</returns>
    public static string NextBranch(IReadOnlyList<LineInfo> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int number = lines.Count + 1;
        while (lines.Any(l => l.Name == "garage-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture))) number++;
        return "garage-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>What the person must fill in before a dangerous act can run.</summary>
public static class DangerAnswer
{
    /// <summary>Says what is still missing, or null when the act may run.</summary>
    /// <param name="acceptance">The text that accepts the act.</param>
    /// <param name="typed">What the person typed.</param>
    /// <param name="reason">The reason.</param>
    /// <returns>What is missing, or null.</returns>
    public static string? Problem(string acceptance, string? typed, string? reason)
    {
        if (!string.Equals(typed, acceptance, StringComparison.Ordinal)) return $"Type exactly: {acceptance}";
        return string.IsNullOrWhiteSpace(reason) ? "Give a reason: it is kept in AMPLE Redux." : null;
    }
}
