namespace Ample.Core.Abstractions;

/// <summary>
/// The one rule for finding a helper program (ffmpeg) by name: the folders of PATH only, never the working folder. Windows looks in the working folder
/// before PATH when a program is started by a bare name, so a song folder with a planted ffmpeg.exe ran it.
/// </summary>
public static class ProgramSearch
{
    /// <summary>The full path of <paramref name="name"/> in a folder of PATH (with .exe on Windows), or null.</summary>
    /// <param name="name">A bare program name, such as ffmpeg.</param>
    /// <param name="path">The PATH to search, or null for this process's.</param>
    /// <returns>The file, or null.</returns>
    public static string? OnPath(string name, string? path = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.IndexOfAny(['/', '\\', ':']) >= 0 || name.StartsWith('-')) return null;
        string file = OperatingSystem.IsWindows() && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name + ".exe" : name;
        foreach (string folder in (path ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = folder.Trim().Trim('"');
            if (dir.Length == 0 || !Path.IsPathFullyQualified(dir)) continue;   // "." or a relative entry is the working folder again
            string candidate = Path.Combine(dir, file);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    /// <summary>
    /// ffmpeg by the machine's rule: <paramref name="configured"/> (the owner's <c>AMPLE_FFMPEG</c>) when it is the full path of a file that exists,
    /// else ffmpeg in a folder of PATH, else null.
    /// </summary>
    /// <param name="configured">The setting, or null.</param>
    /// <returns>The program, or null when there is none.</returns>
    public static string? Ffmpeg(string? configured) =>
        configured is { Length: > 0 } && Path.IsPathFullyQualified(configured) && File.Exists(configured) ? configured : OnPath("ffmpeg");

    /// <summary>ffmpeg for a program that starts it: <see cref="Ffmpeg(string?)"/> with <c>AMPLE_FFMPEG</c>.</summary>
    /// <returns>The program, or null.</returns>
    public static string? Ffmpeg() => Ffmpeg(Environment.GetEnvironmentVariable("AMPLE_FFMPEG"));
}
