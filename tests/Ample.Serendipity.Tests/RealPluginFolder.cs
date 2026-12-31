using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The plugin files of a test folder, beside what the scan loaded: a scan leaves out a file that is no library without a word.</summary>
internal static class RealPluginFolder
{
    /// <summary>Names the plugins that are there, or have to be there, and were not loaded.</summary>
    /// <param name="folder">The folder with the plugins.</param>
    /// <param name="required">The names of the plugins that have to be there.</param>
    /// <param name="loaded">The files of the plugins that were loaded.</param>
    /// <returns>The names; empty when all were loaded.</returns>
    public static string[] NotLoaded(string folder, IReadOnlyList<string> required, IReadOnlyList<string> loaded)
    {
        string[][] parts = [.. loaded.Select(f => Path.GetRelativePath(folder, f).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))];
        IEnumerable<string> there = Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Where(f => IsPlugin(f) && !Path.GetRelativePath(folder, f).Split(Path.DirectorySeparatorChar)[..^1].Any(IsPlugin))
            .Select(f => Path.GetFileName(f));
        return [.. there.Concat(required).Distinct(StringComparer.OrdinalIgnoreCase).Where(name => !parts.Any(p => p.Contains(name, StringComparer.OrdinalIgnoreCase)))];
    }

    // a library beside a plugin has the same ending as an old plugin, so of those only a required one is asked for
    private static bool IsPlugin(string name) => Path.GetExtension(name).ToUpperInvariant() is ".CLAP" or ".VST3";
}
