using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Engine.Hum;
using Ample.Engine.Modules;

namespace Ample.Serendipity;

/// <summary>
/// Three more of the web's tools, on AMPLE's shared libraries: the components a song can see, the melody in a hummed recording, and what the project did since the copy was
/// made. All read only.
/// </summary>
public sealed partial class AssistantTools
{
    private static IEnumerable<JsonObject> ProjectTools() =>
    [
        Tool("ample_components", "The components a song can see (its own and the imported ones): the block type to write, versions, inputs, properties and outputs.",
            ("path", "string", "The song.", true)),
        Tool("ample_hum", "The melody in a hummed WAV recording: notes, key and the notes text of a midi-clip.",
            ("source", "string", "The WAV: a project file, or attachments/<name> for one the person attached.", true), ("tempo",
                "string", "BPM (120).", false), ("key", "string", "A key, if known.", false)),
        Tool("ample_changes_since", "What the person changed in the project since your copy was made. Call it when a conversation goes on later."),
    ];

    private string? CallProjectTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        return name switch
        {
            "ample_components" => Components(Arg("path")),
            "ample_hum" => Hum(Arg("source"), Arg("tempo"), Arg("key")),
            "ample_changes_since" => ChangesSince(),
            _ => null,
        };
    }

    private string Components(string path)
    {
        (_, string text) = Song(path);
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock(), assetRoot);
        (IReadOnlyList<ComponentListing> components, _) = ComponentCatalog.List(modules, text, spec);
        if (components.Count == 0) return "The song can see no components.";
        StringBuilder answer = new();
        foreach (ComponentListing c in components.Take(100))
        {
            answer.AppendLine($"{c.Path} ({c.Kind}) {c.Title}: {c.Description}");
            answer.AppendLine($"  version {c.DefaultVersion}; inputs: {string.Join(", ", c.Inputs.Select(m => m.Name))}; properties: {string.Join(", ", c.Properties.Select(m => m.Name))};"
                + $" outputs: {string.Join(", ", c.Outputs.Select(m => m.Name))}");
        }

        return answer.ToString();
    }

    private string Hum(string source, string tempo, string key)
    {
        if (string.IsNullOrWhiteSpace(source) || ProjectPath.IsPrivate(source) || !source.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Give source: a WAV file.");
        string from = source.Replace('\\', '/').StartsWith("attachments/", StringComparison.Ordinal) ? Path.GetDirectoryName(root)! : assetRoot ?? root;
        string full = ProjectPath.Resolve(new PhysicalFileSystem(), from, source);
        if (!File.Exists(full)) throw new ArgumentException($"There is no file '{source}'.");
        if (new FileInfo(full).Length > 50L * 1024 * 1024) throw new ArgumentException("That recording is too big (over 50 MB).");
        double bpm = double.TryParse(tempo, System.Globalization.CultureInfo.InvariantCulture, out double given) && given is >= 20 and <= 400 ? given : 120;
        return HumTranscriber.ToJson(HumTranscriber.Transcribe(File.ReadAllBytes(full), new HumOptions(bpm, 0.25, key.Length <= 20 ? key : string.Empty))).ToJsonString();
    }

    // the baseline the copy was made with, compared with the project as it is now
    private string ChangesSince()
    {
        if (assetRoot is null) throw new ArgumentException("The project is not known here.");
        string file = AssistantWorkspace.BaselineOf(Path.GetDirectoryName(root)!);
        Dictionary<string, string>? before = File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) : null;
        if (before is null) throw new ArgumentException("There is nothing to compare with.");
        List<string> lines = [];
        foreach ((string relative, string saved) in before)
        {
            string hash = saved.Split(':')[^1];   // the file on the disk, also when the copy got the text of an editor
            if (!AssistantWorkspace.IsAllowedPath(relative)) continue;
            string now = ProjectPath.Resolve(new PhysicalFileSystem(), assetRoot, relative);
            if (!File.Exists(now)) { if (hash.Length > 0) lines.Add("removed: " + relative); }
            else if (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(now))) != hash) lines.Add("changed: " + relative);
        }

        return lines.Count == 0 ? "No file of your copy changed in the project." : string.Join("\n", lines.Order(StringComparer.Ordinal));
    }
}
