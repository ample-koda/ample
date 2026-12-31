namespace Ample.Storage.Takes;

/// <summary>
/// How AMPLE opens its lock files (<see cref="DataHolds"/>, <see cref="History.HistoryLock"/>). A lock file holds nothing, but who can open it can hold the lock
/// and stop every write that waits for it, so it is made for this account only (mode 600 where files have a mode), like the other files of <c>.ample</c> that have
/// one.
/// </summary>
internal static class LockFile
{
    /// <summary>Opens the lock file, and makes it when it is not there.</summary>
    /// <param name="file">The lock file.</param>
    /// <param name="access">Read to share it, read and write to have it alone.</param>
    /// <param name="share">Read to share it, none to have it alone.</param>
    /// <returns>The open file; the lock is held until it is disposed.</returns>
    internal static FileStream Open(string file, FileAccess access, FileShare share)
    {
        FileStreamOptions options = new() { Mode = FileMode.OpenOrCreate, Access = access, Share = share, BufferSize = 1 };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(file, options);
    }

    /// <summary>
    /// Whether an open of a lock file failed because another has it, and for nothing else: who waits on any other reason waits for nobody and names the wrong
    /// reason. One place for every lock file. Windows says it with its own error (32 a sharing violation, 33 a lock violation). Elsewhere the runtime takes an
    /// advisory lock at every open, and a refusal carries no code that is the same on Linux and macOS: an open of a lock file that is there, by its owner,
    /// fails for the lock (no right to it is another exception; a missing folder, or a file in its place, leaves no file).
    /// </summary>
    /// <param name="failure">The error of the open.</param>
    /// <param name="file">The lock file.</param>
    /// <returns>True when another has it.</returns>
    internal static bool HeldByAnother(IOException failure, string file) =>
        OperatingSystem.IsWindows() ? (failure.HResult & 0xFFFF) is 32 or 33 : File.Exists(file);
}
