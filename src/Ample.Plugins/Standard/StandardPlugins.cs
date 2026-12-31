using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Standard;

/// <summary>One parameter of a plugin.</summary>
public sealed record PluginParam(string Id, string Name, double Min, double Max, double Default, IReadOnlyList<string>? Labels = null)
{
    /// <summary>Gets how it is shown: knob, fader, toggle, rotary or wave, or the old names slider and choice (empty: the host decides).</summary>
    public string Control { get; init; } = string.Empty;

    /// <summary>Gets the look the plugin suggests: standard or alt (empty: the host decides).</summary>
    public string Style { get; init; } = string.Empty;

    /// <summary>Gets the group it belongs to.</summary>
    public string Group { get; init; } = string.Empty;

    /// <summary>Gets whether it is only shown in the plugin's own editor.</summary>
    public bool Advanced { get; init; }

    /// <summary>Gets its unit.</summary>
    public string? Unit { get; init; }

    /// <summary>Gets its step.</summary>
    public double? Step { get; init; }

    /// <summary>Gets what it does.</summary>
    public string? Doc { get; init; }

    /// <summary>Gets the key the plugin itself knows it by (its format's own id); empty means the id.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Gets the key to send on the wire.</summary>
    public string WireKey => Key.Length > 0 ? Key : Id;

    /// <summary>The parameter as the language sees it.</summary>
    public Ample.Language.PluginSchemaParam ToSchema() =>
        new(Id, Name, Min, Max, Default, Step, Labels, Unit, Doc) { Toggle = Control == "toggle" };
    /// <summary>The value a name or a number stands for, within the range; false when it is neither.</summary>
    /// <param name="text">What was written.</param>
    /// <param name="value">The value.</param>
    /// <returns>True when it was understood.</returns>
    public bool TryRead(string text, out double value)
    {
        bool read = Ample.Language.PluginSchema.TryRead(ToSchema(), text, out value);
        value = read ? Math.Clamp(value, Min, Max) : 0;
        return read;
    }
}

/// <summary>An installed plugin that passed the checks.</summary>
public sealed record InstalledPlugin(
    string Id, string Name, string Version, string Licence, string Folder, string Program, IReadOnlyList<PluginParam> Params,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Presets, string? AvatarPath)
{
    /// <summary>Gets whether it is an instrument the engine renders itself (no folder, no program), described like a plugin for the Studio.</summary>
    public bool BuiltIn { get; init; }

    /// <summary>The line of a block a parameter is written on: its id for a built-in instrument, else <see cref="Ample.Language.PluginSchema.LineOf"/>.</summary>
    /// <param name="id">The parameter.</param>
    /// <returns>The line name.</returns>
    public string LineOf(string id) => BuiltIn ? id : Ample.Language.PluginSchema.LineOf(id);

    /// <summary>Gets the pages of the plugin's own editor window.</summary>
    public IReadOnlyList<PluginPage> Pages { get; init; } = [];

    /// <summary>Gets the arguments the program is started with (a glue is told which plugin file to host).</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Gets what the plugin is: instrument or effect.</summary>
    public string Kind { get; init; } = "instrument";

    /// <summary>Gets what a glue found in a plugin file of another maker, or null for a plugin of the Standard itself.</summary>
    public ForeignPlugin? Foreign { get; init; }

    /// <summary>Gets what was left out or changed while reading the plugin (never silent).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Gets a VST3 plugin as the old host has it (<see cref="Ample.Language.Vst3Host"/>), or null: another format, or it is not scanned that way.</summary>
    public InstalledPlugin? Old { get; init; }

    /// <summary>Gets whether this is a VST3 plugin as the old host has it.</summary>
    public bool OldHost { get; init; }

    /// <summary>The plugin with the host a block of a song asks for (<see cref="Ample.Language.Vst3Host"/>), or null when it cannot be used with that host here.</summary>
    /// <param name="legacy">Whether the block gets the old host.</param>
    /// <returns>The plugin.</returns>
    public InstalledPlugin? With(bool legacy) => Foreign?.Format != "vst3" || OldHost == legacy ? this : legacy ? Old : null;

    /// <summary>Gets the name its toolprint is kept under in a project (<see cref="Ample.Language.Vst3Host.PrintName"/>), also what tells two running plugins apart.</summary>
    public string PrintName => Foreign?.Format == "vst3" ? Ample.Language.Vst3Host.PrintName(Id, OldHost) : Id;
}

