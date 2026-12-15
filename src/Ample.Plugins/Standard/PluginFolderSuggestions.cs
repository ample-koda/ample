using System.Text.RegularExpressions;

namespace Ample.Plugins.Standard;

/// <summary>
/// Plugin folders this computer already has, offered as choices (nothing is taken without a tick): the standard folders of CLAP and VST3, the VST2 path of
/// the registry and the plugin paths of Reaper. Only paths are read, and only from places that hold nothing but settings.
/// </summary>
public static partial class PluginFolderSuggestions
{
    private const int MaxIniBytes = 4 * 1024 * 1024;

    [GeneratedRegex(@"^\s*(?<key>(vst|vst3|clap)_?path(64)?)\s*=\s*(?<value>.*?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReaperLine();

    /// <summary>Where a suggested folder comes from, for the list ("CLAP standard folder", "Reaper").</summary>
    /// <param name="Folder">The folder.</param>
    /// <param name="Source">Where it was found.</param>
    public sealed record Suggestion(string Folder, string Source);

    /// <summary>Finds the folders that exist on this computer and are not a link.</summary>
    /// <returns>The folders, each once, with where it comes from.</returns>
    public static IReadOnlyList<Suggestion> Find()
    {
        if (!OperatingSystem.IsWindows()) return [];
        List<Suggestion> all = [];
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
        string commonX86 = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86);
        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Common");
        foreach (string root in new[] { common, commonX86 }.Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            all.Add(new(Path.Combine(root, "CLAP"), "CLAP standard folder"));
            all.Add(new(Path.Combine(root, "VST3"), "VST3 standard folder"));
        }

        all.Add(new(Path.Combine(local, "CLAP"), "CLAP standard folder (this user)"));
        all.Add(new(Path.Combine(local, "VST3"), "VST3 standard folder (this user)"));
        foreach (string folder in Split(Environment.GetEnvironmentVariable("CLAP_PATH"))) all.Add(new(folder, "CLAP_PATH"));
        foreach (string folder in Vst2Registry()) all.Add(new(folder, "VST2 registry path"));
        foreach (string folder in Reaper()) all.Add(new(folder, "Reaper"));
        return Filter(all);
    }

    /// <summary>Keeps the folders that are absolute, exist and are not a link, each once (the first source wins).</summary>
    /// <param name="candidates">The candidates.</param>
    public static IReadOnlyList<Suggestion> Filter(IEnumerable<Suggestion> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        List<Suggestion> kept = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (Suggestion candidate in candidates)
        {
            if (!Usable(candidate.Folder, out string full) || !seen.Add(full)) continue;
            kept.Add(new(full, candidate.Source));
        }

        return kept;
    }

    /// <summary>Reads the plugin paths of the lines of a <c>reaper.ini</c> text.</summary>
    /// <param name="text">The text of the file.</param>
    public static IReadOnlyList<string> ReaperPaths(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> folders = [];
        foreach (string line in text.Split('\n'))
        {
            Match m = ReaperLine().Match(line.TrimEnd('\r'));
            if (m.Success) folders.AddRange(Split(m.Groups["value"].Value));
        }

        return folders;
    }

    private static IEnumerable<string> Split(string? value) =>
        (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => p.Trim('"')).Where(p => p.Length > 0).Take(32);

    private static bool Usable(string folder, out string full)
    {
        full = string.Empty;
        try
        {
            if (!Path.IsPathRooted(folder) || folder.Contains('\0', StringComparison.Ordinal)) return false;
            full = Path.GetFullPath(folder).TrimEnd('\\');
            DirectoryInfo info = new(full);
            return info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Reaper()
    {
        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "REAPER", "reaper.ini");
            if (!File.Exists(file) || new FileInfo(file).Length > MaxIniBytes) return [];
            return ReaperPaths(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static List<string> Vst2Registry()
    {
        if (!OperatingSystem.IsWindows()) return [];
        List<string> folders = [];
        foreach (string key in new[] { @"SOFTWARE\VST", @"SOFTWARE\WOW6432Node\VST" })
        {
            try
            {
                using Microsoft.Win32.RegistryKey? vst = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
                if (vst?.GetValue("VSTPluginsPath") is string path) folders.AddRange(Split(path));
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // a key that cannot be read gives no suggestion
            }
        }

        return folders;
    }
}
