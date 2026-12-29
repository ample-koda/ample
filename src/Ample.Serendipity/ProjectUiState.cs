using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// What a project keeps about its screens where the web keeps it too: <c>.ample/ui-state.json</c> (the server's <c>/api/project/ui-state</c>), a value per key. Every
/// other key of the file is kept as it is; the file is written whole through a temporary file.
/// </summary>
public static class ProjectUiState
{
    /// <summary>The largest file that is read or written (the server's limit).</summary>
    public const int MaxBytes = 256 * 1024;

    private const string File = ".ample/ui-state.json";

    /// <summary>Reads one key (null when there is none or the file cannot be read).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="key">The key.</param>
    /// <returns>A copy of the value.</returns>
    public static JsonNode? LoadKey(string projectRoot, string key) => Read(projectRoot)?[key]?.DeepClone();

    /// <summary>Writes one key, keeping every other key (null takes the key away).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <returns>Whether it was written, and why not.</returns>
    public static (bool Ok, string? Error) SaveKey(string projectRoot, string key, JsonNode? value) =>
        Write(projectRoot, state =>
        {
            if (value is null) state.Remove(key);
            else state[key] = value.DeepClone();
        });

    /// <summary>Changes the file. A file that is there but cannot be read is not written over: its other keys would be lost.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="change">Changes the keys.</param>
    /// <param name="what">What is saved, for the message.</param>
    /// <returns>Whether it was written, and why not.</returns>
    internal static (bool Ok, string? Error) Write(string projectRoot, Action<JsonObject> change, string what = "The project ui-state")
    {
        try
        {
            string path = PathOf(projectRoot);
            if (Read(projectRoot) is not { } state) return (false, "The project ui-state could not be read, so it is not written over.");
            change(state);
            byte[] bytes = Encoding.UTF8.GetBytes(state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (bytes.Length > MaxBytes) return (false, $"The project ui-state would be larger than {MaxBytes / 1024} KB.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            SafeFile.Replace(path, bytes);
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or AmpleException)
        {
            return (false, what + " could not be saved: " + ex.Message);
        }
    }

    /// <summary>The whole file as an object: an empty one when there is no file, null when it is there but too large, not JSON or not an object.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The keys.</returns>
    internal static JsonObject? Read(string projectRoot)
    {
        try
        {
            string path = PathOf(projectRoot);
            FileInfo info = new(path);
            if (!info.Exists) return new JsonObject();
            if (info.Length > MaxBytes) return null;
            return StrictJson.Parse(new UTF8Encoding(false, true).GetString(System.IO.File.ReadAllBytes(path))) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or AmpleException)
        {
            return null;
        }
    }

    // the file, resolved inside the project (a link that leads out is refused, CLAUDE.md security rule 1)
    private static string PathOf(string projectRoot) => ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, File);
}
