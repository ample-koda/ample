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
    /// <returns>The names and checksums, as the history keeps them.</returns>
    public static string Of(IFileSystem fs, string root, IReadOnlyDictionary<string, string> texts, string? before, CancellationToken cancellationToken)
    {
        Dictionary<string, string> known = before is null ? [] : Parse(before);
        SortedDictionary<string, string> found = new(StringComparer.Ordinal);
        if (texts.Count > 0)
        {
            foreach (string path in new Search(fs, root, known.Keys).Named(texts, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((Checksum(fs, root, path) ?? known.GetValueOrDefault(path)) is { } sum) found[path] = sum;   // a sample that cannot be read now does not stop the checkpoint
            }
        }

        return JsonSerializer.Serialize(found);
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
    /// <returns>The names and checksums.</returns>
    public static string? Read(SqliteConnection c, string nodeId)
    {
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'h_node_samples'";
        if ((long)command.ExecuteScalar()! == 0) return null;   // opened to read, and not written since AMPLE keeps them
        command.CommandText = "SELECT samples_json FROM h_node_samples WHERE node_id = $id";
        command.Parameters.AddWithValue("$id", nodeId);
        return command.ExecuteScalar() as string;
    }

    /// <summary>Keeps the samples of a node.</summary>
    /// <param name="c">The database.</param>
    /// <param name="nodeId">The node, which is there already.</param>
    /// <param name="samples">The names and checksums.</param>
    public static void Write(SqliteConnection c, string nodeId, string samples)
    {
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO h_node_samples (node_id, samples_json) VALUES ($id, $s)";
        command.Parameters.AddWithValue("$id", nodeId);
        command.Parameters.AddWithValue("$s", samples);
        command.ExecuteNonQuery();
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
        private readonly Queue<(string Path, string Text)> texts = new();

        public Search(IFileSystem fs, string root, IEnumerable<string> known)
        {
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

        public HashSet<string> Named(IReadOnlyDictionary<string, string> sources, CancellationToken cancellationToken)
        {
            if (files.Count == 0) return found;
            foreach ((string path, string text) in sources) texts.Enqueue((path, text));
            while (texts.TryDequeue(out (string Path, string Text) next))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsTrackerText(next.Path)) Tracker(next.Path, next.Text);
                else foreach (string place in FileReferences.Named(next.Text, places)) AddPlace(place);
            }

            return found;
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
            if (!found.Add(file)) return;
            if (SampleSet.IsSfz(file)) Map(file);
            else if (TrackerFormats.Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) Below(TrackerPaths.SamplesOf(file));
            else if (FileReferences.NamesFiles(file)) texts.Enqueue((file, Read(file)));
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
            string? At(string written) => TrackerPaths.Beside(folder, written) is { } at && files.Contains(at) ? at : null;
            try
            {
                IReadOnlyList<SfzDocument.SfzRegion> regions = SfzDocument.Parse(Read(map), include =>
                {
                    if (At(include) is not { } at) return string.Empty;
                    found.Add(at);
                    return Read(at);
                });
                foreach (string at in SfzDocument.SamplePaths(regions, written => At(written) is not null).OfType<string>().Select(At).OfType<string>()) Add(at);
            }
            catch (AmpleException)
            {
                // the build says what is wrong with the map
            }
        }

        // a map that is gone, or that another program holds, does not stop the checkpoint
        private string Read(string file)
        {
            try
            {
                return Place(fs, root, file) is { } full && fs.FileExists(full) ? ProjectPath.ReadImportText(full) ?? string.Empty : string.Empty;
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                return string.Empty;
            }
        }
    }
}
