using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Stairway.Performance;

/// <summary>
/// The set of a project where the web keeps it: the key <c>performanceLayout</c> of <c>.ample/ui-state.json</c> (the server's <c>/api/project/ui-state</c>),
/// and the native decks under <c>performanceDecks</c>. Every other key of the file is kept as it is; the file is written whole through a temporary file.
/// </summary>
public static class PerformanceStore
{
    /// <summary>The largest ui-state file that is read or written (the server's limit).</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>The key of the set.</summary>
    public const string LayoutKey = "performanceLayout";

    /// <summary>The key of the decks.</summary>
    public const string DecksKey = "performanceDecks";

    /// <summary>The key of the native look of the pads (tint, icon, image, caption); the web does not know it and leaves it as it is.</summary>
    public const string StyleKey = "performanceStyle";

    private const string File = ".ample/ui-state.json";

    /// <summary>Reads the look of the pads of a project (the empty style when there is none).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The style.</returns>
    public static PerformanceStyle LoadStyle(string projectRoot) => PerformanceStyle.Parse((Read(projectRoot) ?? new JsonObject())[StyleKey]);

    /// <summary>Writes the look of the pads, keeping every other key of the file.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="style">The style.</param>
    /// <returns>Whether it was written, and why not.</returns>
    public static (bool Ok, string? Error) SaveStyle(string projectRoot, PerformanceStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return Write(projectRoot, state =>
        {
            if (style.Pads.Count == 0 && style.Lanes.Count == 0) state.Remove(StyleKey);
            else state[StyleKey] = style.ToJson();
        });
    }

    /// <summary>Writes the set and its look in one write.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="layout">The set.</param>
    /// <param name="style">The look.</param>
    /// <returns>Whether it was written, and why not.</returns>
    public static (bool Ok, string? Error) SaveAll(string projectRoot, PerformanceLayout layout, PerformanceStyle style)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(style);
        return Write(projectRoot, state =>
        {
            state[LayoutKey] = layout.ToJson();
            if (layout.Decks.Count > 0) state[DecksKey] = layout.DecksJson();
            else state.Remove(DecksKey);
            if (style.Pads.Count == 0 && style.Lanes.Count == 0) state.Remove(StyleKey);
            else state[StyleKey] = style.ToJson();
        });
    }

    /// <summary>Reads one key of the project ui-state (null when there is none or the file cannot be read).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="key">The key.</param>
    /// <returns>A copy of the value.</returns>
    public static JsonNode? LoadKey(string projectRoot, string key) => Read(projectRoot)?[key]?.DeepClone();

    /// <summary>Writes one key of the project ui-state, keeping every other key (null takes the key away).</summary>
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

    private static (bool Ok, string? Error) Write(string projectRoot, Action<JsonObject> change)
    {
        try
        {
            string path = PathOf(projectRoot);
            if (Read(projectRoot) is not { } state) return (false, "The project ui-state could not be read, so it is not written over.");
            change(state);
            byte[] bytes = Encoding.UTF8.GetBytes(state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (bytes.Length > MaxBytes) return (false, $"The project ui-state would be larger than {MaxBytes / 1024} KB.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            System.IO.File.WriteAllBytes(temp, bytes);
            SafeFile.MoveOver(temp, path);
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or AmpleException)
        {
            return (false, "The set could not be saved: " + ex.Message);
        }
    }

    /// <summary>Reads the set of a project; the empty set when there is none or the file cannot be read.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The set.</returns>
    public static PerformanceLayout Load(string projectRoot)
    {
        JsonObject state = Read(projectRoot) ?? new JsonObject();
        return PerformanceLayout.Parse(state[LayoutKey], state[DecksKey]);
    }

    /// <summary>Writes the set of a project, keeping every other key of the file. False and why when it could not be written.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="layout">The set.</param>
    /// <returns>Whether it was written, and why not.</returns>
    public static (bool Ok, string? Error) Save(string projectRoot, PerformanceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        try
        {
            string path = PathOf(projectRoot);
            // a file that is there but cannot be read is not written over: its other keys (MIDI-learn, snapshots) would be lost
            if (Read(projectRoot) is not { } state) return (false, "The project's ui-state could not be read, so it is not written over.");
            state[LayoutKey] = layout.ToJson();
            if (layout.Decks.Count > 0) state[DecksKey] = layout.DecksJson();
            else state.Remove(DecksKey);
            byte[] bytes = Encoding.UTF8.GetBytes(state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (bytes.Length > MaxBytes) return (false, $"The project's ui-state would be larger than {MaxBytes / 1024} KB.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            System.IO.File.WriteAllBytes(temp, bytes);
            SafeFile.MoveOver(temp, path);
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or AmpleException)
        {
            return (false, "The set could not be saved: " + ex.Message);
        }
    }

    // the whole ui-state as an object: an empty one when there is no file, null when it is there but too large, not JSON or not an object
    private static JsonObject? Read(string projectRoot)
    {
        try
        {
            string path = PathOf(projectRoot);
            FileInfo info = new(path);
            if (!info.Exists) return new JsonObject();
            if (info.Length > MaxBytes) return null;
            return JsonNode.Parse(System.IO.File.ReadAllBytes(path)) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or AmpleException)
        {
            return null;
        }
    }

    // the file, resolved inside the project (a link that leads out is refused, CLAUDE.md security rule 1)
    private static string PathOf(string projectRoot) => ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, File);
}
