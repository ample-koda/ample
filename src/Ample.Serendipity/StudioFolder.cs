using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Ample.Serendipity;

/// <summary>What <see cref="StudioFolder.Migrate(string)"/> did with the folder of the Studio's earlier name.</summary>
public enum FolderMigration
{
    /// <summary>There was no folder of the earlier name: nothing to do.</summary>
    None,

    /// <summary>The folder of the earlier name was moved to the new name (one rename: nothing is left behind).</summary>
    Moved,

    /// <summary>The folder was copied because it could not be moved. The earlier folder is kept (nothing is ever deleted after a copy).</summary>
    Copied,

    /// <summary>Both folders exist: nothing was touched (the new one is used; the earlier one is left for the person).</summary>
    BothExist,

    /// <summary>
    /// The folder could not be taken over now (a file is in use, an earlier Studio still runs, a file changed during the copy, no rights): the earlier folder is untouched and is
    /// used for this run, so no setting is split over two folders; the next start tries again.
    /// </summary>
    Failed,
}

/// <summary>What <see cref="StudioFolder.Migrate(string)"/> found and which folder the Studio uses now.</summary>
/// <param name="Result">What was done.</param>
/// <param name="Folder">The folder to use now: the new one, or the earlier one when it could not be taken over.</param>
/// <param name="Notice">A sentence for the person (where the data is, what to do), or null when nothing needs to be said.</param>
/// <param name="Lease">
/// Held while this instance uses the earlier folder (<see cref="FolderMigration.Failed"/>): no other Serendipity moves or copies it until this is disposed or the process ends; else null.
/// </param>
public sealed record MigrationReport(FolderMigration Result, string Folder, string? Notice, FolderLease? Lease = null);

/// <summary>
/// The folder of the Studio's own files for one person (<c>%LOCALAPPDATA%\ample\serendipity</c>): the settings, the recovery drafts, the assistant's copies, the logs. Under its
/// earlier names the Studio used <c>%LOCALAPPDATA%\ample\stairway</c> and before that <c>%LOCALAPPDATA%\ample\studio-app</c>; <see cref="Start"/> takes the newest of those
/// folders over once, so nothing a person set is lost. The earlier folders are never deleted.
/// </summary>
/// <remarks>
/// The rules, and why: a move is one rename, so it is tried first. When it fails, a copy is made to a temporary folder and checked (the files of the earlier folder must be the same
/// before and after the copy, because an earlier Studio may still write there); only then it is renamed. A copy never deletes the earlier folder: nothing proves the copy holds
/// every later write of an instance that still runs, and the earlier folder holds links that are not followed. When nothing works, the earlier folder is used for this run, so no
/// setting is saved into a new folder that would then hide the earlier one at the next start. Two Serendipity instances that start together take turns (a named mutex).
/// </remarks>
public static class StudioFolder
{
    /// <summary>The name of the folder, under <c>ample</c> in the person's local application data.</summary>
    public const string Name = "serendipity";

    /// <summary>The names the folder had before, newest first: <c>stairway</c>, then <c>studio-app</c>. Only the newest one that exists is taken over.</summary>
    public static readonly IReadOnlyList<string> EarlierNames = ["stairway", "studio-app"];

    /// <summary>The file a copy leaves in the earlier folder, so a later start knows the two folders are expected.</summary>
    public const string MarkerName = "serendipity-migrated.txt";

    /// <summary>The markers of every copy so far: this one and the one a copy from studio-app to stairway left (an earlier release).</summary>
    public static readonly IReadOnlyList<string> MarkerNames = [MarkerName, "stairway-migrated.txt"];

    private static string? active;
    private static FolderLease? lease;
    private static string? notice;
    private static FolderMigration? result;

