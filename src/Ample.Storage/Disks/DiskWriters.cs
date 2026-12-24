using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;

namespace Ample.Storage.Disks;

/// <summary>
/// How many writers each disk gets (plan D step 7), kept per person in <c>disks.json</c> in the AMPLE user folder:
/// <c>{ "writers": { "default": 1, "disk:0": 2, "D:\\Takes": 2 } }</c>. A key is a disk key (<see cref="DiskIdentity"/>) or a folder; a folder entry
/// wins for everything under it and gets a queue of its own (the person says it is a disk of its own). Every count is 1 to <see cref="Max"/>.
/// </summary>
/// <param name="Default">The writers of a disk with no entry.</param>
/// <param name="Entries">The writers per disk key or folder.</param>
public sealed record DiskWriters(int Default, IReadOnlyDictionary<string, int> Entries)
{
    /// <summary>The most writers a disk can get.</summary>
    public const int Max = 4;

    /// <summary>The name of the file in the user folder.</summary>
    public const string FileName = "disks.json";

    private static readonly ConcurrentDictionary<string, (DateTime Written, long Size, DiskWriters Value)> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static readonly StringComparison PathCase = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>Gets one writer per disk, with no entries.</summary>
    public static DiskWriters Standard { get; } = new(1, new Dictionary<string, int>());

    /// <summary>A count clamped to 1 to <see cref="Max"/>.</summary>
    /// <param name="writers">The count.</param>
    /// <returns>The clamped count.</returns>
    public static int Clamp(double writers) => double.IsNaN(writers) ? 1 : (int)Math.Clamp(Math.Round(writers), 1, Max);

    /// <summary>Reads the settings of a user folder (one writer per disk when there is no file or it cannot be read).</summary>
    /// <param name="home">The AMPLE user folder.</param>
    /// <returns>The settings.</returns>
    public static DiskWriters Load(string home)
    {
        string path = Path.Combine(home, FileName);
        try
        {
            if (!File.Exists(path)) return Standard;
            FileInfo file = new(path);
            if (Cache.TryGetValue(path, out var hit) && hit.Written == file.LastWriteTimeUtc && hit.Size == file.Length) return hit.Value;
            DiskWriters read = Parse(File.ReadAllText(path));
            Cache[path] = (file.LastWriteTimeUtc, file.Length, read);
            return read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Standard;
        }
    }

    /// <summary>The settings in the text of a <c>disks.json</c> (one writer per disk when it cannot be read).</summary>
    /// <param name="json">The text.</param>
    /// <returns>The settings.</returns>
    public static DiskWriters Parse(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("writers", out JsonElement w)
                || w.ValueKind != JsonValueKind.Object) return Standard;
            int fallback = 1;
            Dictionary<string, int> entries = new(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty p in w.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Number || p.Name.Length == 0) continue;
                if (p.Name == "default") fallback = Clamp(p.Value.GetDouble());
                else entries[p.Name] = Clamp(p.Value.GetDouble());
            }

            return new DiskWriters(fallback, entries);
        }
        catch (JsonException)
        {
            return Standard;
        }
    }

    /// <summary>These settings with one entry set, or removed when <paramref name="writers"/> is null.</summary>
    /// <param name="key">A disk key, a folder or <c>default</c>.</param>
    /// <param name="writers">The count (clamped), or null to remove the entry.</param>
    /// <returns>The new settings.</returns>
    public DiskWriters With(string key, int? writers)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (key == "default") return this with { Default = Clamp(writers ?? 1) };
        Dictionary<string, int> entries = new(Entries, StringComparer.OrdinalIgnoreCase);
        if (writers is { } n) entries[key] = Clamp(n);
        else entries.Remove(key);
        return this with { Entries = entries };
    }

    /// <summary>Writes the settings into a user folder (the whole file at once).</summary>
    /// <param name="home">The AMPLE user folder.</param>
    public void Save(string home)
    {
        Directory.CreateDirectory(home);
        JsonObject writers = new() { ["default"] = Default };
        foreach (KeyValuePair<string, int> e in Entries.OrderBy(e => e.Key, StringComparer.Ordinal)) writers[e.Key] = e.Value;
        AtomicFile.ReplaceText(Path.Combine(home, FileName), new JsonObject { ["writers"] = writers }.ToJsonString(Indented));
    }

    /// <summary>The queue a write into a folder joins and its number of writers: a folder entry that holds the folder, else the folder's disk.</summary>
    /// <param name="folder">The folder the write goes to.</param>
    /// <param name="disk">The disk of a folder (<see cref="DiskIdentity.Of"/>; a seam for tests).</param>
    /// <returns>The queue key and its writers.</returns>
    public (string Lane, int Writers) LaneOf(string folder, Func<string, DiskInfo>? disk = null)
    {
        string full = Path.GetFullPath(folder);
        KeyValuePair<string, int>? best = null;
        int bestLength = -1;
        foreach (KeyValuePair<string, int> e in Entries)
        {
            if (!Path.IsPathFullyQualified(e.Key)) continue;
            string entry = Path.TrimEndingDirectorySeparator(Path.GetFullPath(e.Key));
            bool holds = full.Equals(entry, PathCase)
                || (full.StartsWith(entry, PathCase) && full.Length > entry.Length
                    && (entry[^1] is '/' or '\\' || full[entry.Length] is '/' or '\\'));
            if (holds && entry.Length > bestLength)
            {
                best = e;
                bestLength = entry.Length;
            }
        }

        if (best is { } folderEntry) return ("folder:" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderEntry.Key)), folderEntry.Value);
        string key = (disk ?? DiskIdentity.Of)(full).Key;
        return (key, Entries.TryGetValue(key, out int n) ? n : Default);
    }
}
