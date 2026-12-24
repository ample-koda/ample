namespace Ample.Audio.Tracker;

/// <summary>The paths of a tracker: always with <c>/</c>, relative to the project. The twin is <c>web/lib/tracker-host/paths.mjs</c>.</summary>
public static class TrackerPaths
{
    /// <summary>The folder of a file; empty for the project itself.</summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The folder, without a <c>/</c> at its end.</returns>
    public static string Folder(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string slashed = path.Replace('\\', '/');
        int slash = slashed.LastIndexOf('/');
        return slash < 0 ? string.Empty : slashed[..slash];
    }

    /// <summary>A path below a folder, with <c>.</c> and <c>..</c> worked out; null when it would leave the project.</summary>
    /// <param name="folder">The folder in the project; empty for the project itself.</param>
    /// <param name="path">The path as a text writes it.</param>
    /// <returns>The path in the project, or null.</returns>
    public static string? Beside(string folder, string path)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(path);
        string slashed = path.Replace('\\', '/');
        if (slashed.StartsWith('/') || slashed.Contains(':', StringComparison.Ordinal)) return null;
        List<string> parts = [];
        foreach (string part in (folder.Replace('\\', '/') + "/" + slashed).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part != "..") parts.Add(part);
            else if (parts.Count == 0) return null;
            else parts.RemoveAt(parts.Count - 1);
        }

        return parts.Count == 0 ? null : string.Join('/', parts);
    }

    /// <summary>The folder with the outside samples of a module when the block names none: the name of the file with <c>-samples</c> behind it.</summary>
    /// <param name="file">The path of the module, or the name of the block for a text in the song.</param>
    /// <returns>The folder.</returns>
    public static string SamplesOf(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string slashed = file.Replace('\\', '/');
        int dot = slashed.LastIndexOf('.');
        return (dot > slashed.LastIndexOf('/') ? slashed[..dot] : slashed) + "-samples";
    }
}
