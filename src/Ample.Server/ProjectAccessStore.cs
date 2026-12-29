using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server;

/// <summary>
/// The permissions of a project that last ("always for this project": folders the assistant may write outside the project, and browser use) and what the person accepted for it: the risks of
/// the assistant, the unsafe mode, the web without asking (finding 231). They are kept in this user's own AMPLE folder
/// (<c>ai-project-access/</c>, next to <c>ai-policy.json</c>), one file per project, keyed by the project id and the full path of the project folder. A project that is copied, shared,
/// restored or imported brings none: the old files inside the project (<c>.ample/ai/grants.json</c>, <c>.ample/ai/browser-access.json</c>) are ignored,
/// because there is no way to tell whether they were planted.
/// </summary>
internal static class ProjectAccessStore
{
    private static readonly object Gate = new();
    private static readonly HashSet<string> Warned = new(StringComparer.Ordinal);

    /// <summary>One project's record.</summary>
    internal sealed record Record(List<(string Path, string Kind)> Grants, bool Browser)
    {
        /// <summary>Gets when the person accepted the risks of an AI coding agent for this project, on this computer.</summary>
        public DateTimeOffset? Acknowledged { get; init; }

        /// <summary>Gets when the person accepted the extra risks of the unsafe mode.</summary>
        public DateTimeOffset? UnsafeAcknowledged { get; init; }

        /// <summary>Gets whether the person chose the unsafe mode (it needs <see cref="UnsafeAcknowledged"/> too).</summary>
        public bool Unsafe { get; init; }

        /// <summary>Gets whether the assistant and Koda may search the web and download a link without asking for each one.</summary>
        public bool WebWithoutApproval { get; init; }

        /// <summary>Gets the tasks that may use the browser until they end; the record of a task inside the project cannot say so.</summary>
        public IReadOnlyList<string> BrowserTasks { get; init; } = [];
    }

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
            return File.Exists(file) ? ProjectFile.Load(file).Id.ToString("D") : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or AmpleException or FormatException)
        {
            return string.Empty;
        }
    }

    private static string FileOf(string root) => Path.Combine(AmpleHome.DefaultPath(), "ai-project-access", KeyOf(root) + ".json");

    /// <summary>The name this user's own folder knows a project by: made of the project id and the full path, so a copy or a received project has another one.</summary>
    /// <param name="root">The project folder.</param>
    /// <returns>40 hexadecimal characters.</returns>
    internal static string KeyOf(string root) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(IdOf(root) + "\n" + Normal(root))))[..40].ToLowerInvariant();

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
                if (File.Exists(file) && StrictJson.Parse(File.ReadAllText(file)) is JsonObject o)
                {
                    IEnumerable<JsonObject> stored = o["grants"] is JsonArray a ? a.OfType<JsonObject>() : [];
                    List<(string, string)> grants = [.. stored.Where(g => (string?)g["path"] is { Length: > 0 }).Select(g => ((string)g["path"]!, (string?)g["kind"] ?? "write"))];
                    return new Record(grants, IsTrue(o, "browser"))
                    {
                        Acknowledged = Time(o, "acknowledged"),
                        UnsafeAcknowledged = Time(o, "unsafeAcknowledged"),
                        Unsafe = IsTrue(o, "unsafe"),
                        WebWithoutApproval = IsTrue(o, "webWithoutApproval"),
                        BrowserTasks = o["browserTasks"] is JsonArray t ? [.. t.OfType<JsonValue>().Select(x => x.TryGetValue(out string? id) ? id : string.Empty)] : [],
                    };
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
            {
                // damaged: nothing is allowed
            }

            return new Record([], false);
        }
    }

    private static bool IsTrue(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out bool b) && b;

    private static DateTimeOffset? Time(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue(out string? text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset at) ? at : null;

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
                ["acknowledged"] = next.Acknowledged?.ToString("O", CultureInfo.InvariantCulture),
                ["unsafeAcknowledged"] = next.UnsafeAcknowledged?.ToString("O", CultureInfo.InvariantCulture),
                ["unsafe"] = next.Unsafe,
                ["webWithoutApproval"] = next.WebWithoutApproval,
                ["browserTasks"] = new JsonArray([.. next.BrowserTasks.Select(id => (JsonNode)id)]),
            };
            Ample.Audio.IO.AtomicFile.ReplaceText(file, o.ToJsonString() + "\n");
        }
    }
}
