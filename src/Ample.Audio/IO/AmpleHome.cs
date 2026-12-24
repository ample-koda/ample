using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ample.Audio.IO;

/// <summary>Per-user AMPLE folders, settings and ordered installed-pack lookup.</summary>
public static class AmpleHome
{
    private const int SettingsTries = 40;
    private static readonly Lock SettingsGate = new();

    internal static readonly JsonSerializerOptions SettingsOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <summary>Gets the user-level AMPLE folder.</summary>
    public static string DefaultPath() => Environment.GetEnvironmentVariable("AMPLE_HOME") is { Length: > 0 } value ? Path.GetFullPath(value) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample");

    /// <summary>
    /// Gets the machine-wide pack folder that a system install (the apt package or the system install script) fills: read-only for users,
    /// searched after the person's own folder, so a person can always override it. <c>/usr/share/ample/packs</c> on Linux and <c>%ProgramData%AMPLEpacks</c> on Windows.
    /// </summary>
    public static string SystemPackFolder() => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AMPLE", "packs")
        : "/usr/share/ample/packs";

    /// <summary>Gets the settings file inside a user-level AMPLE folder.</summary>
    public static string SettingsPath(string home) => Path.Combine(Path.GetFullPath(home), "settings.json");

    /// <summary>Reads the user settings, treating a missing settings file as empty settings.</summary>
    public static AmpleSettings ReadSettings(string home)
    {
        string file = SettingsPath(home);
        return !File.Exists(file) ? new AmpleSettings() : JsonSerializer.Deserialize<AmpleSettings>(File.ReadAllText(file), SettingsOptions) ?? new AmpleSettings();
    }

    /// <summary>Writes the user settings atomically.</summary>
    public static void WriteSettings(string home, AmpleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ChangeSettingsFile(home, _ => JsonSerializer.Serialize(settings, SettingsOptions));
    }

    /// <summary>Reads the user settings, changes them and writes them, so a change made elsewhere at the same moment is not lost.</summary>
    /// <param name="home">The user-level AMPLE folder.</param>
    /// <param name="change">Gives the new settings from the ones in the file.</param>
    public static void UpdateSettings(string home, Func<AmpleSettings, AmpleSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        ChangeSettingsFile(home, _ => JsonSerializer.Serialize(change(ReadSettings(home)), SettingsOptions));
    }

    /// <summary>
    /// Changes <c>settings.json</c>: one change at a time, also between the Studio, the server and the command line (a lock file next to it), and through a new file
    /// that takes its place, so nobody reads half a file.
    /// </summary>
    /// <param name="home">The user-level AMPLE folder.</param>
    /// <param name="change">Gives the new text from the text now (null when there is no file).</param>
    internal static void ChangeSettingsFile(string home, Func<string?, string> change)
    {
        string file = SettingsPath(home);
        Directory.CreateDirectory(home);
        lock (SettingsGate)
        {
            using FileStream held = Patiently(() => new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            string next = change(File.Exists(file) ? Patiently(() => File.ReadAllText(file)) : null);
            Patiently(() => { AtomicFile.ReplaceText(file, next + "\n"); return true; });
        }
    }

    // another AMPLE, a reader or a virus scanner holds the file for a moment: tried again for two seconds
    private static T Patiently<T>(Func<T> work)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return work();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < SettingsTries)
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>Lists pack folders in the documented lookup order, without duplicate paths.</summary>
    public static IReadOnlyList<string> PackFolders(string home, string? ampleRoot, string? projectRoot)
    {
        List<string> folders = [];
        if (!string.IsNullOrEmpty(projectRoot) && BuildPacks.TryGetValue(BuildKey(projectRoot), out string[]? extra)) foreach (string path in extra) Add(folders, path);
        foreach (string path in SplitEnvironmentFolders(Environment.GetEnvironmentVariable("AMPLE_PACKS"))) Add(folders, path);
        AmpleSettings settings = ReadSettings(home);
        if (!string.IsNullOrWhiteSpace(settings.PacksFolder)) Add(folders, settings.PacksFolder);
        Add(folders, Path.Combine(home, "audio-packs"));
        Add(folders, SystemPackFolder());
        if (!string.IsNullOrWhiteSpace(ampleRoot)) Add(folders, Path.Combine(ampleRoot, "audio-packs"));
        Add(folders, Path.Combine(AppContext.BaseDirectory, "audio-packs"));   // next to the program only; a folder above it is never searched
        if (!string.IsNullOrEmpty(projectRoot)) Add(folders, Path.Combine(projectRoot, "audio-packs"));   // the project folder itself; a folder above it is never searched
        return folders;
    }