/// <summary>A plugin of another maker (CLAP, legacy 2.x, VST3) that a glue hosts: where the file is and what a scan said about it.</summary>
public sealed record ForeignPlugin(
    string Format, string File, string FileHash, int Index, string UniqueId, string VersionText, string Vendor, int Bits, bool HasWindow, bool HasState,
    IReadOnlyList<string> Buses);

/// <summary>A page of a plugin's editor: a title and its sections.</summary>
public sealed record PluginPage(string Title, IReadOnlyList<PluginSection> Sections);

/// <summary>A section of a page: the parameters it shows, and optionally two that one pad moves together.</summary>
public sealed record PluginSection(string Title, IReadOnlyList<string> Params, IReadOnlyList<string> Pad);

/// <summary>
/// The installed plugins of this computer (the Standard 0.1). A plugin is found only in the plugin folders of the user
/// (<c>%LOCALAPPDATA%\ample\plugins-standard\id\version</c>), never in a project, and its program and avatar must be files inside its own folder.
/// </summary>
public static partial class StandardPlugins
{
    /// <summary>The version of the Standard this Studio speaks.</summary>
    public const string Standard = "0.1";

    /// <summary>The most parameters and presets one plugin may have: above it the plugin is refused with a message, never cut.</summary>
    public const int MaxParams = 4096;

    /// <summary>The most files one plugin may have: a folder with more is refused, never read in part (an approval stands for every file).</summary>
    public const int MaxFiles = 5000;

    private const long MaxManifestBytes = 256 * 1024;
    private const long MaxHashedBytes = 512L * 1024 * 1024;

