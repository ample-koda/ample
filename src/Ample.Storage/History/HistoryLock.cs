using System.Collections.Concurrent;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Storage.History;

/// <summary>
/// One lock for everything that changes what the history owns in the takebank. A checkpoint owns its content exactly while it is not reclaimed, and the two
/// moments that change that (the clean-up of the history, Bring back) must be whole for everybody who asks. So every write of the history has this lock for its
/// duration, the clean-up of the history for its whole run, and a removal of a data file by anybody else for that one file.
/// <para>
/// The order, for everything that waits: the gates of the server and the Studio and the slot of the project, the instance lock of the project, a slot of the writer
/// pool, the gate of the segment cache, this lock, the lock file of the data, the gate of the takebank (<see cref="Takes.DataHolds"/>), a write transaction of
/// SQLite. The journal has a gate of its own that is held for one record at a time and takes nothing under it; the command bus holds no lock. Two pairs run the
/// other way and neither waits: a removal has the gate of the takebank and then tries the lock file of the data once, and the segment cache has its gate and then
/// tries this lock without a wait. A commit of a take takes the lock file of the data and the gate, never this lock.
/// </para>
/// <para>
/// A command that looks first and writes later has this lock for all of it (<c>HistoryService.WholeAsync</c>): what it read of the branches, the tags and the folder
/// is still so when it writes. Nothing under the lock waits for a person or for a network; what does take time under it is local: the files of the project that are
/// read and written, the check of the quality of a master before a promote or a merge into the main branch, and a clean-up.
/// </para>
/// <para>
/// In the process it is a semaphore per project, for another process the lock file <c>.ample/locks/history.lock</c>, held alone. Nobody goes on without it: a write
/// of the history waits and then fails (AMP5204) with nothing changed, a removal leaves the file for the next clean-up. Where the lock file cannot be made at all
/// the write fails with AMP5614, which names the folder: that is not "busy", and waiting does not help.
/// </para>
/// </summary>
internal static class HistoryLock
{
    /// <summary>How long a write of the history waits for another one, or for a clean-up.</summary>
    internal const int DefaultWaitMs = 30000;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> InProcess = new(StringComparer.OrdinalIgnoreCase);

    // The lock this flow has: what it calls does not take it again. It is the lock itself and not a name, because the mark goes along into everything that
    // is started under it (a task, a worker made on first use) and outlives the lock there: a lock that was let go of marks nothing.
    // What is started under it and not awaited does count as having it for as long as the lock is held: do not start such work under the lock.
    private static readonly AsyncLocal<Holder?> Mine = new();

    private static string KeyOf(string root) => Path.GetFullPath(Path.Combine(root, ProjectLayout.AmpleFolder, "history.db"));

    /// <summary>The lock file of a project.</summary>
    /// <param name="root">The project folder.</param>
    internal static string FileOf(string root) => Path.Combine(root, ProjectLayout.AmpleFolder, "locks", "history.lock");

