using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server;

/// <summary>
/// The permissions of a project that last ("always for this project": folders the assistant may write outside the project, and browser use). They are kept in this user's own AMPLE folder
/// (<c>ai-project-access/</c>, next to <c>ai-policy.json</c>), one file per project, keyed by the project id and the full path of the project folder. A project that is copied, shared,
/// restored or imported brings none: the old files inside the project (<c>.ample/ai/grants.json</c>, <c>.ample/ai/browser-access.json</c>) are ignored,
/// because there is no way to tell whether they were planted.
/// </summary>
internal static class ProjectAccessStore
{
    private static readonly object Gate = new();
    private static readonly HashSet<string> Warned = new(StringComparer.Ordinal);

    /// <summary>One project's record.</summary>
    internal sealed record Record(List<(string Path, string Kind)> Grants, bool Browser);

    private static string Normal(string root)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return OperatingSystem.IsWindows() ? full.ToLowerInvariant() : full;
    }

    private static string IdOf(string root)
    {
        try
        {
            string file = Path.Combine(root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
            return File.Exists(file) ? ProjectFile.Parse(File.ReadAllText(file)).Id.ToString("D") : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or AmpleException or FormatException)
        {
            return string.Empty;
        }
    }

    private static string FileOf(string root) =>
        Path.Combine(AmpleHome.DefaultPath(), "ai-project-access", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(IdOf(root) + "\n" + Normal(root))))[..40].ToLowerInvariant() + ".json");

    private static void WarnOld(string root)
    {
        string folder = Path.Combine(root, ProjectLayout.AmpleFolder, "ai");
        if ((File.Exists(Path.Combine(folder, "grants.json")) || File.Exists(Path.Combine(folder, "browser-access.json"))) && Warned.Add(Normal(root)))
        {
            Console.Error.WriteLine(
                $"AMPLE: the permissions in {folder} (grants.json, browser-access.json) are ignored: project permissions are kept in this user's own folder now. Grant them again if you need them.");
        }
    }

    /// <summary>Reads the record of a project (empty when there is none or it is damaged).</summary>
    internal static Record Read(string root)
    {
        lock (Gate)
        {
            WarnOld(root);
            try
            {
                string file = FileOf(root);
                if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject o)
                {
                    IEnumerable<JsonObject> stored = o["grants"] is JsonArray a ? a.OfType<JsonObject>() : [];
                    List<(string, string)> grants = [.. stored.Where(g => (string?)g["path"] is { Length: > 0 }).Select(g => ((string)g["path"]!, (string?)g["kind"] ?? "write"))];
                    return new Record(grants, o["browser"] is JsonValue v && v.TryGetValue(out bool b) && b);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
            {
                // damaged: nothing is allowed
            }

            return new Record([], false);
        }
    }

    /// <summary>Changes the record of a project.</summary>
    internal static void Update(string root, Func<Record, Record> change)
    {
        lock (Gate)
        {
            Record next = change(Read(root));
            string file = FileOf(root);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            JsonObject o = new()
            {
                ["projectId"] = IdOf(root),
                ["root"] = Path.GetFullPath(root),
                ["grants"] = new JsonArray([.. next.Grants.Select(g => (JsonNode)new JsonObject { ["path"] = g.Path, ["kind"] = g.Kind })]),
                ["browser"] = next.Browser,
            };
            Ample.Audio.IO.AtomicFile.ReplaceText(file, o.ToJsonString() + "\n");
        }
    }
}