    /// <summary>Gets the folder where plugins are installed (the variable is for tests).</summary>
    public static string Root => Environment.GetEnvironmentVariable("AMPLE_PLUGIN_PATH") is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample", "plugins-standard");

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9.-]{0,80}\z")]
    private static partial Regex IdShape();

    [GeneratedRegex(@"\A\d{1,6}\.\d{1,6}\.\d{1,6}\z")]
    private static partial Regex VersionShape();

    /// <summary>Whether a text has the shape of a plugin id.</summary>
    /// <param name="id">The text.</param>
    /// <returns>True when it does.</returns>
    public static bool IsId(string id) => IdShape().IsMatch(id);

    /// <summary>All plugins that can be used, and why others cannot.</summary>
    /// <param name="root">The plugin folder.</param>
    /// <returns>The plugins and the problems.</returns>
    public static (IReadOnlyList<InstalledPlugin> Plugins, IReadOnlyList<string> Problems) Discover(string root)
    {
        List<InstalledPlugin> found = [];
        List<string> problems = [];
        if (!Directory.Exists(root)) return (found, problems);
        foreach (string idFolder in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal).Take(500))
        {
            foreach (string folder in Directory.EnumerateDirectories(idFolder).Order(StringComparer.Ordinal).Take(100))
            {
                try
                {
                    found.Add(Read(folder));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or KeyNotFoundException
                    or InvalidOperationException or FormatException or AmpleException)
                {
                    problems.Add(folder + ": " + ex.Message);
                }
            }
        }

        return (found, problems);
    }

    /// <summary>Reads and checks one plugin folder (<c>.../id/version</c>).</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The plugin.</returns>
    /// <exception cref="InvalidDataException">The manifest is not acceptable.</exception>
    public static InstalledPlugin Read(string folder)
    {
        folder = Path.GetFullPath(folder);
        string manifest = Path.Combine(folder, "plugin.json");
        if (new FileInfo(manifest).Length > MaxManifestBytes) throw new InvalidDataException("plugin.json is too big.");
        _ = AllFiles(folder);   // a plugin that no approval can stand for is not offered
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifest));
        JsonElement m = doc.RootElement;
        string Text(string name) => m.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : string.Empty;

        string standard = Text("standard"), id = Text("id"), version = Text("version");
        if (standard != Standard) throw new InvalidDataException($"It needs the Standard {standard}; this Studio speaks {Standard}.");
        if (!IdShape().IsMatch(id)) throw new InvalidDataException("The id is not valid.");
        if (!VersionShape().IsMatch(version)) throw new InvalidDataException("The version must be major.minor.patch.");
        if (Path.GetFileName(folder) != version || Path.GetFileName(Path.GetDirectoryName(folder)) != id)
        {
            throw new InvalidDataException("The folder must be <id>/<version> as the manifest says.");
        }

        string kind = Text("kind");
        if (kind is not ("instrument" or "effect")) throw new InvalidDataException("The kind must be instrument or effect.");
        string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        string program = m.GetProperty("entry").GetProperty(os).GetString() ?? string.Empty;
        string programPath = Inside(folder, program) ?? throw new InvalidDataException("The program must be a file of the plugin folder.");
        string avatar = Text("avatar");
        string? avatarPath = avatar.Length == 0 ? null : Inside(folder, avatar) ?? throw new InvalidDataException("The avatar must be a file of the plugin folder.");
        List<string> warnings = [];
        (List<PluginParam> parameters, Dictionary<string, IReadOnlyDictionary<string, double>> presets, List<PluginPage> pages) = Parts(m, warnings);
        string title = Text("name");
        return new InstalledPlugin(id, title.Length > 0 ? title : id, version, Text("licence"), folder, programPath, parameters, presets, avatarPath)
        {
            Pages = pages,
            Kind = kind,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// An instrument that is built in, described with the parts of a manifest (params, presets, editor pages), so the editor, the controls and the avatar of a
    /// plugin work for it too. It has no folder and no program: the engine renders it.
    /// </summary>
    /// <param name="id">The block type.</param>
    /// <param name="manifestJson">The manifest parts.</param>
    /// <param name="avatarPath">The avatar file, or null.</param>
    /// <returns>The description.</returns>
    public static InstalledPlugin BuiltIn(string id, string manifestJson, string? avatarPath)
    {
        using JsonDocument doc = JsonDocument.Parse(manifestJson);
        JsonElement m = doc.RootElement;
        (List<PluginParam> parameters, Dictionary<string, IReadOnlyDictionary<string, double>> presets, List<PluginPage> pages) = Parts(m, null);
        string Text(string name) => m.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : string.Empty;
        return new InstalledPlugin(id, Text("name") is { Length: > 0 } name ? name : id, Text("version"), Text("licence"), string.Empty, string.Empty, parameters, presets, avatarPath)
        {
            Pages = pages,
            BuiltIn = true,
        };
    }

    // the parameters, presets and editor pages of a manifest: one reading for an installed plugin and a built-in instrument
    private static (List<PluginParam> Parameters, Dictionary<string, IReadOnlyDictionary<string, double>> Presets, List<PluginPage> Pages) Parts(
        JsonElement m, List<string>? warnings)
    {
        List<PluginParam> parameters = [];
        if (m.TryGetProperty("params", out JsonElement list))
        {
            int total = list.GetArrayLength();
            if (total > MaxParams) throw new InvalidDataException($"It has {total} parameters; the most that is accepted is {MaxParams}.");
            foreach (JsonElement p in list.EnumerateArray())
            {
                string param = p.GetProperty("id").GetString() ?? string.Empty;
                double min = p.GetProperty("min").GetDouble(), max = p.GetProperty("max").GetDouble(), value = p.GetProperty("default").GetDouble();
                if (param.Length is 0 or > 64 || max < min) throw new InvalidDataException("A parameter is not valid.");
                string label = p.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? param : param;
                string[]? labels = p.TryGetProperty("labels", out JsonElement said)
                    ? [.. said.EnumerateArray().Take(128).Select(x => x.GetString() ?? string.Empty).Where(x => x.Length is > 0 and <= 40)]
                    : null;
                string Said(string name) => p.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: <= 300 } t ? t : string.Empty;
                if (!ParamShape().IsMatch(param)) throw new InvalidDataException("A parameter id may hold letters, digits, - and _ only.");
                string control = Said("control"), style = Said("style");
                if (control.Length > 0 && PluginControlHints.KindOf(control) is null)
                {
                    warnings?.Add($"Parameter {param}: the control '{control}' is not known (knob, fader, toggle, rotary, wave); the host chooses.");
                    control = string.Empty;
                }
                else if (control.Length > 0 && !PluginControlHints.Fits(PluginControlHints.KindOf(control)!, new PluginParam(param, label, min, max, value, labels)
                {
                    Step = p.TryGetProperty("step", out JsonElement st) && st.ValueKind == JsonValueKind.Number ? st.GetDouble() : null,
                }))
                {
                    warnings?.Add($"Parameter {param}: the control '{control}' does not fit its values; the host chooses.");
                    control = string.Empty;
                }

                if (style.Length > 0 && style is not ("standard" or "alt"))
                {
                    warnings?.Add($"Parameter {param}: the style '{style}' is not known (standard, alt); the standard look is used.");
                    style = string.Empty;
                }

                parameters.Add(new PluginParam(param, label, min, max, Math.Clamp(value, min, max), labels)
                {
                    Control = control,
                    Style = style,
                    Group = Said("group"),
                    Doc = Said("doc") is { Length: > 0 } about ? about : null,
                    Unit = Said("unit") is { Length: > 0 } unit ? unit : null,
                    Key = Said("key"),
                    Step = p.TryGetProperty("step", out JsonElement step) && step.ValueKind == JsonValueKind.Number && step.GetDouble() > 0 ? step.GetDouble() : null,
                    Advanced = p.TryGetProperty("advanced", out JsonElement advanced) && advanced.ValueKind == JsonValueKind.True,
                });
            }
        }

        Dictionary<string, IReadOnlyDictionary<string, double>> presets = new(StringComparer.OrdinalIgnoreCase);
        if (m.TryGetProperty("presets", out JsonElement named))
        {
            int total = named.GetArrayLength();
            if (total > MaxParams) warnings?.Add($"It has {total} presets; the first {MaxParams} are used and {total - MaxParams} are left out.");
            foreach (JsonElement preset in named.EnumerateArray().Take(MaxParams))
            {
                presets[preset.GetProperty("name").GetString() ?? string.Empty] =
                    preset.GetProperty("values").EnumerateObject().ToDictionary(v => v.Name, v => v.Value.GetDouble(), StringComparer.Ordinal);
            }
        }

        return (parameters, presets, Pages(m, parameters));
    }

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_-]{0,63}\z")]
    private static partial Regex ParamShape();

    // the editor pages are data: titles and parameter ids, nothing else
    internal static List<PluginPage> Pages(JsonElement manifest, IReadOnlyList<PluginParam> parameters)
    {
        List<PluginPage> pages = [];
        if (!manifest.TryGetProperty("editor", out JsonElement editor) || !editor.TryGetProperty("pages", out JsonElement list)) return pages;
        HashSet<string> known = [.. parameters.Select(p => p.Id)];
        static string Title(JsonElement e) => e.TryGetProperty("title", out JsonElement t) && t.GetString() is { Length: <= 60 } said ? said : string.Empty;
        List<string> Ids(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement ids)
            ? [.. ids.EnumerateArray().Take(64).Select(x => x.GetString() ?? string.Empty).Where(known.Contains)]
            : [];
        foreach (JsonElement page in list.EnumerateArray().Take(12))
        {
            // a page may be for some hosts only: "hosts": ["native"] for what a web page cannot show
            if (page.TryGetProperty("hosts", out JsonElement hosts) && !hosts.EnumerateArray().Any(h => h.GetString() == "native")) continue;
            pages.Add(new PluginPage(Title(page), [.. page.GetProperty("sections").EnumerateArray().Take(24)
                .Select(s => new PluginSection(Title(s), Ids(s, "params"), Ids(s, "pad")))]));
        }

        return pages;
    }

    // a plain file name or relative path that stays inside the folder, with no link on the way
    private static string? Inside(string folder, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
        string full = ProjectPath.Resolve(new PhysicalFileSystem(), folder, relative.Replace('\\', '/'));
        return File.Exists(full) ? full : null;
    }

    /// <summary>Whether a version satisfies a requirement: empty, <c>1</c>, <c>1.2</c>, <c>1.2.3</c> or <c>&gt;=1.2</c>.</summary>
    /// <param name="version">The version of a plugin.</param>
    /// <param name="requirement">What a song asks for.</param>
    /// <returns>True when it fits.</returns>
    public static bool Satisfies(string version, string? requirement) => Ample.Language.PluginVersions.Satisfies(version, requirement);

    /// <summary>The newest installed version of a plugin that satisfies the requirement.</summary>
    /// <param name="plugins">The installed plugins.</param>
    /// <param name="id">The plugin.</param>
    /// <param name="requirement">The version asked for.</param>
    /// <returns>The plugin, or null.</returns>
    public static InstalledPlugin? Pick(IEnumerable<InstalledPlugin> plugins, string id, string? requirement) =>
        plugins.Where(p => p.Id == id && Satisfies(p.Version, requirement)).OrderByDescending(p => System.Version.Parse(p.Version)).FirstOrDefault();

    /// <summary>Why a plugin cannot be used, in one sentence.</summary>
    /// <param name="plugins">The installed plugins.</param>
    /// <param name="id">The plugin.</param>
    /// <param name="requirement">The version asked for.</param>
    /// <returns>The sentence.</returns>
    public static string Missing(IReadOnlyList<InstalledPlugin> plugins, string id, string? requirement)
    {
        if (string.IsNullOrEmpty(id)) return "Name the plugin: plugin \"<id>\".";
        string[] have = [.. plugins.Where(p => p.Id == id).Select(p => p.Version)];
        return have.Length == 0
            ? $"The plugin '{id}' is not installed on this computer."
            : $"The plugin '{id}' is installed in version {string.Join(", ", have)}, but this song asks for version {requirement}.";
    }

    private static readonly Dictionary<string, (string Files, string Hash)> Known = new(StringComparer.Ordinal);

    /// <summary>
    /// <see cref="Hash"/> for naming a take or a running plugin: a folder of which no name, size or time changed is not read again. Whoever decides whether the files may run
    /// asks <see cref="Hash"/>, as all of these can be the same while the bytes are not.
    /// </summary>
    /// <param name="folder">The plugin folder.</param>
    /// <returns>The SHA-256 as hex.</returns>
    public static string HashOnce(string folder)
    {
        string files = FilesOf(AllFiles(folder));
        lock (Known)
        {
            if (Known.TryGetValue(folder, out (string Files, string Hash) known) && known.Files == files) return known.Hash;
        }

        return Hash(folder);
    }

    /// <summary>
    /// Forgets the remembered hashes: another build can be put in place with the same names, sizes and times. A scan of the plugins that a person asks for does this, and
    /// every start of a plugin remembers what it read itself (<see cref="Hash"/>).
    /// </summary>
    public static void ForgetHashes()
    {
        lock (Known) Known.Clear();
    }

    // every file of a plugin folder, in the order of the hash; a folder that is too big is refused as a whole
    private static List<FileInfo> AllFiles(string folder)
    {
        List<FileInfo> files = [.. new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Take(MaxFiles + 1)];
        if (files.Count > MaxFiles) throw TooBig(string.Create(CultureInfo.InvariantCulture, $"more than {MaxFiles} files"));
        if (files.Sum(f => f.Length) > MaxHashedBytes) throw TooBig("more than 512 MB");
        files.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
        return files;
    }

    private static AmpleException TooBig(string what) => new("AMP5270", $"The plugin folder has {what}: the plugin is not used.");

    private static string FilesOf(IEnumerable<FileInfo> files)
    {
        StringBuilder all = new();
        foreach (FileInfo file in files)
        {
            all.Append(CultureInfo.InvariantCulture, $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}\n");
        }

        return all.ToString();
    }

    /// <summary>A hash over every file of the plugin folder, for the take cache: a changed file is another instrument. <see cref="HashOnce"/> gives this one from here on.</summary>
    /// <param name="folder">The plugin folder.</param>
    /// <returns>The SHA-256 as hex.</returns>
    /// <exception cref="AmpleException">AMP5270: the folder has more files or bytes than are read; no part of it is hashed.</exception>
    public static string Hash(string folder)
    {
        List<FileInfo> every = AllFiles(folder);
        string files = FilesOf(every);   // made before the reading: a file that changes meanwhile has another time the next time
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        byte[] buffer = new byte[1 << 16];
        foreach (FileInfo file in every)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(folder, file.FullName).Replace('\\', '/') + "\n"));
            using FileStream stream = File.OpenRead(file.FullName);
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                total += read;
                if (total > MaxHashedBytes) throw TooBig("more than 512 MB");
                hash.AppendData(buffer, 0, read);
            }
        }

        string made = Convert.ToHexStringLower(hash.GetHashAndReset());
        lock (Known) Known[folder] = (files, made);
        return made;
    }
}
