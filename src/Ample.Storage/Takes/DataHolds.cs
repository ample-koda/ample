using Ample.Core.Abstractions;

namespace Ample.Storage.Takes;

/// <summary>
/// The data that commits count on. A commit writes its data first and the rows that name it after, and a write that finds a file there does not write it again:
/// between the two, no row says that the file is needed. So a commit holds an id before it looks for the file, until its rows are in, and a removal decides and
/// removes one file at a time under <see cref="GateOf"/> and <see cref="TryAlone"/>.
/// <para>
/// In this process an id is held by name, keyed by the database of the takebank as <see cref="PendingTakes"/>: a project has many <see cref="Takebank"/> objects at
/// once. For another process (the command line beside a Studio that plays, two players with one cache) the hold is an open lock file, one per first byte of an id:
/// commits share it, a removal needs it alone. The operating system lets go of it when a process ends, also a killed one: the file that stays (at most 256, empty)
/// holds nothing.
/// </para>
/// <para>
/// Neither side goes on without the lock file. A removal that cannot have it alone leaves the data for the next clean-up. A commit waits for a removal that is at a
/// file; when that takes longer than its limit, or when no lock file can be made in the folder, the commit fails (AMP5601) before it stores anything: it ends with its
/// data on the disk or with an error, never with rows that name a file that may be on its way out. A removal has one of the 256 lock files at a time, so only
/// commits of data with that first byte wait; after one of them waited in vain, the next ones that would wait no longer try once and fail at once, for a minute.
/// </para>
/// </summary>
internal static class DataHolds
{
    /// <summary>How long a commit waits for a removal of another process that has the lock file. A removal has it for one data file.</summary>
    internal const int DefaultWaitMs = 30000;

    // banks that share a gate wait for each other's one file at most; a table with a gate per bank would grow with every stage a player opens
    private static readonly object[] Gates = [.. Enumerable.Range(0, 64).Select(_ => new object())];
    private static readonly Dictionary<string, int> Held = new(StringComparer.OrdinalIgnoreCase);

    // the lock files a commit waited for in vain, when, and for how long: for a while the next commits that would wait no longer try them once (the lock: Held).
    // The length counts: the half second of a segment put must not make a take, which waits 30 s, fail at once
    private static readonly Dictionary<string, (long Since, int Waited)> Stuck = new(StringComparer.OrdinalIgnoreCase);
    private const int StuckMs = 60000;

    /// <summary>The gate of a bank: held while a name is taken, and while a removal decides about one file and removes it.</summary>
    internal static object GateOf(string bank) => Gates[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(bank) % (uint)Gates.Length];

    /// <summary>The lock file of a data id.</summary>
    /// <param name="folder">The folder of the lock files of the bank.</param>
    /// <param name="dataId">The data id.</param>
    internal static string FileOf(string folder, string dataId) => Path.Combine(folder, dataId["sha256:".Length..][..2] + ".lock");

