using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Plugins;

/// <summary>What a project asks for that touches this machine: the settings of one plugin and the hash a person approves.</summary>
/// <param name="Plugin">The plugin id.</param>
/// <param name="Values">The settings that differ from the plugin's own defaults, by name.</param>
/// <param name="Files">The program files the values name, with their sha256.</param>
/// <param name="Hash">The hash of the values and the files: any change of either needs a new approval.</param>
public sealed record MachineRequest(string Plugin, IReadOnlyDictionary<string, string> Values, IReadOnlyList<(string Path, string Hash)> Files, string Hash);

/// <summary>
/// The plugin settings that reach out of a project (security finding 81): a program, a folder of programs or models, or a server that gets the data and the token.
/// A plugin marks them with <c>"x-machine": true</c> in its settings schema. A song may never set them. A project may, and they count only after a person approved
/// exactly these values and program files on this machine; the approval is kept in the AMPLE folder of the user, never in a project.
/// </summary>
public static class MachineSettings
{
    // the shipped plugins; named here because a mark in their plugin.json would change the toolprint and so every AI take
    private static readonly Dictionary<string, string[]> Shipped = new(StringComparer.Ordinal)
    {
        ["acestep"] = ["endpoint", "allowRemote", "aceBinFolder", "modelsFolder", "demucsPython"],
        ["voice-clone"] = ["python", "pythonXtts", "pythonQwen3", "pythonChatterbox", "modelRoot", "ffmpeg", "xttsLicenceAccepted", "allowDownloads"],
    };

    /// <summary>The names of the machine settings of a plugin.</summary>
    /// <param name="plugin">The plugin.</param>
    public static IReadOnlyList<string> Names(PluginManifest plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return [.. Shipped.GetValueOrDefault(plugin.Id, []).Union(Marked(plugin.SettingsSchemaJson), StringComparer.Ordinal)];
    }

    private static IReadOnlyList<string> Marked(string schemaJson)
    {
        using JsonDocument schema = JsonDocument.Parse(schemaJson);
        if (schema.RootElement.ValueKind != JsonValueKind.Object || !schema.RootElement.TryGetProperty("properties", out JsonElement properties)) return [];
        return
        [
            .. properties.EnumerateObject()
                .Where(p => p.Value.TryGetProperty("x-machine", out JsonElement m) && m.ValueKind == JsonValueKind.True)
                .Select(p => p.Name),
        ];
    }

    /// <summary>Gets the file that holds the approvals of this machine.</summary>
    public static string DefaultStore() => Path.Combine(Ample.Audio.IO.AmpleHome.DefaultPath(), "approved-plugin-settings.json");

    /// <summary>What a project asks of this machine for a plugin, or null when it only uses the plugin's defaults.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="projectSettingsJson">The project's settings of this plugin.</param>
    public static MachineRequest? Request(PluginManifest plugin, string projectSettingsJson)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        using JsonDocument schema = JsonDocument.Parse(plugin.SettingsSchemaJson);
        JsonElement project;
        try
        {
            using JsonDocument parsed = JsonDocument.Parse(string.IsNullOrWhiteSpace(projectSettingsJson) ? "{}" : projectSettingsJson);
            project = parsed.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }

        if (project.ValueKind != JsonValueKind.Object) return null;
        SortedDictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (string name in Names(plugin))
        {
            if (!project.TryGetProperty(name, out JsonElement value)) continue;
            string text = Text(value);
            string byDefault = value.ValueKind == JsonValueKind.False ? "false" : string.Empty;
            if (schema.RootElement.TryGetProperty("properties", out JsonElement properties) && properties.TryGetProperty(name, out JsonElement property)
                && property.TryGetProperty("default", out JsonElement d))
            {
                byDefault = Text(d);
            }
            if (text.Length > 0 && text != byDefault) values[name] = text;
        }