    /// <summary>Gets whether this flow has the lock of the project, and still has it.</summary>
    /// <param name="root">The project folder.</param>
    internal static bool HeldHere(string root) => Mine.Value is { Gone: false } held && string.Equals(held.Key, KeyOf(root), StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes the lock, or gives null when it could not be had in time. For code that is not async; inside a flow that has it, nothing is taken.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="waitMs">How long to wait.</param>
    /// <returns>The lock, to dispose; or null.</returns>
    internal static IDisposable? TryTake(string root, int waitMs)
    {
        if (HeldHere(root)) return new Nothing();
        long from = Environment.TickCount64;
        SemaphoreSlim here = InProcess.GetOrAdd(KeyOf(root), _ => new SemaphoreSlim(1, 1));
        if (!here.Wait(waitMs)) return null;
        FileStream? file = Alone(root, from, waitMs, out _);
        if (file is null)
        {
            here.Release();
            return null;
        }

        Holder held = new(KeyOf(root), here, file);
        held.MarkForGood();
        return held;
    }

    /// <summary>Takes the lock for a write of the history, or fails with nothing changed.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="waitMs">How long to wait.</param>
    /// <returns>The lock, to dispose.</returns>
    /// <exception cref="AmpleException">AMP5204 when another write or a clean-up has it for longer; AMP5614 when the lock file cannot be made.</exception>
    internal static IDisposable Take(string root, int waitMs)
    {
        if (HeldHere(root)) return new Nothing();
        long from = Environment.TickCount64;
        SemaphoreSlim here = InProcess.GetOrAdd(KeyOf(root), _ => new SemaphoreSlim(1, 1));
        if (!here.Wait(waitMs)) throw Busy();
        Holder held = Finish(root, here, from, waitMs);
        held.MarkForGood();
        return held;
    }

    /// <summary>
    /// Takes the lock for a write of the history that awaits. The caller marks its own flow with <see cref="Holder.Mark"/> right after, in its own method: a mark
    /// set in here would not reach it.
    /// </summary>
    /// <param name="root">The project folder.</param>
    /// <param name="waitMs">How long to wait.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The lock, to dispose.</returns>
    /// <exception cref="AmpleException">AMP5204 when another write or a clean-up has it for longer; AMP5614 when the lock file cannot be made.</exception>
    internal static async ValueTask<Holder> TakeAsync(string root, int waitMs, CancellationToken cancellationToken)
    {
        long from = Environment.TickCount64;
        SemaphoreSlim here = InProcess.GetOrAdd(KeyOf(root), _ => new SemaphoreSlim(1, 1));
        if (!await here.WaitAsync(waitMs, cancellationToken).ConfigureAwait(false)) throw Busy();

        // the wait for another program gives its thread back and stops when the caller gives up; whatever ends it, the lock of this process is let go of
        try
        {
            while (true)
            {
                FileStream? file = Once(root, out string? why, out bool taken);
                if (file is not null) return new Holder(KeyOf(root), here, file);
                if (!taken) throw NoFile(root, why);
                if (Environment.TickCount64 - from >= waitMs) throw Busy();
                await Task.Delay(15, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            here.Release();
            throw;
        }
    }

    private static Holder Finish(string root, SemaphoreSlim here, long from, int waitMs)
    {
        FileStream? file = Alone(root, from, waitMs, out string? why);
        if (file is not null) return new Holder(KeyOf(root), here, file);
        here.Release();
        throw why is null ? Busy() : NoFile(root, why);
    }

    /// <summary>
    /// Gets the folder in which the lock file cannot be made or opened, or null when it can (also when somebody else has the lock right now: that is busy, not
    /// broken). For who has to say that no checkpoints are being made, for as long as that holds.
    /// </summary>
    /// <param name="root">The project folder.</param>
    /// <returns>The folder of the lock file, or null.</returns>
    internal static string? CannotLockIn(string root)
    {
        if (HeldHere(root)) return null;
        SemaphoreSlim here = InProcess.GetOrAdd(KeyOf(root), _ => new SemaphoreSlim(1, 1));
        if (!here.Wait(0)) return null;
        try
        {
            using FileStream? file = Alone(root, Environment.TickCount64, 0, out string? why);
            return file is null && why is not null ? Path.GetDirectoryName(FileOf(root)) : null;
        }
        finally
        {
            here.Release();
        }
    }

    private static AmpleException Busy() =>
        new("AMP5204", "The history of this project is being changed or cleaned up right now. Nothing was changed. Try again when that is done.");

    private static AmpleException NoFile(string root, string? why) =>
        new("AMP5614", $"AMPLE cannot make its lock file in {Path.GetDirectoryName(FileOf(root))}, so the history was not changed. Check the rights of that folder. ({why})");

    // the lock file, alone; null when another process has it for longer than the wait (why is null) or when it cannot be made (why says so)
    private static FileStream? Alone(string root, long from, int waitMs, out string? why)
    {
        while (true)
        {
            FileStream? file = Once(root, out why, out bool taken);
            if (file is not null || !taken) return file;
            if (Environment.TickCount64 - from >= waitMs) return null;
            Thread.Sleep(5);
        }
    }

    // one try: the file; or null with taken when another process has it; or null with why when it cannot be made
    private static FileStream? Once(string root, out string? why, out bool taken)
    {
        string file = FileOf(root);
        why = null;
        taken = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            return Takes.LockFile.Open(file, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e) when (Takes.LockFile.HeldByAnother(e, file))
        {
            taken = true;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            why = e.Message;
            return null;
        }
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }

    /// <summary>The lock, held until it is disposed.</summary>
    internal sealed class Holder(string key, SemaphoreSlim here, FileStream file) : IDisposable
    {
        private int gone;
        private Holder? before;
        private bool marked;

        /// <summary>Gets the project it is the lock of.</summary>
        internal string Key => key;

        /// <summary>Gets whether it was let go of.</summary>
        internal bool Gone => Volatile.Read(ref gone) != 0;

        /// <summary>Says that this flow has the lock, until the result is disposed. Called in the method that awaits the work, so the mark reaches that work.</summary>
        /// <returns>Takes the mark away.</returns>
        internal IDisposable Mark()
        {
            Holder? was = Mine.Value;
            Mine.Value = this;
            return new Unmark(was);
        }

        // for code that is not async: the mark is set and taken away on the same flow
        internal void MarkForGood()
        {
            before = Mine.Value;
            Mine.Value = this;
            marked = true;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Interlocked.Exchange(ref gone, 1) != 0) return;
            if (marked) Mine.Value = before;
            file.Dispose();
            here.Release();
        }

        private sealed class Unmark(Holder? was) : IDisposable
        {
            public void Dispose() => Mine.Value = was;
        }
    }
}
