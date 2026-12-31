namespace Ample.Storage.Takes;

/// <summary>
/// Who uses the takes of a project, for every engine and every program at once: a build holds them shared while it runs, and a clean-up that removes takes in
/// use (Clear the takes of a song) has them alone. It is an open lock file, <c>.ample/locks/takes-in-use.lock</c>, as the lock files of the data are: the
/// operating system lets go of it when a program ends, also a killed one. The gate inside one engine stays; this one follows the project.
/// <para>
/// Order: a build takes it before anything else of the storage, and a clean-up before its plan; nothing waits for it while it holds the lock of the history or a
/// lock file of the data.
/// </para>
/// </summary>
public static class TakeUse
{
    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }

    internal static string FileOf(string projectRoot) => Path.Combine(projectRoot, ".ample", "locks", "takes-in-use.lock");

    /// <summary>Holds the takes as a user of them (a build). Many can at once.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>Dispose it when done; null while takes in use are being removed: wait and ask again.</returns>
    public static IDisposable? TryShare(string projectRoot) => Open(projectRoot, alone: false);

    /// <summary>Has the takes alone, to remove some that are in use.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>Dispose it when done; null while anybody uses the takes, or where the lock file cannot be made.</returns>
    public static IDisposable? TryAlone(string projectRoot) => Open(projectRoot, alone: true);

    private static IDisposable? Open(string projectRoot, bool alone)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        string file = FileOf(projectRoot);
        for (int tries = 1; ; tries++)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                return alone ? LockFile.Open(file, FileAccess.ReadWrite, FileShare.None) : LockFile.Open(file, FileAccess.Read, FileShare.Read);
            }
            catch (IOException ex) when (LockFile.HeldByAnother(ex, file))
            {
                return null;   // the other side has it
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // A reason that passes (a scanner, a file that is being deleted) is asked a few times, or a build would go on without a hold for it.
                // Then: the lock file cannot be made or opened at all (a project that cannot be written, a file where the folder belongs, a path too long).
                // Nobody can have the takes alone there, so a build goes on and a removal of takes in use does not
                if (tries < 4)
                {
                    Thread.Sleep(25 * tries);
                    continue;
                }

                return alone ? null : new Nothing();
            }
        }
    }
}
