using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Engine.Sfz;
using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Tracker;
using Microsoft.Data.Sqlite;

namespace Ample.Storage.History;

/// <summary>
/// The samples a checkpoint was made with: the name and the checksum of every file of the project that its texts name and that the history does not keep itself (audio, SoundFonts,
/// modules, SFZ maps and what those name). The files are not copied. The table has no trigger: an AMPLE from before it refuses a trigger it does not know (<c>SchemaGuard</c>),
/// and then the project would not open there.
/// </summary>
internal static class HistorySamples
{
    /// <summary>The table, made next to the other tables of the history.</summary>
    internal const string Table =
        "CREATE TABLE IF NOT EXISTS h_node_samples (node_id TEXT PRIMARY KEY REFERENCES h_nodes(node_id), samples_json TEXT NOT NULL);";

    // The key of the map record inside samples_json. Its value is text, as every value there is, and a private path is never read: an AMPLE from before passes it by
    private const string MapsKey = ".ample/named-through";

    /// <summary>What a checkpoint knows of its samples.</summary>
    /// <param name="Samples">The names and checksums, as the history keeps them.</param>
    /// <param name="Maps">Which files each map (or other file that names files) named, or null when it is not known: never read that as "none".</param>
    internal sealed record Known(string Samples, string? Maps);

    /// <summary>Whether a text of a checkpoint can name samples.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it can.</returns>
    public static bool NamesSamples(string path) => FileReferences.NamesFiles(path) || IsTrackerText(path);

    /// <summary>The samples that texts name, as they are on the disk now.</summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="texts">The texts by project path.</param>
    /// <param name="before">What the checkpoint before knows: a sample that is gone and still named stays known; null when it knows nothing.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>What the history keeps.</returns>
    public static Known Of(IFileSystem fs, string root, IReadOnlyDictionary<string, string> texts, Known? before, CancellationToken cancellationToken)
    {
        Dictionary<string, string> known = before is null ? [] : Parse(before.Samples);
        Search search = new(fs, root, known.Keys, before is { Maps: null } ? null : ParseMaps(before?.Maps));
        SortedDictionary<string, string> found = new(StringComparer.Ordinal);
        if (texts.Count > 0)
        {
            foreach (string path in search.Named(texts, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((Checksum(fs, root, path) ?? known.GetValueOrDefault(path)) is { } sum) found[path] = sum;   // a sample that cannot be read now does not stop the checkpoint
            }
        }

        return new Known(JsonSerializer.Serialize(found), JsonSerializer.Serialize(search.Maps));
    }

    /// <summary>What two checkpoints know together; for a sample that both name, the first one counts.</summary>
    /// <param name="mine">The first, or null when it knows nothing.</param>
    /// <param name="theirs">The second, or null when it knows nothing.</param>
    /// <returns>What both know, or null when neither knows anything.</returns>
    public static Known? Both(Known? mine, Known? theirs)
    {
        if (mine is null || theirs is null) return mine ?? theirs;
        bool unknown = mine.Maps is null || theirs.Maps is null;
        Dictionary<string, string> samples = Parse(theirs.Samples);
        foreach ((string path, string sum) in Parse(mine.Samples)) samples[path] = sum;
        Dictionary<string, string[]> maps = ParseMaps(theirs.Maps);
        foreach ((string map, string[] named) in ParseMaps(mine.Maps)) maps[map] = [.. named.Union(maps.GetValueOrDefault(map, []), StringComparer.Ordinal)];
        return new Known(JsonSerializer.Serialize(samples), unknown ? null : JsonSerializer.Serialize(maps));
    }

    /// <summary>The samples that are not what they were.</summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="known">What the history kept.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>"removed" for a file that is gone, "changed" for another one, in the order of their paths.</returns>
    public static IReadOnlyList<FileChange> Changes(IFileSystem fs, string root, string known, CancellationToken cancellationToken)
    {
        List<FileChange> changes = [];
        foreach ((string path, string sum) in Parse(known).OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Place(fs, root, path) is not { } full) continue;   // the history of a received project can name any path: nothing outside is read
            if (!fs.FileExists(full)) changes.Add(new FileChange(path, "removed"));
            else if (Checksum(fs, root, path) is { } now && now != sum) changes.Add(new FileChange(path, "changed"));
        }

        return changes;
    }

