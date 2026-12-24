namespace Ample.Audio.IO;

/// <summary>The folders of the operating system and the roots of drives: AMPLE never writes there, whoever names them (one rule for every caller).</summary>
public static class SystemFolders
{
    /// <summary>Why a full path is no folder to write in, or null when it is one.</summary>
    /// <param name="full">The full path.</param>
    /// <returns>The end of a sentence ("is in a system folder of the operating system"), or null.</returns>
    public static string? Refusal(string full)
    {
        ArgumentNullException.ThrowIfNull(full);
        if (IsDevice(full)) return "is written as a device path: write it as a drive (C:\\folder) or a share (\\\\server\\share)";
        string root = Path.GetPathRoot(full) ?? string.Empty;
        char[] separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
        if (string.Equals(full.TrimEnd(separators), root.TrimEnd(separators), StringComparison.OrdinalIgnoreCase))
        {
            return "is the root of a drive: choose a folder";
        }

        return All().Any(system => ProjectPath.IsInside(system, full)) ? "is in a system folder of the operating system" : null;
    }

    /// <summary>
    /// Whether a path is a device spelling of Windows (<c>\\?\</c>, <c>\\.\</c>, <c>\??\</c>, with either slash). It can mean a share or a system folder
    /// while it does not look like one, so no rule that reads the text of a path holds for it. Looks at the text only, on every system.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True for a device spelling.</returns>
    public static bool IsDevice(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Length > 3 && Slash(path[0]) && Slash(path[3])
            && ((Slash(path[1]) && path[2] is '?' or '.') || (path[1] == '?' && path[2] == '?'));

        static bool Slash(char c) => c is '\\' or '/';
    }

    private static IEnumerable<string> All()
    {
        if (!OperatingSystem.IsWindows())
        {
            return ["/etc", "/usr", "/bin", "/sbin", "/lib", "/lib64", "/boot", "/proc", "/sys", "/dev"];
        }

        Environment.SpecialFolder[] folders =
        [
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.System,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
        ];
        return folders.Select(Environment.GetFolderPath).Where(path => path.Length > 0).Select(Path.GetFullPath);
    }
}
