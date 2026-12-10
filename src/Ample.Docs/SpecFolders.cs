using System.Text.Json;

namespace Ample.Docs;

/// <summary>What a folder given to a command is.</summary>
public enum RootKind
{
    /// <summary>A folder with a song's files and no project.</summary>
    Plain,

    /// <summary>A folder with .ample/project.json.</summary>
    Project,

    /// <summary>An old AMPLE folder: spec/ and docs/ inside.</summary>
    AmpleFolder,

    /// <summary>A spec folder itself: templates/ and schema/ inside.</summary>
    SpecFolder,
}

/// <summary>Recognises spec and docs folders (strictly) and builds a <see cref="SpecRoot"/> from <c>--spec</c> and <c>--docs</c>.</summary>
public static class SpecFolders
{
    private static readonly string[] CoreBlocks = ["synth", "sampler", "master", "pan"];

    /// <summary>Says what a folder is. A project together with a spec sign is an error (the caller says to choose --root or --spec).</summary>
    public static (RootKind Kind, bool Both) Classify(string folder)
    {
        string full = Path.GetFullPath(folder);
        bool project = File.Exists(Path.Combine(full, ".ample", "project.json"));
        bool specSelf = Directory.Exists(Path.Combine(full, "templates")) && Directory.Exists(Path.Combine(full, "schema"));
        bool ample = Directory.Exists(Path.Combine(full, "spec")) && Directory.Exists(Path.Combine(full, "docs"));
        bool sign = specSelf || ample;
        if (project) return (RootKind.Project, sign);
        if (specSelf) return (RootKind.SpecFolder, false);
        return (ample ? RootKind.AmpleFolder : RootKind.Plain, false);
    }

    /// <summary>
    /// Checks a spec folder: with the marker it must verify; without it (an old folder, until the next release) the structure must hold and the result carries
    /// a warning. Returns the problem, or null; <paramref name="warning"/> is set for an old folder.
    /// </summary>
    public static string? CheckSpec(string specFolder, out string? warning)
    {
        warning = null;
        if (!Directory.Exists(specFolder)) return $"'{specFolder}' is not a folder.";
        if (File.Exists(Path.Combine(specFolder, SpecMarker.FileName))) return SpecMarker.Verify(specFolder);
        if (CheckStructure(specFolder) is { } problem) return problem;
        warning = $"old spec folder without {SpecMarker.FileName}: '{specFolder}'.";
        return null;
    }

    /// <summary>The structural check of a spec folder (templates with ids and the core blocks, the template schema, diagnostics.json, old-choices.json); null when it holds.</summary>
    public static string? CheckStructure(string specFolder)
    {
        if (!Directory.Exists(specFolder)) return $"'{specFolder}' is not a folder.";
        List<string> missing = [];
        string templates = Path.Combine(specFolder, "templates");
        if (!Directory.Exists(templates)) missing.Add("templates/");
        else
        {
            HashSet<string> ids = [];
            string[] required = RequiredKeys(specFolder);
            foreach (string file in Directory.GetFiles(templates, "*.json"))
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
                    if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("id", out JsonElement id) || id.ValueKind != JsonValueKind.String)
                    {
                        missing.Add($"a template id in templates/{Path.GetFileName(file)}");
                        continue;
                    }

                    foreach (string key in required.Where(k => !doc.RootElement.TryGetProperty(k, out _))) missing.Add($"\"{key}\" in templates/{Path.GetFileName(file)}");
                    ids.Add(id.GetString()!);
                }
                catch (JsonException)
                {
                    missing.Add($"valid JSON in templates/{Path.GetFileName(file)}");
                }
            }

            foreach (string core in CoreBlocks.Where(c => !ids.Contains(c))) missing.Add($"the core template \"{core}\"");
        }

        foreach (string file in new[] { Path.Combine("schema", "template.schema.json"), "diagnostics.json", "old-choices.json" })
        {
            if (!File.Exists(Path.Combine(specFolder, file))) missing.Add(file.Replace('\\', '/'));
        }

        if (missing.Count > 0) return $"'{specFolder}' is not a spec folder: missing {string.Join(", ", missing.Take(6))}{(missing.Count > 6 ? $" and {missing.Count - 6} more" : string.Empty)}.";
        return null;
    }

    private static string[] RequiredKeys(string specFolder)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(specFolder, "schema", "template.schema.json")));
            return doc.RootElement.TryGetProperty("required", out JsonElement r) ? [.. r.EnumerateArray().Select(e => e.GetString() ?? string.Empty)] : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return [];
        }
    }

    /// <summary>Checks a docs folder: docs/language/ must be there.</summary>
    public static string? CheckDocs(string docsFolder) =>
        Directory.Exists(Path.Combine(docsFolder, "language")) ? null : $"'{docsFolder}' is not a docs folder: missing language/.";

    /// <summary>
    /// The spec and docs for <c>--spec</c> and <c>--docs</c>: <paramref name="spec"/> is the spec folder itself (the parent that holds spec/ is taken as that spec/);
    /// docs default to the docs next to the given spec, else next to the program.
    /// </summary>
    public static SpecRoot FromSpec(string spec, string? docs, string programFolder, List<string> warnings, string? app = null)
    {
        string specFolder = Path.GetFullPath(spec);
        if (!Directory.Exists(Path.Combine(specFolder, "templates")) && Directory.Exists(Path.Combine(specFolder, "spec"))) specFolder = Path.Combine(specFolder, "spec");
        if (CheckSpec(specFolder, out string? warning) is { } problem) throw new Ample.Core.Abstractions.AmpleException("AMP5490", problem);
        if (warning is not null) warnings.Add(warning);
        string docsFolder = docs is not null ? Path.GetFullPath(docs) : DocsNextTo(specFolder, programFolder);
        if (CheckDocs(docsFolder) is { } docsProblem) throw new Ample.Core.Abstractions.AmpleException("AMP5491", docsProblem + " Give --docs.");
        return SpecRoot.Of(specFolder, docsFolder, app ?? Path.GetFullPath(programFolder));
    }

    private static string DocsNextTo(string specFolder, string programFolder)
    {
        string? parent = Path.GetDirectoryName(specFolder);
        if (parent is not null && Directory.Exists(Path.Combine(parent, "docs", "language"))) return Path.Combine(parent, "docs");
        return Path.Combine(Path.GetFullPath(programFolder), "docs");
    }
}