    /// <summary>Reads what a node knows of its samples, or null when it knows nothing.</summary>
    /// <param name="c">The database.</param>
    /// <param name="nodeId">The node.</param>
    /// <returns>What it knows.</returns>
    public static Known? Read(SqliteConnection c, string nodeId)
    {
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'h_node_samples'";
        if ((long)command.ExecuteScalar()! == 0) return null;   // opened to read, and not written since AMPLE keeps them
        command.CommandText = "SELECT samples_json FROM h_node_samples WHERE node_id = $id";
        command.Parameters.AddWithValue("$id", nodeId);
        if (command.ExecuteScalar() is not string json) return null;
        Dictionary<string, string> samples = Parse(json);
        return samples.Remove(MapsKey, out string? maps) ? new Known(JsonSerializer.Serialize(samples), maps) : new Known(json, null);
    }

    /// <summary>Keeps the samples of a node.</summary>
    /// <param name="c">The database.</param>
    /// <param name="nodeId">The node, which is there already.</param>
    /// <param name="known">What it knows.</param>
    public static void Write(SqliteConnection c, string nodeId, Known known)
    {
        Dictionary<string, string> samples = Parse(known.Samples);
        if (known.Maps is not null) samples[MapsKey] = known.Maps;
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO h_node_samples (node_id, samples_json) VALUES ($id, $s)";
        command.Parameters.AddWithValue("$id", nodeId);
        command.Parameters.AddWithValue("$s", JsonSerializer.Serialize(samples));
        command.ExecuteNonQuery();
    }

    private static Dictionary<string, string[]> ParseMaps(string? maps)
    {
        try
        {
            return maps is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string[]>>(maps) ?? [];
        }
        catch (JsonException)
        {
            return [];   // written by something else: nothing is known
        }
    }