    /// <summary>
    /// Holds the lock file of the data alone, for the removal of one file. Null while a commit counts on the data, in this process or in another one (or on data with
    /// the same first byte: that file then waits for the next clean-up too), and where the lock file cannot be made or written. The caller has the gate.
    /// </summary>
    /// <param name="bank">The key of the bank.</param>
    /// <param name="folder">The folder of the lock files, or null for a bank only this process knows.</param>
    /// <param name="dataId">The data id.</param>
    internal static IDisposable? TryAlone(string bank, string? folder, string dataId)
    {
        lock (Held)
        {
            if (Held.ContainsKey(bank + "|" + dataId)) return null;
        }

        if (folder is null) return new MemoryStream(0);
        try
        {
            Directory.CreateDirectory(folder);
            return LockFile.Open(FileOf(folder, dataId), FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;   // a commit has it, or it cannot be had here: the data stays
        }
    }

    // The lock file, shared with other commits. Waits while a removal has it alone; an account that may not make the file opens the one that is there.
    // open: how the lock file is opened (a test gives an open that fails)
    internal static FileStream Share(string file, int waitMs, Func<string, FileStream>? open = null)
    {
        // a wait that ran out is not waited again by the next commit: a build of many takes says so once, early, and not after the sum of their waits
        int asked = waitMs;
        lock (Held)
        {
            if (Stuck.TryGetValue(file, out (long Since, int Waited) vain) && Environment.TickCount64 - vain.Since < StuckMs && asked <= vain.Waited) waitMs = 0;
        }

        long from = Environment.TickCount64;
        while (true)
        {
            try
            {
                FileStream shared;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    shared = open is null ? LockFile.Open(file, FileAccess.Read, FileShare.Read) : open(file);
                }
                catch (UnauthorizedAccessException) when (File.Exists(file))
                {
                    shared = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
                }

                lock (Held) Stuck.Remove(file);
                return shared;
            }
            catch (IOException e) when (LockFile.HeldByAnother(e, file))
            {
                // a removal has it
                if (Environment.TickCount64 - from >= waitMs)
                {
                    lock (Held)
                    {
                        // a wait that was cut short by the mark of a longer one leaves that mark as it is
                        // nor does a shorter one (a wait of 0 is not cut, and is shorter than any) write over a longer mark that still counts
                        bool longer = Stuck.TryGetValue(file, out (long Since, int Waited) was) && Environment.TickCount64 - was.Since < StuckMs && was.Waited > asked;
                        if (waitMs == asked && !longer) Stuck[file] = (Environment.TickCount64, asked);
                    }

                    throw new AmpleException(
                        "AMP5601", "Another AMPLE is cleaning up the take data of this project. The take was not stored. Try again when the clean-up is done.");
                }

                Thread.Sleep(5);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                throw new AmpleException(
                    "AMP5601",
                    $"AMPLE cannot make its lock file in {Path.GetDirectoryName(file)}. The take was not stored. Check the rights of that folder. ({e.Message})");
            }
        }
    }

    /// <summary>What one commit holds; disposed when its rows are in, or when it stopped.</summary>
    /// <param name="bank">The key of the bank.</param>
    /// <param name="folder">The folder of the lock files, or null for a bank only this process knows.</param>
    /// <param name="waitMs">How long it waits for a removal of another process.</param>
    internal sealed class Commit(string bank, string? folder, int waitMs) : IDisposable
    {
        private readonly HashSet<string> mine = new(StringComparer.Ordinal);
        private readonly Dictionary<string, FileStream> files = new(StringComparer.OrdinalIgnoreCase);
        private bool ended;

        /// <summary>Gets whether it was disposed: it holds nothing any more and takes nothing new.</summary>
        internal bool Ended
        {
            get
            {
                lock (files) return ended;
            }
        }

        /// <summary>Holds the data, before its file is looked for. Waits for a removal that is at a file now.</summary>
        /// <returns>False when this hold has ended (the flow that made it is done): nothing is held, and the caller holds for itself.</returns>
        /// <exception cref="AmpleException">AMP5601: the lock file could not be had; nothing is held and nothing may be stored.</exception>
        internal bool Hold(string dataId)
        {
            // one hold at a time: the puts of a flow that shares this (Takebank.HoldPuts) may not all come one after the other
            lock (files)
            {
                if (ended) return false;
                if (mine.Contains(dataId)) return true;
                if (folder is not null)
                {
                    // outside the gate: a removal of this process has the file alone under it, and is waited for like one of another process
                    string file = FileOf(folder, dataId);
                    if (!files.ContainsKey(file)) files[file] = Share(file, waitMs);
                }

                lock (GateOf(bank))
                {
                    lock (Held)
                    {
                        string key = bank + "|" + dataId;
                        Held[key] = Held.GetValueOrDefault(key) + 1;
                        mine.Add(dataId);
                    }
                }

                return true;
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            lock (files)
            {
                ended = true;

                // without the gate: letting go needs no removal to be out of the way, and a removal that is at a file (a move to an archive on a slow
                // disk) must not hold up a commit that is done
                lock (Held)
                {
                    foreach (string dataId in mine)
                    {
                        string key = bank + "|" + dataId;
                        if (Held[key] <= 1) Held.Remove(key);
                        else Held[key]--;
                    }

                    mine.Clear();
                }

                foreach (FileStream file in files.Values) file.Dispose();
                files.Clear();
            }
        }
    }
}
