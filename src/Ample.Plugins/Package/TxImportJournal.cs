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
/// <para>
/// A power cut can lose or keep any change of a name that was not flushed, in any order, so every step that a later one counts on is flushed (<see cref="TxDisk"/>):
/// the files, the journal, the note of a move before the move, the new places, the record. The record is the moment that an import is complete. From there nothing goes back:
/// a journal that is still there, or comes back, next to its record is only tidied up. Taking back goes the other way: the record goes first, then the files, and the journal
/// goes when their absence is on the disk. A file system that cannot be asked to flush (<see cref="FolderFlushed.Unsupported"/>) keeps the order, and no promise. That a move of
/// a file is never seen as neither the old nor the new name is taken from the file system.
/// </para>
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
            TxDisk.FlushFile(file);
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
        TxDisk.Write(root, JournalFile(root, id), journal.ToJsonString(Indented) + "\n");
        stays = true;
        try
        {
            FlushFolders(root, ImportsFolder(root));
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
        string folder = ImportsFolder(root);
        if (!Directory.Exists(folder)) return list;
        foreach (string file in Directory.EnumerateFiles(folder, "*" + Ending).Order(StringComparer.Ordinal))
        {
            string id = Path.GetFileName(file)[..^Ending.Length];
            try
            {
                if (IsBusy(root, id)) continue;   // it did not stop: it is working at this moment
                JsonObject journal = Read(root, id);
                if (IsComplete(root, journal))
                {
                    using FileStream mine = Hold(root, id);
                    Tidy(root, journal);
                    continue;
                }

                list.Add(new JsonObject
                {
                    ["id"] = id,
                    ["song"] = journal.Text("song"),
                    ["package"] = journal.Text("package"),
                    ["files"] = journal.List("files").Count,
                    ["canFinish"] = CanFinish(root, journal),
                });
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                // a journal nobody can read has nothing to choose, and what could not be tidied up now is there at the next look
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
        if (IsComplete(root, journal))
        {
            Tidy(root, journal);
            return new JsonObject { ["state"] = "completed", ["song"] = journal.Text("song") };
        }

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
        if (IsComplete(root, journal))
        {
            Tidy(root, journal);
            throw new AmpleException("AMP5446", "This import was already complete, so it is not taken back. Its files are in the project.");
        }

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
                TxDisk.Move(from, target);
            }
            catch (IOException) when (Exists(target))
            {
                throw Taken(place);
            }

            AfterStep.Value?.Invoke("moved " + place);
        }

        // the new places first, then the old one: after this the files are nowhere else
        FlushFolders(root, [.. folders, StageFolder(root, id)]);
        AfterStep.Value?.Invoke("flushed folders");
        // security-ok: PrivateFile looks for links, and the name is checked to be in the folder of the imports
        TxDisk.Write(root, Path.Combine(root, RecordPlace(journal)), journal.Field("record")!.ToJsonString(Indented) + "\n");
        FlushFolders(root, ImportsFolder(root));
        AfterStep.Value?.Invoke("record");
        DropJournal(root, id);
    }

    // whether the record of this import is there: then every file reached its place, and what became of them since is the work of somebody else. A journal of 0.3.2 and before
    // does not tell: that version took the files away before the record
    private static bool IsComplete(string root, JsonObject journal)
    {
        string record = Path.Combine(root, RecordPlace(journal));
        PrivateFile.Refuse(root, record);
        if (journal.Field("moves") is null || !File.Exists(record)) return false;
        try
        {
            return JsonNode.DeepEquals(StrictJson.Parse(File.ReadAllText(record)), journal.Field("record"));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // the end of an import whose record is there. The program can have stopped before the record was flushed, so that is done again before the journal goes
    private static void Tidy(string root, JsonObject journal)
    {
        FlushFolders(root, [.. journal.List("files").Select(f => StillThere(Full(root, Place(root, f)))), ImportsFolder(root)]);
        DropJournal(root, journal.Need("id"));
        DropStage(root, journal.Need("id"));
    }

    // nothing depends on this any more: what stays, or comes back after a power cut, is seen for what it is. Never a reason to undo an import that is complete
    private static void DropJournal(string root, string id)
    {
        try
        {
            TxDisk.Delete(JournalFile(root, id));
            TxDisk.FlushFolder(ImportsFolder(root));
            AfterStep.Value?.Invoke("journal gone");
            TxDisk.Delete(MovesFile(root, id));
            AfterStep.Value?.Invoke("moves gone");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the next look at the imports does it again
        }
    }

    // before the move: a stop between the two is seen by the file that is still in the stage
    private static void WriteMove(string root, string id, string name)
    {
        string file = MovesFile(root, id);
        bool first = !File.Exists(file);
        TxDisk.Append(root, file, name);
        if (first) FlushFolders(root, ImportsFolder(root));
        AfterStep.Value?.Invoke("flushed move " + name);
    }

    // the names in folders, and of the folders above them up to the project, on the disk; an error when that fails
    private static void FlushFolders(string root, params string[] folders)
    {
        string top = Path.GetFullPath(root);
        HashSet<string> done = [];
        foreach (string folder in folders)
        {
            string? at = Path.GetFullPath(folder);
            for (; at is not null && done.Add(at); at = Path.GetDirectoryName(at))
            {
                TxDisk.FlushFolder(at);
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
            // the record first: next to it an import is complete, and that is not true any more when the first file is gone
            string record = Path.Combine(root, RecordPlace(journal));
            if (File.Exists(record))
            {
                TxDisk.Delete(record);
                FlushFolders(root, ImportsFolder(root));
            }

            AfterStep.Value?.Invoke("record gone");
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

                TxDisk.Delete(target);
                DropEmptyFolders(root, target);
                AfterStep.Value?.Invoke("took back " + Place(root, file));
            }

            // every place, also of what was gone already: it can have gone in a try before this one that did not come to its flush
            FlushFolders(root, [.. journal.List("files").Select(f => StillThere(Full(root, Place(root, f))))]);
            AfterStep.Value?.Invoke("flushed back");
            DropJournal(root, id);
            return !File.Exists(JournalFile(root, id));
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

    // the folder of a place, or the one above it that is there
    private static string StillThere(string target)
    {
        string folder = Path.GetDirectoryName(target)!;
        while (!Directory.Exists(folder)) folder = Path.GetDirectoryName(folder)!;
        return folder;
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

    private static string ImportsFolder(string root) => Path.Combine(root, ProjectLayout.AmpleFolder, "imports");

    private static string JournalFile(string root, string id) => Path.Combine(ImportsFolder(root), id + Ending);

    private static string MovesFile(string root, string id) => Path.Combine(ImportsFolder(root), id + ".moves");

    private static string BusyFile(string root, string id) => Path.Combine(ImportsFolder(root), id + ".busy");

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