    private static bool IsTrackerText(string path) => path.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> Parse(string known)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(known) ?? [];
        }
        catch (JsonException)
        {
            return [];   // written by something else: nothing is known
        }
    }

    // the full path of a file of the project, or null for one that no reader may open (outside, private, or a link that leads there)
    private static string? Place(IFileSystem fs, string root, string path)
    {
        if (path.Length == 0 || ProjectPath.IsPrivate(path, anyDepth: true)) return null;
        try
        {
            return ProjectPath.Resolve(fs, root, path);
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Checksum(IFileSystem fs, string root, string path)
    {
        try
        {
            return Place(fs, root, path) is { } full && fs.FileExists(full) ? "sha256:" + FileHashCache.Sha256Hex(full) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // finds what the texts name among the files that are there
    private sealed class Search
    {
        private readonly IFileSystem fs;
        private readonly string root;
        private readonly HashSet<string> files;
        private readonly string[] places;   // the files and their folders: a kit can be a folder
        private readonly HashSet<string> found = new(StringComparer.Ordinal);
        private readonly Queue<(string Path, string Text, bool Names)> texts = new();
        private readonly Queue<string> unread = new();   // files that name others and could not be read
        // kept without being read by itself. Never put in found: that stops Add, and a file that can be read is always read once, whichever comes first
        private readonly HashSet<string> kept = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]>? before;   // null: not known
        private readonly string[] knownBefore;
        private readonly Dictionary<string, SortedSet<string>> maps = new(StringComparer.Ordinal);
        private string? reading;   // the file whose names are being read; null for a text of the checkpoint itself

        public Search(IFileSystem fs, string root, IEnumerable<string> known, Dictionary<string, string[]>? before)
        {
            this.before = before;
            knownBefore = [.. known];
            this.fs = fs;
            this.root = root;
            files = [.. Files(root).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Where(f => !HistoryService.IsSource(f)), .. known];
            HashSet<string> all = new(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                for (string folder = TrackerPaths.Folder(file); folder.Length > 0 && all.Add(folder); folder = TrackerPaths.Folder(folder))
                {
                }
            }

            places = [.. all];
        }

        public IReadOnlyDictionary<string, SortedSet<string>> Maps => maps;

        public HashSet<string> Named(IReadOnlyDictionary<string, string> sources, CancellationToken cancellationToken)
        {
            if (files.Count == 0) return found;
            foreach ((string path, string text) in sources) texts.Enqueue((path, text, false));
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (texts.TryDequeue(out (string Path, string Text, bool Names) next))
                {
                    reading = next.Names ? next.Path : null;
                    if (IsTrackerText(next.Path)) Tracker(next.Path, next.Text);
                    else foreach (string place in FileReferences.Named(next.Text, places)) AddPlace(place);
                }
                else if (unread.TryDequeue(out string? file))
                {
                    reading = null;
                    Keep(file);
                }
                else
                {
                    return [.. found, .. kept];   // a new set: found itself stays what was read
                }
            }
        }

        private IEnumerable<string> Files(string folder)
        {
            foreach (string file in fs.GetFiles(folder)) yield return file;
            foreach (string inner in fs.GetDirectories(folder))
            {
                string name = Path.GetFileName(inner);
                if (string.Equals(name, ProjectLayout.AmpleFolder, StringComparison.OrdinalIgnoreCase) || SteeringFiles.IsGit(name) || fs.GetLinkTarget(inner) is not null) continue;
                foreach (string file in Files(inner)) yield return file;
            }
        }

        private void AddPlace(string place)
        {
            if (files.Contains(place)) Add(place);
            else Below(place);
        }

        private void Below(string folder)
        {
            foreach (string file in files.Where(f => f.StartsWith(folder + "/", StringComparison.Ordinal))) Add(file);
        }

        private void Add(string file)
        {
            if (reading is not null) Member(reading, file);
            if (!found.Add(file)) return;
            if (SampleSet.IsSfz(file)) Map(file);
            else if (TrackerFormats.Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) Below(TrackerPaths.SamplesOf(file));
            else if (FileReferences.NamesFiles(file))
            {
                if (Read(file) is { } text) texts.Enqueue((file, text, true));
                else unread.Enqueue(file);
            }
        }

        private void Member(string map, string file)
        {
            if (!maps.TryGetValue(map, out SortedSet<string>? named)) maps[map] = named = new SortedSet<string>(StringComparer.Ordinal);
            named.Add(file);
        }

        // a file that names others could not be read, wholly or in part: what was known through it stays known. A name that is gone from a file that can be read goes
        private void Keep(string map)
        {
            // without a record it is not known what came through this file: what the checkpoint behind knew stays for this one, and is not written down
            // as what this file named. So a sample that has nothing to do with it does not stay for good
            if (before is null)
            {
                kept.UnionWith(knownBefore);
                return;
            }

            // Add reads each of them when it can be read, so what it names now counts and not what the record says of it
            foreach (string file in before.GetValueOrDefault(map, []))
            {
                Member(map, file);
                Add(file);
            }
        }

        // as the player finds a sample of a tracker text: next to the text first, then from the project
        private void Tracker(string path, string text)
        {
            Below(TrackerPaths.SamplesOf(path));
            string folder = TrackerPaths.Folder(path);
            try
            {
                _ = TrackerText.Parse(
                    text,
                    written =>
                    {
                        if (new[] { TrackerPaths.Beside(folder, written), TrackerPaths.Beside(string.Empty, written) }.OfType<string>().FirstOrDefault(files.Contains) is { } at) Add(at);
                        return null;
                    },
                    TrackerLimits.Default,
                    CancellationToken.None);
            }
            catch (AmpleException)
            {
                // the build says what is wrong with the text
            }
        }

        private void Map(string map)
        {
            string folder = TrackerPaths.Folder(map);
            bool whole = true;
            string? At(string written) => TrackerPaths.Beside(folder, written) is { } at && files.Contains(at) ? at : null;
            string Text(string? file)
            {
                string? text = file is null ? null : Read(file);
                whole &= text is not null;
                return text ?? string.Empty;
            }

            // what the map names is recorded under the map alone, not under the text that named the map: its record would keep what the map dropped
            string? outer = reading;
            reading = null;
            try
            {
                IReadOnlyList<SfzDocument.SfzRegion> regions = SfzDocument.Parse(Text(map), include =>
                {
                    string? at = At(include);
                    if (at is not null)
                    {
                        kept.Add(at);
                        Member(map, at);
                    }

                    return Text(at);
                });
                foreach (string at in SfzDocument.SamplePaths(regions, written => At(written) is not null).OfType<string>().Select(At).OfType<string>())
                {
                    Member(map, at);
                    Add(at);
                }
            }
            catch (AmpleException)
            {
                whole = false;   // the build says what is wrong with the map
            }
            finally
            {
                reading = outer;
            }

            if (!whole) unread.Enqueue(map);
        }

        // a map that is gone, or that another program holds, does not stop the checkpoint
        private string? Read(string file)
        {
            try
            {
                return Place(fs, root, file) is { } full && fs.FileExists(full) ? ProjectPath.ReadImportText(full) : null;
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
