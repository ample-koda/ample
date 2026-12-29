using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Plugins.Package;

/// <summary>
/// Puts the files of an import in the project all together or not at all. They are made in a folder of <c>.ample/tmp</c> first; then a journal in
/// <c>.ample/imports</c> says what will move where, the files move (the song last, never over another file), and the record takes the place of the journal. When a move
/// fails, what moved goes back. Before each move its number goes into the <c>.moves</c> file, so that taking back knows which files are of the import, also when the folder
/// of <c>.ample/tmp</c> is gone. When the program stops halfway, the journal stays, and the person chooses to finish the import or to take it back. Who works on an
/// import holds its <c>.busy</c> file, which the system lets go when the program stops: an import that is still busy, here or in another program, is not offered.
/// </summary>
internal sealed class TxImportJournal : IDisposable
{
    private const string Ending = ".pending.json";
    private const int Tries = 5;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly string root;
    private readonly string id;
    private readonly List<(string Place, string File)> staged = [];
    private readonly FileStream busy;
    private bool stays;

    /// <summary>Starts an import.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="id">The name of the import.</param>
    public TxImportJournal(string root, string id)
    {
        (this.root, this.id) = (root, id);
        Directory.CreateDirectory(StageFolder(root, id));
        busy = Hold(root, id);
    }

    /// <summary>Gets or sets what a test does after every step: it stands for the program that stops there.</summary>
    internal static AsyncLocal<Action<string>?> AfterStep { get; } = new();

    /// <summary>Gets what a test does when the files of an import are made and none has moved yet: it stands for another program that is at work in the project.</summary>
    internal static AsyncLocal<Action?> Staged { get; } = new();

    /// <summary>Gets what a test does while a look has the busy file open.</summary>
    internal static AsyncLocal<Action?> Looking { get; } = new();

    /// <summary>Gets what a test does in place of the wait before another try to hold an import.</summary>
    internal static AsyncLocal<Action<int>?> Waits { get; } = new();

    /// <summary>A place to make one file.</summary>
    /// <param name="place">Where the file goes in the project.</param>
    /// <returns>The path to write it to; there is nothing there.</returns>
    public string Stage(string place)
    {
        string file = Path.Combine(StageFolder(root, id), FormattableString.Invariant($"{staged.Count:D5}"));
        staged.Add((place, file));
        return file;
    }