        if (values.Count == 0) return null;
        List<(string, string)> files = [.. ProgramFiles(values).Select(f => (f, Sha256(f)))];
        StringBuilder all = new(plugin.Id);
        foreach ((string name, string value) in values) all.Append('\n').Append(name).Append('=').Append(value);
        foreach ((string path, string hash) in files) all.Append('\n').Append(path).Append(':').Append(hash);
        string total = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())));
        return new MachineRequest(plugin.Id, values, files, total);
    }

    /// <summary>Whether a person approved exactly this on this machine.</summary>
    public static bool IsApproved(string projectRoot, MachineRequest request, string? store = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Read(store ?? DefaultStore())[Key(projectRoot, request.Plugin)]?.GetValue<string>() == request.Hash;
    }

    /// <summary>Keeps a person's approval. Call it only after the person said yes to the values and files of the request.</summary>
    public static void Approve(string projectRoot, MachineRequest request, string? store = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        string file = store ?? DefaultStore();
        JsonObject all = Read(file);
        all[Key(projectRoot, request.Plugin)] = request.Hash;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Ample.Audio.IO.AtomicFile.ReplaceText(file, all.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    /// <summary>The requests of a project that nobody approved on this machine yet.</summary>
    public static IReadOnlyList<MachineRequest> Pending(
        string projectRoot, IEnumerable<DiscoveredPlugin> plugins, Func<string, string> projectSettings, string? store = null)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(projectSettings);
        return
        [
            .. plugins.Select(p => Request(p.Manifest, projectSettings(p.Manifest.Id)))
                .Where(r => r is not null && !IsApproved(projectRoot, r, store))
                .Select(r => r!),
        ];
    }

    /// <summary>The settings of a plugin in a project, as its <c>.ample/plugin-settings.json</c> holds them (<c>{}</c> when there are none).</summary>
    public static string ProjectSettings(string projectRoot, string pluginId)
    {
        try
        {
            string file = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, ".ample/plugin-settings.json");
            if (!File.Exists(file)) return "{}";
            using JsonDocument all = Ample.Core.Abstractions.StrictJson.ParseDocument(File.ReadAllText(file));
            return all.RootElement.TryGetProperty(pluginId, out JsonElement own) ? own.GetRawText() : "{}";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            return "{}";
        }
    }

    /// <summary>What a person reads before saying yes.</summary>
    public static string Describe(MachineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        StringBuilder text = new($"The plugin {request.Plugin} would use, as this project says:\n");
        foreach ((string name, string value) in request.Values) text.Append("  ").Append(name).Append(" = ").Append(Shown(value)).Append('\n');
        foreach ((string path, string hash) in request.Files) text.Append("  program: ").Append(Shown(path)).Append(" (sha256 ").Append(hash[..12]).Append("…)\n");
        return text.ToString();
    }

    // a value of a project is shown without control characters, so it cannot fake the lines around it
    private static string Shown(string value) => new([.. value.Select(c => char.IsControl(c) ? '?' : c).Take(300)]);

    private static string Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    private static string Key(string projectRoot, string plugin)
    {
        string full = Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return (OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full) + "|" + plugin;
    }

    // the files that would be started: a named program, or the tools of the ACE folder. A change of one of them asks again.
    private static IEnumerable<string> ProgramFiles(IReadOnlyDictionary<string, string> values)
    {
        foreach ((string name, string value) in values)
        {
            bool program = name == "ffmpeg" || name.StartsWith("python", StringComparison.Ordinal) || name == "demucsPython";
            if (program && Path.IsPathFullyQualified(value) && File.Exists(value)) yield return value;
            if (name != "aceBinFolder" || !Path.IsPathFullyQualified(value)) continue;
            foreach (string tool in new[] { "ace-lm", "ace-synth", "ace-server" })
            {
                string path = Path.Combine(value, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
                if (File.Exists(path)) yield return path;
            }
        }
    }

    private static string Sha256(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    private static JsonObject Read(string file)
    {
        try
        {
            return File.Exists(file) && Ample.Core.Abstractions.StrictJson.Parse(File.ReadAllText(file)) is JsonObject all ? all : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
