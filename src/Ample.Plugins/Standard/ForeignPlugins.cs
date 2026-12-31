using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ample.Plugins.Standard;

/// <summary>
/// Plugins of other makers (CLAP, legacy 2.x, VST3) found in the scan folders of this machine and hosted by a glue program. The folders are machine
/// settings, never a project; a file is read by the glue only after the header check; a crash or a hang blocks the file by its hash.
/// </summary>
public static partial class ForeignPlugins
{
    private const int ScanSeconds = 20;
    private static readonly Dictionary<string, (long Size, DateTime Time, string Hash)> Hashes = new(StringComparer.OrdinalIgnoreCase);

    private const int MaxScanBytes = 4 * 1024 * 1024;

    /// <summary>Gets the file with the scan folders of this machine (the variable is for tests).</summary>
    public static string FoldersFile => Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS") is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample", "plugin-scan-folders.json");

    /// <summary>Gets the folder with the scan records.</summary>
    public static string CacheFolder => Path.Combine(Path.GetDirectoryName(FoldersFile)!, "plugin-scan");

    /// <summary>
    /// Gets the folder with the glue programs: a folder per bitness (x64, x86). An installed AMPLE has it beside the program and takes no other: the glue runs every plugin,
    /// so its place is not for a variable or a folder of the user to say. Without one there (a build from source) the variable counts, then the data folder.
    /// </summary>
    public static string GlueRoot => Directory.Exists(Path.Combine(AppContext.BaseDirectory, "plugin-glue")) ? Path.Combine(AppContext.BaseDirectory, "plugin-glue")
        : Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE") is { Length: > 0 } custom ? Path.GetFullPath(custom)
        : Path.Combine(Path.GetDirectoryName(FoldersFile)!, "plugin-glue");

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex Dashes();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Numbers();

    /// <summary>The scan folders of this machine.</summary>
    /// <returns>The folders, as written by the person.</returns>
    public static IReadOnlyList<string> Folders()
    {
        try
        {
            if (!File.Exists(FoldersFile) || new FileInfo(FoldersFile).Length > 64 * 1024) return [];
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(FoldersFile));
            return doc.RootElement.TryGetProperty("folders", out JsonElement list)
                ? [.. list.EnumerateArray().Take(64).Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0 && Path.IsPathRooted(x))]
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Says why the folders file cannot be read, or null when it is fine or absent.</summary>
    /// <returns>A short reason, for the person.</returns>
    public static string? FoldersProblem()
    {
        try
        {
            if (!File.Exists(FoldersFile)) return null;
            if (new FileInfo(FoldersFile).Length > 64 * 1024) return "scan-folders.json is bigger than 64 KB";
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(FoldersFile));
            return doc.RootElement.ValueKind == JsonValueKind.Object ? null : "scan-folders.json is not an object";
        }
        catch (JsonException ex)
        {
            return "scan-folders.json is not valid JSON (" + ex.Message.Split('.')[0] + ")";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "scan-folders.json cannot be read (" + ex.Message + ")";
        }
    }

    /// <summary>Gets whether this platform can run plugins of other makers (Windows for now).</summary>
    public static bool PlatformSupported => OperatingSystem.IsWindows();

    /// <summary>
    /// Gets whether plugin support is on for this machine: the platform runs plugins and the switch in the folders file is on
    /// (Settings, Plugins; on by default), or AMPLE_PLUGINS=1.
    /// </summary>
    public static bool MachineEnabled() => PlatformSupported && (Environment.GetEnvironmentVariable("AMPLE_PLUGINS") == "1" || FileEnabled());

    /// <summary>Gets the switch of the folders file: on when the file says nothing (plugin support is on by default).</summary>
    public static bool FileEnabled()
    {
        try
        {
            if (!File.Exists(FoldersFile) || new FileInfo(FoldersFile).Length > 64 * 1024) return true;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(FoldersFile));
            return !doc.RootElement.TryGetProperty("enabled", out JsonElement on) || on.ValueKind != JsonValueKind.False;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Writes the switch of plugin support of this machine; the scan folders stay as they are.</summary>
    /// <param name="on">Whether plugin support is on.</param>
    public static void SetMachineEnabled(bool on) => Write(Folders(), on);

    /// <summary>Writes the scan folders of this machine.</summary>
    /// <param name="folders">The folders.</param>
    /// <exception cref="ArgumentException">One is no whole path: nothing is written, so no folder leaves the list without a word.</exception>
    public static void SetFolders(IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        List<string> all = [.. folders];
        if (all.FirstOrDefault(f => !Path.IsPathRooted(f)) is { } wrong) throw new ArgumentException($"\"{wrong}\" is not a whole folder path. Nothing was saved.");
        Write(all, FileEnabled());
    }

    private static void Write(IEnumerable<string> folders, bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FoldersFile)!);
        Ample.Audio.IO.AtomicFile.ReplaceText(FoldersFile,
            JsonSerializer.Serialize(new { enabled, folders = folders.Where(f => Path.IsPathRooted(f)).Take(64).ToArray() }));
    }

    /// <summary>The plugin files in the scan folders: what a person would call a plugin, by the extension and, for a library, by the exports of its header.</summary>
    /// <param name="folders">The folders.</param>
    /// <returns>The files with the format each one is.</returns>
    public static IReadOnlyList<(string Format, string File, PeFile? Header)> Candidates(IEnumerable<string> folders)
    {
        List<(string, string, PeFile?)> found = [];
        foreach (string folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            EnumerationOptions options = new()
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 4,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            };
            foreach (string file in Directory.EnumerateFiles(folder, "*", options).Take(20000))
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension is not (".clap" or ".vst3" or ".dll")) continue;
                PeFile? header = PeFile.Read(file);
                if (header is null || !header.IsLibrary) continue;
                string? format = extension switch
                {
                    ".clap" when header.Exports.Contains("clap_entry") => "clap",
                    ".vst3" when header.Exports.Contains("GetPluginFactory") => "vst3",
                    ".dll" when header.Exports.Contains("VSTPluginMain") || header.Exports.Contains("main") => "legacy",
                    _ => null,
                };
                if (format is not null) found.Add((format, file, header));
            }
        }

        return found;
    }

    /// <summary>The glue program that can host a file of a bitness, or null when it is not built.</summary>
    /// <param name="bits">32 or 64.</param>
    /// <returns>The path of the program.</returns>
    public static string? GlueFor(int bits)
    {
        string name = OperatingSystem.IsWindows() ? "ample-plugin-glue.exe" : "ample-plugin-glue";
        string path = Path.Combine(GlueRoot, bits == 32 ? "x86" : "x64", name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Says that the program that hosts plugins of a bitness is missing, and how to get it.</summary>
    /// <param name="bits">32 or 64.</param>
    /// <returns>The sentence.</returns>
    internal static string NoGlue(int bits) =>
        $"the program that hosts {bits}-bit plugins is missing. Install AMPLE again, or run tools/build-plugin-glue.ps1 when you build it yourself.";

    /// <summary>All foreign plugins that can be used from the scan records (scanning files that have no record yet), and why others cannot.</summary>
    /// <param name="scan">Whether a file with no record may be scanned now (it can take seconds: never on a thread that draws).</param>
    /// <returns>The plugins and the problems.</returns>
    public static (IReadOnlyList<InstalledPlugin> Plugins, IReadOnlyList<string> Problems) Discover(bool scan = false) =>
        PluginIds.With(CacheFolder, names => Discover(scan, names));

    private static (IReadOnlyList<InstalledPlugin> Plugins, IReadOnlyList<string> Problems) Discover(bool scan, PluginIds names)
    {
        List<InstalledPlugin> plugins = [];
        List<string> problems = [];
        HashSet<string> seen = [];
        foreach ((string format, string file, PeFile? header) in Candidates(Folders()))
        {
            int bits = header?.Bits ?? 0;
            string? glue = GlueFor(bits);
            if (glue is null)
            {
                problems.Add($"{file}: {NoGlue(bits)}");
                continue;
            }

            try
            {
                string hash = HashFile(file);
                bool approved = PluginApprovals.Current.Allows(format, hash);   // a scan loads the file: only after the person approved this hash
                (string? json, string? why) = Record(glue, file, hash, scan && approved, approved, old: false);
                if (json is null) problems.Add($"{file}: {why}");
                // a VST3 plugin is known twice: right, and as the old host has it, for the songs that were made with that (Vst3Host)
                List<InstalledPlugin> before = [];
                if (format == "vst3")
                {
                    (string? oldJson, string? oldWhy) = Record(glue, file, hash, scan && approved, approved, old: true);
                    if (oldJson is not null) before = ReadRecord(oldJson, format, file, hash, bits, glue, old: true, names);
                    else if (json is not null) problems.Add($"{file} (for songs of ample 3 and older): {oldWhy}");
                }

                List<InstalledPlugin> found = json is null
                    ? before
                    : [.. ReadRecord(json, format, file, hash, bits, glue, old: false, names)
                        .Select(p => p with { Old = before.FirstOrDefault(o => o.Foreign!.Index == p.Foreign!.Index && o.Foreign.UniqueId == p.Foreign.UniqueId) })];
                foreach (InstalledPlugin made in found)
                {
                    // the same file in two folders is one plugin; another file of it (another version) is one more to pick from
                    string uidKey = made.Foreign!.Format + ":" + made.Foreign.UniqueId;
                    if (!seen.Add(uidKey + ":" + hash)) continue;
                    string id = names.IdOf(uidKey, made.Id);
                    if (id != made.Id) problems.Add($"{file}: another plugin has the name {made.Id} too; this one is {id}.");
                    plugins.Add(made with { Id = id, Old = made.Old is { } old ? old with { Id = id } : null });
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException
                or InvalidOperationException or FormatException or System.ComponentModel.Win32Exception)
            {
                // Win32Exception: the glue is there and is no program that starts; the other plugins stay in the list
                problems.Add(file + ": " + ex.Message);
            }
        }

        return (plugins, problems);
    }

    /// <summary>The plugin files of the scan folders that were not approved (as they are now): nothing of them was loaded.</summary>
    /// <returns>The format, the file, its hash and its bits.</returns>
    public static IReadOnlyList<(string Format, string File, string Hash, int Bits)> Pending()
    {
        List<(string, string, string, int)> waiting = [];
        foreach ((string format, string file, PeFile? header) in Candidates(Folders()))
        {
            try
            {
                string hash = HashFile(file);
                if (!PluginApprovals.Current.Allows(format, hash)) waiting.Add((format, file, hash, header?.Bits ?? 0));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a file that cannot be read cannot be approved either
            }
        }

        return waiting;
    }

    /// <summary>
    /// The SHA-256 of a file as hex, for the lists: a file whose size and time did not change is not read again. Whoever is about to run the file asks
    /// <see cref="Hold"/>, as both can be the same while the bytes are not.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <returns>The hash.</returns>
    public static string HashFile(string file)
    {
        FileInfo info = new(file);
        lock (Hashes)
        {
            if (Hashes.TryGetValue(file, out (long Size, DateTime Time, string Hash) known) && known.Size == info.Length && known.Time == info.LastWriteTimeUtc) return known.Hash;
        }

        using FileStream stream = File.OpenRead(file);
        string hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        lock (Hashes) Hashes[file] = (info.Length, info.LastWriteTimeUtc, hash);
        return hash;
    }

    /// <summary>Forgets the remembered hashes, as <see cref="StandardPlugins.ForgetHashes"/>.</summary>
    internal static void ForgetHashes()
    {
        lock (Hashes) Hashes.Clear();
    }

    /// <summary>
    /// Reads a file that is about to run and keeps it open. On Windows nobody can write, replace or delete it until the handle is closed: what runs is what was read.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <returns>The open file, for the caller to close once the code is loaded, and the SHA-256 of its bytes as hex.</returns>
    internal static (FileStream Held, string Hash) Hold(string file)
    {
        FileInfo info = new(file);
        FileStream held = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            string hash = Convert.ToHexStringLower(SHA256.HashData(held));
            lock (Hashes) Hashes[file] = (info.Length, info.LastWriteTimeUtc, hash);   // the lists see the new file too
            return (held, hash);
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    /// <summary>The slug of a name: lower case, letters and digits, dashes between.</summary>
    /// <param name="text">The name.</param>
    /// <returns>The slug (may be empty).</returns>
    public static string Slug(string text) => Dashes().Replace(text.ToLowerInvariant(), "-").Trim('-');

    /// <summary>A version text as major.minor.patch.</summary>
    /// <param name="text">What the plugin says.</param>
    /// <returns>Three numbers.</returns>
    public static string Normalise(string text)
    {
        int[] n = [.. Numbers().Matches(text).Take(3).Select(m => int.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? Math.Min(v, 999999) : 999999)];
        return string.Join('.', Enumerable.Range(0, 3).Select(i => i < n.Length ? n[i] : 0));
    }

    // the record of a file from the cache, or a scan by the glue (a file that crashed or hung is blocked by its hash)
    private static (string? Json, string? Why) Record(string glue, string file, string hash, bool scan, bool approved, bool old)
    {
        // a VST3 file has two records: the one of the old host has the name it had up to 0.3.1, so a scan made then is still the reading of the older songs
        string made = !old && file.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase) ? hash + ".2" : hash;
        string record = Path.Combine(CacheFolder, made + ".json"), blocked = Path.Combine(CacheFolder, made + ".blocked");
        if (File.Exists(blocked))
        {
            return (null, "blocked: an earlier scan of this file crashed or did not finish. Delete " + made[..12] + made[hash.Length..]
                + ".blocked in the scan folder to try again.");
        }

        if (File.Exists(record))
        {
            string kept = File.ReadAllText(record);
            if (IsList(kept)) return (kept, null);
            File.Delete(record);   // up to 0.3.2 the text that a plugin prints came before the list (Dexed, OB-Xf): it is scanned again
        }

        if (!approved) return (null, "waiting for approval.");
        if (!scan) return (null, "not scanned yet.");
        (FileStream held, string now) = Hold(file);   // a scan loads the file: only the bytes that were approved
        using FileStream open = held;
        if (now != hash) return (null, "waiting for approval.");
        Directory.CreateDirectory(CacheFolder);
        ProcessStartInfo info = new(glue) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("--scan");
        info.ArgumentList.Add(file);
        if (old) info.ArgumentList.Add(Ample.Language.Vst3Host.Legacy);
        info.Environment.Clear();
        foreach (string keep in new[] { "SystemRoot", "SystemDrive", "TEMP", "TMP", "PATH", "DOTNET_ROOT", "DOTNET_ROOT(x86)", "ProgramFiles", "ProgramFiles(x86)", "ProgramData" })
        {
            if (Environment.GetEnvironmentVariable(keep) is { } value) info.Environment[keep] = value;
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("The glue did not start.");
        process.ErrorDataReceived += (_, _) => { };
        Task<string> output = Task.Run(() => ReadLimited(process.StandardOutput));
        Task<string> errors = Task.Run(() => process.StandardError.ReadToEnd());
        if (!process.WaitForExit(ScanSeconds * 1000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // it ended by itself
            }

            File.WriteAllText(blocked, "timeout");
            return (null, $"the scan did not finish in {ScanSeconds} s; the file is blocked.");
        }

        string text = output.Result;
        if (process.ExitCode != 0 || text.Length == 0)
        {
            File.WriteAllText(blocked, "exit " + process.ExitCode.ToString(CultureInfo.InvariantCulture));
            return (null, "the scan failed: " + new string([.. errors.Result.Take(200).Select(c => char.IsControl(c) ? ' ' : c)]).Trim());
        }

        if (!IsList(text)) return (null, "the scan gave no list of plugins.");
        File.WriteAllText(record, text);
        return (text, null);
    }

    private static bool IsList(string text)
    {
        try
        {
            using JsonDocument read = JsonDocument.Parse(text);
            return read.RootElement.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string ReadLimited(StreamReader reader)
    {
        char[] buffer = new char[MaxScanBytes + 1];
        int read = reader.ReadBlock(buffer, 0, buffer.Length);
        return read > MaxScanBytes ? string.Empty : new string(buffer, 0, read).Trim();
    }

    private static List<InstalledPlugin> ReadRecord(string json, string format, string file, string hash, int bits, string glue, bool old, PluginIds names)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return [.. doc.RootElement.EnumerateArray().Take(64).Select(one => ToPlugin(one, format, file, hash, bits, glue, old, names))];
    }

    private static InstalledPlugin ToPlugin(JsonElement one, string format, string file, string hash, int bits, string glue, bool old, PluginIds kept)
    {
        string Text(string name) => one.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : string.Empty;
        bool Flag(string name) => one.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.True;
        string name = Text("name"), vendor = Text("vendor"), uid = Text("uid");
        int index = one.TryGetProperty("index", out JsonElement ix) && ix.TryGetInt32(out int i) ? i : 0;
        string id = string.Join('.', new[] { format, Slug(vendor), Slug(name) }.Where(x => x.Length > 0));
        if (!StandardPlugins.IsId(id)) id = format + "." + ShortHash(uid + name);
        string version = format == "legacy" && int.TryParse(Text("version"), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? $"{v}.0.0" : Normalise(Text("version"));
        List<string> warnings = [];
        List<PluginParam> parameters = [];
        if (one.TryGetProperty("params", out JsonElement list))
        {
            int total = list.GetArrayLength();
            if (total > StandardPlugins.MaxParams) throw new InvalidDataException($"It has {total} parameters; the most that is accepted is {StandardPlugins.MaxParams}.");
            IReadOnlyList<string> ids = kept.ParamsOf(
                format + ":" + uid + (old ? ":old" : string.Empty),
                [.. list.EnumerateArray().Select(p => (p.GetProperty("key").GetString() ?? string.Empty, ParamName(p.GetProperty("name").GetString() ?? string.Empty)))]);
            int at = 0;
            foreach (JsonElement p in list.EnumerateArray())
            {
                string title = p.GetProperty("name").GetString() ?? string.Empty, unique = ids[at++];
                double min = p.GetProperty("min").GetDouble(), max = p.GetProperty("max").GetDouble();
                int steps = p.TryGetProperty("steps", out JsonElement st) && st.TryGetInt32(out int s) ? s : 0;
                string control = steps == 1 ? "toggle" : steps > 1 ? "choice" : "knob";
                parameters.Add(new PluginParam(unique, title.Length > 0 ? title : unique, min, max, Math.Clamp(p.GetProperty("default").GetDouble(), min, max))
                {
                    Key = p.GetProperty("key").GetString() ?? string.Empty,
                    Control = control == "choice" ? "slider" : control,
                    Group = p.TryGetProperty("module", out JsonElement mod) ? mod.GetString() ?? string.Empty : string.Empty,
                    Step = steps > 1 && max > min ? (max - min) / steps : null,
                    Advanced = !(p.TryGetProperty("automatable", out JsonElement auto) && auto.ValueKind == JsonValueKind.True),
                });
            }
        }

        Dictionary<string, IReadOnlyDictionary<string, double>> presets = new(StringComparer.OrdinalIgnoreCase);
        if (one.TryGetProperty("presets", out JsonElement programs) && programs.GetArrayLength() > 0)
        {
            // a legacy plugin's programs: one hidden choice parameter, and each preset sets it
            string[] names = [.. programs.EnumerateArray().Take(StandardPlugins.MaxParams).Select(x => x.GetString() ?? string.Empty)];
            parameters.Add(new PluginParam("program", "Program", 0, Math.Max(0, names.Length - 1), 0, names) { Key = "#program", Control = "choice", Advanced = true });
            for (int k = 0; k < names.Length; k++)
            {
                string label = names[k].Length > 0 ? names[k] : "Program " + (k + 1);
                presets.TryAdd(label, new Dictionary<string, double> { ["program"] = k });
            }

            if (programs.GetArrayLength() > StandardPlugins.MaxParams) warnings.Add($"It has {programs.GetArrayLength()} programs; the first {StandardPlugins.MaxParams} are used.");
        }

        List<string> buses = one.TryGetProperty("buses", out JsonElement b)
            ? [.. b.EnumerateArray().Take(64).Select(x => (x.GetProperty("direction").GetString() ?? "out") + ":" + (x.GetProperty("name").GetString() ?? string.Empty))]
            : [];
        string kind = Text("kind") == "effect" ? "effect" : "instrument";
        return new InstalledPlugin(id, name.Length > 0 ? name : Path.GetFileNameWithoutExtension(file), version, string.Empty, Path.GetDirectoryName(glue)!, glue, parameters, presets, null)
        {
            Arguments = old
                ? ["--run", format, file, index.ToString(CultureInfo.InvariantCulture), Ample.Language.Vst3Host.Legacy]
                : ["--run", format, file, index.ToString(CultureInfo.InvariantCulture)],
            OldHost = old,
            Kind = kind,
            Warnings = warnings,
            Pages = PluginLayouts.User(id, parameters),
            Foreign = new ForeignPlugin(format, file, hash, index, uid, Text("version"), vendor, bits, Flag("window"), Flag("state"), buses),
        };
    }

    // the name of a parameter in a song, before two with one title get a number
    private static string ParamName(string title)
    {
        string slug = Slug(title);
        if (slug.Length == 0 || !char.IsAsciiLetter(slug[0])) slug = "p-" + slug;
        return slug.Length > 56 ? slug[..56] : slug;
    }

    private static string ShortHash(string text) => System.Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
}