    /// <summary>Finds a relative file in the configured pack folders and returns every location that was searched.</summary>
    public static PackLookup LookupPackFile(string home, string? ampleRoot, string projectRoot, string relativePath)
    {
        if (Path.IsPathRooted(relativePath) || relativePath.Split('/', '\\').Any(part => part == "..")) throw new ArgumentException("The pack path must be relative.", nameof(relativePath));
        IReadOnlyList<string> folders = PackFolders(home, ampleRoot, projectRoot);
        IReadOnlyList<string> searched = [.. folders.Select(folder => Path.Combine(folder, relativePath.Replace('/', Path.DirectorySeparatorChar)))];
        string? foundFile = searched.FirstOrDefault(File.Exists);
        NotePackUse(projectRoot, foundFile);
        return new PackLookup(foundFile, searched);
    }

    private static string[] SplitEnvironmentFolders(string? value) => string.IsNullOrWhiteSpace(value) ? [] : value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> BuildPacks =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static string BuildKey(string root) => Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>Gives one build folder extra pack folders (the CLI's <c>--packs</c>): searched before every other folder, only for that build, never written.</summary>
    public static void RegisterBuildPacks(string buildRoot, IReadOnlyList<string> folders) => BuildPacks[BuildKey(buildRoot)] = [.. folders];

    /// <summary>Forgets the extra pack folders and what was read from them for a build folder.</summary>
    public static void UnregisterBuildPacks(string buildRoot)
    {
        BuildPacks.TryRemove(BuildKey(buildRoot), out _);
        PackUses.TryRemove(BuildKey(buildRoot), out _);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Collections.Concurrent.ConcurrentDictionary<string, string>> PackUses =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>
    /// Notes that a build read a file or a folder from one of its <c>--packs</c> folders: its size and time (every file of a folder) and the names beside it are kept the first time,
    /// to be compared after the build (<see cref="PackChange"/>). Anything outside the build's own pack folders is ignored.
    /// </summary>
    /// <param name="buildRoot">The build folder.</param>
    /// <param name="path">The file or folder that was found, or null.</param>
    public static void NotePackUse(string buildRoot, string? path)
    {
        if (path is null || buildRoot.Length == 0 || !BuildPacks.TryGetValue(BuildKey(buildRoot), out string[]? extra)) return;
        string full = Path.GetFullPath(path);
        // security-ok: only decides whether a path the build already found lies in one of its own pack folders (bookkeeping, nothing is opened here)
        if (!extra.Any(e => full.StartsWith(Path.GetFullPath(e) + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))) return;
        System.Collections.Concurrent.ConcurrentDictionary<string, string> uses = PackUses.GetOrAdd(BuildKey(buildRoot), _ => new(StringComparer.Ordinal));
        uses.TryAdd(full, PackSnapshot(full));
    }

    private static string PackSnapshot(string path)
    {
        IEnumerable<string> files = Directory.Exists(path) ? LinkWalk.Files(path) : [path];
        string[] lines = [.. files.Select(f => { FileInfo i = new(f); return $"{f}|{(i.Exists ? i.Length : -1)}|{(i.Exists ? i.LastWriteTimeUtc.Ticks : 0)}"; }).Order(StringComparer.Ordinal)];
        string? parent = Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string[] beside = parent is not null && Directory.Exists(parent) ? [.. Directory.EnumerateFileSystemEntries(parent).Order(StringComparer.Ordinal)] : [];
        return string.Join('|', lines) + "||" + string.Join('|', beside);
    }

    /// <summary>The first thing a build changed in what it read from its <c>--packs</c> folders (a changed file, or a file created or removed beside it), or null.</summary>
    /// <param name="buildRoot">The build folder.</param>
    public static string? PackChange(string buildRoot)
    {
        if (!PackUses.TryGetValue(BuildKey(buildRoot), out System.Collections.Concurrent.ConcurrentDictionary<string, string>? uses)) return null;
        foreach (KeyValuePair<string, string> use in uses)
        {
            if (PackSnapshot(use.Key) != use.Value) return use.Key;
        }

        return null;
    }

    private static void Add(List<string> folders, string path)
    {
        string full = Path.GetFullPath(path);
        if (!folders.Contains(full, StringComparer.OrdinalIgnoreCase)) folders.Add(full);
    }
}

/// <summary>The user-editable AMPLE settings. The defaults and choices per project in the same file are read by <see cref="SystemUserSettings"/>.</summary>
public sealed record AmpleSettings
{
    /// <summary>Gets everything else in the file, written back as it was.</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Others { get; init; }

    /// <summary>Optional folder containing installed packs.</summary>
    public string? PacksFolder { get; init; }

    /// <summary>ACE-Step server settings.</summary>
    public AceSettings? Ace { get; init; }
}

/// <summary>The paths and port used by the local ACE-Step server helper.</summary>
public sealed record AceSettings
{
    /// <summary>Path to ace-server.exe.</summary>
    public string? Exe { get; init; }

    /// <summary>Folder containing ACE-Step models.</summary>
    public string? Models { get; init; }

    /// <summary>Local ACE-Step server port.</summary>
    public int? Port { get; init; }
}

/// <summary>The result of searching installed pack folders.</summary>
public sealed record PackLookup(string? Path, IReadOnlyList<string> Searched);