    /// <summary>Gets the folder of this person: the new one, or the earlier one while it could not be taken over.</summary>
    public static string Default => active ?? Of(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>Gets what the person should be told about the folder at this start (null: nothing).</summary>
    public static string? Notice => notice;

    /// <summary>Gets what <see cref="Start"/> did (null before it ran).</summary>
    public static FolderMigration? Result => result;

    /// <summary>The folder under a given local application data folder.</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>The folder.</returns>
    public static string Of(string localAppData) => Path.Combine(localAppData, "ample", Name);

    /// <summary>Takes the earlier folder over (see <see cref="Migrate(string)"/>) and makes its answer the folder of this run. Called once, first thing at the start of the program.</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>What was done.</returns>
    public static MigrationReport Start(string localAppData)
    {
        MigrationReport report = Migrate(localAppData);
        active = report.Folder;
        lease = report.Lease;   // kept for the life of the program
        notice = report.Notice;
        result = report.Result;
        return report;
    }

    /// <summary>The newest earlier folder that exists, or null when there is none.</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>The path.</returns>
    public static string? EarlierOf(string localAppData) =>
        EarlierNames.Select(name => Path.Combine(localAppData, "ample", name)).FirstOrDefault(Directory.Exists);

    /// <summary>Takes the folder of the earlier name over, once.</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>What was done, the folder to use and what to tell the person.</returns>
    public static MigrationReport Migrate(string localAppData) => Migrate(localAppData, Hooks.Real);

    /// <summary>The places a test can replace: whether an earlier Studio runs, the move, and a moment inside the copy.</summary>
    /// <param name="EarlierRunning">Whether a Studio of the earlier name runs now.</param>
    /// <param name="Move">The rename of a folder.</param>
    /// <param name="DuringCopy">Called after the files are copied and before they are checked (null: nothing).</param>
    internal sealed record Hooks(Func<bool> EarlierRunning, Action<string, string> Move, Action? DuringCopy)
    {
        /// <summary>Gets how long a start waits for the instance that is taking the folder over; then it works in the earlier folder under a lease.</summary>
        public TimeSpan TurnTimeout { get; init; } = TimeSpan.FromSeconds(20);

        /// <summary>Gets what is called after the copy is checked and before it is made the folder (null: nothing).</summary>
        public Action? BeforeCommit { get; init; }

        /// <summary>Gets what is called right after the copy was made the folder (null: nothing).</summary>
        public Action? AfterCommit { get; init; }

        /// <summary>Gets what the program uses.</summary>
        public static Hooks Real { get; } = new(EarlierStudioRuns, Directory.Move, null);
    }

    /// <summary>Takes the folder over with the given hooks.</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <param name="hooks">The places a test replaces.</param>
    /// <returns>What was done.</returns>
    internal static MigrationReport Migrate(string localAppData, Hooks hooks)
    {
        ArgumentNullException.ThrowIfNull(localAppData);
        ArgumentNullException.ThrowIfNull(hooks);
        string current = Of(localAppData);
        // the newest earlier folder: stairway, or studio-app for someone who never ran Stairway (then it moves in one step). With both, stairway is taken and studio-app
        // stays as it is (it holds the marker of the copy to stairway, or it is the older copy)
        if (EarlierOf(localAppData) is not { } earlier) return new(FolderMigration.None, current, null);

        using Mutex turn = new(false, TurnName(localAppData));
        bool owned;
        try { owned = turn.WaitOne(hooks.TurnTimeout); }
        catch (AbandonedMutexException) { owned = true; }   // an instance ended in the middle: what it left is checked below
        if (!owned)
        {
            // the instance before us takes long (a big copy). Whatever folder this one is to use is decided in the same short step in which that one makes its choice final: either
            // the new folder is already there, or this one holds a lease on the earlier folder and the other one sees it before it moves or renames anything
            using Decision waiting = Decision.Enter(localAppData);
            if (!Directory.Exists(earlier)) return new(FolderMigration.None, current, null);
            if (Directory.Exists(current)) return BothExist(earlier, current);
            return Failed(localAppData, earlier, "another Serendipity is taking it over and it takes long");
        }

        try
        {
            // what the instance before us did is looked at again: the earlier folder may be gone, the new one there
            if (!Directory.Exists(earlier)) return new(FolderMigration.None, current, null);
            if (Directory.Exists(current)) return BothExist(earlier, current);
            if (hooks.EarlierRunning()) return Failed(localAppData, earlier, "an earlier AMPLE Studio still runs (close it first)");
            if (FolderLease.InUse(localAppData)) return Failed(localAppData, earlier, "another Serendipity is still using it (close it first)");
            using (Decision deciding = Decision.Enter(localAppData))
            {
                // the check and the rename are one step: a start that gives up waiting takes its lease in the same step, so it is either seen here or sees the new folder
                if (!deciding.Owned) return Failed(localAppData, earlier, "another Serendipity is deciding which folder to use");
                if (FolderLease.InUse(localAppData)) return Failed(localAppData, earlier, "another Serendipity is still using it (close it first)");
                try
                {
                    hooks.Move(earlier, current);
                    return new(FolderMigration.Moved, current, null);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // a folder in use (Explorer or a file open in it) stops a rename; a copy can still read it
                }
            }

            return Copy(localAppData, earlier, current, hooks);
        }
        finally
        {
            turn.ReleaseMutex();
        }
    }

    private static MigrationReport Copy(string localAppData, string earlier, string current, Hooks hooks)
    {
        string temporary = current + ".migrating";
        try
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);   // a copy that was cut short at an earlier start
            int links = 0;
            Dictionary<string, (long Length, long Ticks)> before = Snapshot(earlier, ref links);
            CopyWithoutLinks(earlier, temporary);
            hooks.DuringCopy?.Invoke();
            int linksAfter = 0;
            Dictionary<string, (long Length, long Ticks)> after = Snapshot(earlier, ref linksAfter);
            if (before.Count != after.Count || links != linksAfter || before.Any(p => !after.TryGetValue(p.Key, out (long Length, long Ticks) now) || now != p.Value))
            {
                Directory.Delete(temporary, recursive: true);
                return Failed(localAppData, earlier, "a file of the earlier folder changed while it was copied (an earlier Studio may still write there)");
            }

            hooks.BeforeCommit?.Invoke();
            using (Decision deciding = Decision.Enter(localAppData))
            {
                // a Serendipity that gave up waiting may be working in the earlier folder since the checks above, and may have written there: its lease is looked at again in the same
                // step that makes the copy the folder; if there is one, the copy is thrown away and this instance works in the earlier folder too
                if (!deciding.Owned || FolderLease.InUse(localAppData))
                {
                    Directory.Delete(temporary, recursive: true);
                    return Failed(localAppData, earlier, "another Serendipity started to use the earlier folder while it was copied");
                }

                Directory.Move(temporary, current);
            }

            hooks.AfterCommit?.Invoke();
            try { File.WriteAllText(Path.Combine(earlier, MarkerName), "This folder was copied to " + current + " when Serendipity started. It was kept, and nothing in it was deleted.\r\n"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the copy stands without the note */ }
            string linkNote = links > 0 ? $" {links} link(s) in it were not copied (a link is never followed); they are still in the earlier folder." : string.Empty;
            return new(FolderMigration.Copied, current,
                $"Serendipity copied your settings from {earlier} to {current}. The earlier folder was kept.{linkNote} You may delete it when you no longer use an earlier Studio.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { /* the temporary folder is removed at the next start */ }
            return Failed(localAppData, earlier, ex.Message);
        }
    }

    // the earlier folder is the folder of this run, so this instance holds a lease on it: another Serendipity that starts meanwhile does not move it away
    private static MigrationReport Failed(string localAppData, string earlier, string why)
    {
        FolderLease? held = FolderLease.Acquire(localAppData);
        string unprotected = held is null ? " It could not mark that folder as in use, so close every other Serendipity window before you start one again." : string.Empty;
        return new(FolderMigration.Failed, earlier,
            $"Serendipity could not take over your earlier settings folder ({why}). It uses {earlier} for now and tries again the next time it starts; nothing was changed there.{unprotected}",
            held);
    }

    /// <summary>The name of the mutex that makes starts take turns (a test holds it from another process).</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>The name.</returns>
    internal static string TurnName(string localAppData) => "Local\\ample-stairway-folder-" + KeyOf(localAppData);

    /// <summary>The key of a local application data folder in the names of the mutexes (two folders, as the tests use, never meet).</summary>
    internal static string KeyOf(string localAppData) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(localAppData.ToUpperInvariant())))[..16];

    private static MigrationReport BothExist(string earlier, string current) =>
        new(FolderMigration.BothExist, current, MarkerNames.Any(marker => File.Exists(Path.Combine(earlier, marker)))
            ? null
            : $"Two settings folders exist: Serendipity uses {current}. {earlier} was left as it is. If settings or recovery drafts are missing, close Serendipity and copy what you need from it.");

    // the short step in which the choice of the folder is made final (a rename, or taking a lease on the earlier folder): a named mutex, held for a moment, abandoned-safe
    private sealed class Decision : IDisposable
    {
        private readonly Mutex mutex;

        private Decision(Mutex mutex, bool owned)
        {
            this.mutex = mutex;
            Owned = owned;
        }

        /// <summary>Gets a value indicating whether the step is held (false: it could not be had in time; a caller that moves anything then does not).</summary>
        public bool Owned { get; }

        public static Decision Enter(string localAppData)
        {
            Mutex mutex = new(false, "Local\\ample-stairway-folder-decide-" + KeyOf(localAppData));
            bool owned;
            try { owned = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { owned = true; }   // its holder ended in the middle of a moment: nothing it did there is half made
            return new Decision(mutex, owned);
        }

        public void Dispose()
        {
            if (Owned) mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    // every file with its size and time, by relative path; a link is counted and not followed
    private static Dictionary<string, (long Length, long Ticks)> Snapshot(string folder, ref int links)
    {
        Dictionary<string, (long, long)> files = new(StringComparer.OrdinalIgnoreCase);
        Stack<DirectoryInfo> pending = new([new DirectoryInfo(folder)]);
        while (pending.Count > 0)
        {
            foreach (FileSystemInfo entry in pending.Pop().EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) links++;
                else if (entry is DirectoryInfo directory) pending.Push(directory);
                else if (entry is FileInfo file && !MarkerNames.Contains(file.Name, StringComparer.OrdinalIgnoreCase))
                {
                    files[Path.GetRelativePath(folder, file.FullName)] = (file.Length, file.LastWriteTimeUtc.Ticks);
                }
            }
        }

        return files;
    }

    private static void CopyWithoutLinks(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (FileSystemInfo entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            string target = Path.Combine(to, entry.Name);
            if (entry is DirectoryInfo directory) CopyWithoutLinks(directory.FullName, target);
            else File.Copy(entry.FullName, target);
        }
    }

    // a Studio of an earlier name (Ample.Studio.exe, Ample.Stairway.exe), or another Serendipity (a build from before the folder was renamed still uses the earlier folder and holds no lease): found by
    // the name of its program, never by its command line. This process is not counted.
    private static bool EarlierStudioRuns()
    {
        int self = Environment.ProcessId;
        foreach (string name in new[] { "Ample.Studio", "Ample.Stairway", "Ample.Serendipity" })
        {
            Process[] found = Process.GetProcessesByName(name);
            try { if (found.Any(p => p.Id != self)) return true; }
            finally { foreach (Process process in found) process.Dispose(); }
        }

        return false;
    }
}