    /// <summary>Moves the files to their places and writes the record.</summary>
    /// <param name="recordFile">The place of the record in the project.</param>
    /// <param name="record">The record.</param>
    /// <param name="ct">Stops it; what moved goes back.</param>
    /// <exception cref="AmpleException">AMP5445: a place was taken meanwhile. AMP5446: it failed and could not be taken back whole.</exception>
    public void Commit(string recordFile, JsonObject record, CancellationToken ct)
    {
        foreach ((string place, _) in staged)
        {
            if (Exists(Full(root, place))) throw Taken(place);
        }

        // on the disk before the journal says that they are there: after a power cut a file has its name, and without this it can be empty
        foreach ((_, string file) in staged)
        {
            AtomicFile.FlushToDisk(file);
            AfterStep.Value?.Invoke("flushed " + Path.GetFileName(file));
        }

        FlushFolders(root, StageFolder(root, id));
        JsonObject journal = new()
        {
            ["id"] = id,
            ["song"] = record["song"]!.DeepClone(),
            ["package"] = record["importedFrom"]?["file"]?.DeepClone(),
            ["recordFile"] = recordFile,
            ["files"] = new JsonArray([.. staged.Select(f => (JsonNode)new JsonObject { ["place"] = f.Place, ["staged"] = Path.GetFileName(f.File), ["sha256"] = TxFiles.Sha(f.File) })]),
            ["record"] = record.DeepClone(),
            ["moves"] = true,   // the moves are written down; a journal of 0.3.2 and before does not have it
        };
        PrivateFile.ReplaceText(root, JournalFile(root, id), journal.ToJsonString(Indented) + "\n");
        stays = true;
        FlushFolders(root, Path.GetDirectoryName(JournalFile(root, id))!);
        try
        {
            AfterStep.Value?.Invoke("journal");
            Move(root, journal, ct);
        }
        catch (Exception ex) when (ex is not TxStopped)
        {
            if (!Undo(root, journal, []))
            {
                throw new AmpleException(
                    "AMP5446", "The import failed halfway and not everything could be taken back: " + ex.Message + " Open the import window to finish it or to take it back.", ex);
            }

            stays = false;
            throw;
        }

        stays = false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!stays) DropStage(root, id);
        busy.Dispose();
    }

    /// <summary>The imports of a project that stopped halfway.</summary>
    /// <param name="root">The project folder.</param>
    /// <returns>For each its id, song, package and the number of files.</returns>
    public static JsonArray Pending(string root)
    {
        JsonArray list = [];
        string folder = Path.Combine(root, ProjectLayout.AmpleFolder, "imports");
        if (!Directory.Exists(folder)) return list;
        foreach (string file in Directory.EnumerateFiles(folder, "*" + Ending).Order(StringComparer.Ordinal))
        {
            string id = Path.GetFileName(file)[..^Ending.Length];
            try
            {
                if (IsBusy(root, id)) continue;   // it did not stop: it is working at this moment
                JsonObject journal = Read(root, id);
                list.Add(new JsonObject
                {
                    ["id"] = id,
                    ["song"] = journal.Text("song"),
                    ["package"] = journal.Text("package"),
                    ["files"] = journal.List("files").Count,
                    ["canFinish"] = CanFinish(root, journal),
                });
            }
            catch (AmpleException)
            {
                // a journal nobody can read has nothing to choose
            }
        }

        return list;
    }

    /// <summary>Finishes an import that stopped halfway.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="id">The import.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="AmpleException">AMP5446: the files that were still to move are gone or changed, or the import is still busy.</exception>
    public static JsonObject Finish(string root, string id)
    {
        CheckId(id);
        using FileStream mine = Hold(root, id);
        JsonObject journal = Read(root, id);
        if (!CanFinish(root, journal))
        {
            throw new AmpleException("AMP5446", "This import cannot be finished: a file of it is gone, or its place has another file now. Take it back and import the package again.");
        }

        Move(root, journal, CancellationToken.None);
        DropStage(root, id);
        return new JsonObject { ["state"] = "completed", ["song"] = journal.Text("song") };
    }

    /// <summary>Takes an import back that stopped halfway: the files it put in the project go, unless somebody changed them.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="id">The import.</param>
    /// <returns>What happened.</returns>
    /// <exception cref="AmpleException">AMP5446: a file could not be removed, or the import is still busy.</exception>
    public static JsonObject TakeBack(string root, string id)
    {
        CheckId(id);
        using FileStream mine = Hold(root, id);
        JsonObject journal = Read(root, id);
        List<string> kept = [];
        if (!Undo(root, journal, kept)) throw new AmpleException("AMP5446", "A file of the import could not be removed; close what uses it and try again.");
        DropStage(root, id);
        return new JsonObject { ["state"] = "rolled-back", ["song"] = journal.Text("song"), ["kept"] = new JsonArray([.. kept.Select(k => (JsonNode)k)]) };
    }

    private static void Move(string root, JsonObject journal, CancellationToken ct)
    {
        string id = journal.Need("id");
        HashSet<string> folders = [];
        foreach (JsonNode? file in journal.List("files"))
        {
            string place = Place(root, file), target = Full(root, place), from = Path.Combine(StageFolder(root, id), Name(file));
            folders.Add(Path.GetDirectoryName(target)!);
            if (!File.Exists(from) && File.Exists(target)) continue;   // it moved before the program stopped
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            WriteMove(root, id, Name(file));
            AfterStep.Value?.Invoke("moving " + place);
            try
            {
                File.Move(from, target, overwrite: false);
            }
            catch (IOException) when (Exists(target))
            {
                throw Taken(place);
            }

            AfterStep.Value?.Invoke("moved " + place);
        }

        // the journal goes only when the files are at their places on the disk, and the record too
        FlushFolders(root, [.. folders]);
        AfterStep.Value?.Invoke("flushed folders");
        // security-ok: PrivateFile looks for links, and the name is checked to be in the folder of the imports
        PrivateFile.ReplaceText(root, Path.Combine(root, RecordPlace(journal)), journal.Field("record")!.ToJsonString(Indented) + "\n");
        FlushFolders(root, Path.GetDirectoryName(JournalFile(root, id))!);
        AfterStep.Value?.Invoke("record");
        File.Delete(JournalFile(root, id));
        File.Delete(MovesFile(root, id));
    }

    // before the move: a stop between the two is seen by the file that is still in the stage
    private static void WriteMove(string root, string id, string name)
    {
        string file = MovesFile(root, id);
        PrivateFile.Refuse(root, file);
        bool first = !File.Exists(file);
        using (FileStream moves = new(file, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            moves.Write(Encoding.ASCII.GetBytes(name + "\n"));
            moves.Flush(flushToDisk: true);
        }

        if (first) FlushFolders(root, Path.GetDirectoryName(file)!);
        AfterStep.Value?.Invoke("flushed move " + name);
    }

    // the names in folders, and of the folders above them up to the project, on the disk (Windows keeps them itself: PhysicalFileSystem does nothing there)
    private static void FlushFolders(string root, params string[] folders)
    {
        PhysicalFileSystem disk = new();
        string top = Path.GetFullPath(root);
        HashSet<string> done = [];
        foreach (string folder in folders)
        {
            string? at = Path.GetFullPath(folder);
            for (; at is not null && done.Add(at); at = Path.GetDirectoryName(at))
            {
                disk.FlushDirectory(at);
                if (at == top) break;
            }
        }
    }

    // the files that the import can have moved. An older journal has no list: then a file that is gone from the stage moved, as long as the stage itself is there
    private static Func<string, bool> Moved(string root, JsonObject journal)
    {
        string id = journal.Need("id"), file = MovesFile(root, id);
        if (journal.Field("moves") is null) return Directory.Exists(StageFolder(root, id)) ? _ => true : _ => false;
        PrivateFile.Refuse(root, file);
        HashSet<string> moves = File.Exists(file) ? [.. File.ReadAllLines(file)] : [];
        return moves.Contains;
    }

    // removes what the import put in place, and nothing that is not its file; true when nothing of it is left. The files that stay at a place of the import are named
    private static bool Undo(string root, JsonObject journal, List<string> kept)
    {
        string id = journal.Need("id");
        try
        {
            Func<string, bool> moved = Moved(root, journal);
            foreach (JsonNode? file in journal.List("files").Reverse())
            {
                string target = Full(root, Place(root, file));
                if (!File.Exists(target))
                {
                    // it stopped right before the move: the folder that was made for the file is empty
                    if (journal.Field("moves") is not null && moved(Name(file))) DropEmptyFolders(root, target);
                    continue;
                }

                // still in the stage, or never moved: what is at the place is not of this import
                if (!moved(Name(file)) || File.Exists(Path.Combine(StageFolder(root, id), Name(file))) || TxFiles.Sha(target) != file.Need("sha256"))
                {
                    kept.Add(Place(root, file));
                    continue;
                }

                File.Delete(target);
                DropEmptyFolders(root, target);
            }

            string record = Path.Combine(root, RecordPlace(journal));
            if (File.Exists(record)) File.Delete(record);
            File.Delete(JournalFile(root, id));
            File.Delete(MovesFile(root, id));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DropEmptyFolders(string root, string target)
    {
        for (string? folder = Path.GetDirectoryName(target);
            folder is not null && folder.Length > root.Length && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any();
            folder = Path.GetDirectoryName(folder))
        {
            Directory.Delete(folder);
        }
    }

    private static bool CanFinish(string root, JsonObject journal)
    {
        string stage = StageFolder(root, journal.Need("id"));
        return journal.List("files").All(file =>
        {
            string from = Path.Combine(stage, Name(file)), target = Full(root, Place(root, file)), sha = file.Need("sha256");
            return File.Exists(from) ? !Exists(target) && TxFiles.Sha(from) == sha : File.Exists(target) && TxFiles.Sha(target) == sha;
        });
    }

    private static void CheckId(string id)
    {
        if (id.Length == 0 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) throw new AmpleException("AMP5285", "There is no such import.");
    }

    // one at a time works on an import, in this program or another one; the file goes when it is let go. A look (IsBusy) has the file open for a moment, so one
    // refusal does not say that somebody works on it: who works on it still does after the last try
    private static FileStream Hold(string root, string id)
    {
        string file = BusyFile(root, id);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        PrivateFile.Refuse(root, file);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(file))
            {
                if (attempt == Tries) throw new AmpleException("AMP5446", "This import is still busy, here or in another window or program. Wait until it is ready and try again.", ex);
                (Waits.Value ?? Thread.Sleep)(attempt * 10);   // 10, 20, 30, 40 ms
            }
        }
    }

    // a file that a program left when it stopped is held by nobody
    private static bool IsBusy(string root, string id)
    {
        string file = BusyFile(root, id);
        PrivateFile.Refuse(root, file);
        try
        {
            using FileStream free = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            Looking.Value?.Invoke();
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static JsonObject Read(string root, string id)
    {
        CheckId(id);
        string file = JournalFile(root, id);
        PrivateFile.Refuse(root, file);
        if (!File.Exists(file)) throw new AmpleException("AMP5285", "There is no such import.");
        try
        {
            JsonObject journal = StrictJson.Parse(File.ReadAllText(file)) as JsonObject ?? throw new JsonException();
            if (journal.Need("id") != id || journal.Field("record") is not JsonObject) throw new JsonException();
            // every path is checked before the first file moves or goes: a journal that is wrong further on changes nothing
            _ = RecordPlace(journal);
            foreach (JsonNode? each in journal.List("files")) _ = (Place(root, each), Name(each), each.Need("sha256"));
            return journal;
        }
        catch (JsonException)
        {
            throw new AmpleException("AMP5421", "The journal of this import is damaged.");
        }
    }

    // the journal is a file of the project, which can come from anyone: its paths are checked again
    private static string Place(string root, JsonNode? file) => TxImport.SafeDestination(
        root, file.Need("place"), file.Need("place") == ProjectLayout.AmpleFolder + "/plugin-settings.json" || PluginSounds.IsPlace(file.Need("place")));

    private static string Name(JsonNode? file) =>
        file.Need("staged") is var name && name.Length > 0 && name.All(char.IsAsciiDigit) ? name : throw new AmpleException("AMP5421", "The journal of this import is damaged.");

    private static string RecordPlace(JsonObject journal)
    {
        string place = journal.Need("recordFile"), folder = ProjectLayout.AmpleFolder + "/imports/";
        bool there = place.StartsWith(folder, StringComparison.Ordinal) && place.IndexOfAny(['/', '\\', ':'], folder.Length) < 0 && place.EndsWith(".json", StringComparison.Ordinal)
            && !place.EndsWith(Ending, StringComparison.Ordinal) && place.StartsWith(folder + journal.Need("id") + "-", StringComparison.Ordinal);   // its own record only
        return there ? place : throw new AmpleException("AMP5421", "The journal of this import is damaged.");
    }

    private static string Full(string root, string place) => ProjectPath.Resolve(new PhysicalFileSystem(), root, place);

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static AmpleException Taken(string place) => new("AMP5445", $"{place} already exists; nothing was overwritten.");

    private static string StageFolder(string root, string id) => Path.Combine(root, ProjectLayout.AmpleFolder, "tmp", "import-" + id);

    private static string JournalFile(string root, string id) => Path.Combine(root, ProjectLayout.AmpleFolder, "imports", id + Ending);

    private static string MovesFile(string root, string id) => Path.Combine(root, ProjectLayout.AmpleFolder, "imports", id + ".moves");

    private static string BusyFile(string root, string id) => Path.Combine(root, ProjectLayout.AmpleFolder, "imports", id + ".busy");

    private static void DropStage(string root, string id)
    {
        try
        {
            string folder = StageFolder(root, id);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // it is removed with .ample/tmp later
        }
    }
}

/// <summary>Stands in a test for the program that stops: nothing is taken back.</summary>
internal sealed class TxStopped : Exception;
