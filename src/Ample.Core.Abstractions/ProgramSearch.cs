namespace Ample.Core.Abstractions;

/// <summary>
/// The one rule for finding a helper program (ffmpeg, node, python) by name: the folders of PATH only, never the working folder. .NET and Windows look in the
/// working folder before PATH when a program is started by a bare name, so a song folder with a planted ffmpeg.exe or node ran it (security findings 134 and 157).
/// Every start of a program that is not a full path goes through <see cref="Full"/>, a program of Windows itself through <see cref="OfWindows"/>.
/// </summary>
public static class ProgramSearch
{
    private static readonly string[] Endings = [".exe", ".cmd", ".bat"];

    /// <summary>
    /// The full path to start for a program that is named by the machine (a setting, a constant, an installed plugin): a full path of a file as it is, a bare name
    /// from a folder of PATH. A relative path is refused, since it would start in the working folder.
    /// </summary>
    /// <param name="program">A full path or a bare name.</param>
    /// <param name="path">The PATH to search, or null for this process's.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">There is none: the same exception as a start of a program that does not exist, so callers say "not installed".</exception>
    public static string Full(string program, string? path = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        string? found = Path.IsPathFullyQualified(program) ? (File.Exists(program) ? program : null) : OnPath(program, path);
        return found ?? throw new System.ComponentModel.Win32Exception(2, $"The program '{program}' was not found in a folder of PATH.");
    }

    /// <summary>A program of Windows itself (cmd.exe, msiexec.exe): from the system folder, never by name.</summary>
    /// <param name="file">The file name with its ending.</param>
    /// <returns>The full path.</returns>
    public static string OfWindows(string file) => Path.Combine(Environment.SystemDirectory, file);

    /// <summary>The full path of <paramref name="name"/> in a folder of PATH (with .exe on Windows), or null.</summary>
    /// <param name="name">A bare program name, such as ffmpeg.</param>
    /// <param name="path">The PATH to search, or null for this process's.</param>
    /// <returns>The file, or null.</returns>
    public static string? OnPath(string name, string? path = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.IndexOfAny(['/', '\\', ':']) >= 0 || name.StartsWith('-')) return null;
        string file = OperatingSystem.IsWindows() && !Endings.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) ? name + ".exe" : name;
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
