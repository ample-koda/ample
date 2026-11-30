using System.IO;

namespace Ample.Stairway;

/// <summary>
/// The right to use the earlier folder (<c>studio-app</c>), held by a Stairway that could not take it over and works in it for this run: no other Stairway moves or copies the folder while a
/// lease is held. A lease is a file of its own in <c>%LOCALAPPDATA%\ample\stairway-leases</c>, kept open without sharing and deleted when it is closed. It ends with <see cref="Dispose"/>, or when
/// the process ends or crashes (the system closes the file, and a file that stays behind can be opened, so it is no lease). There is no limit to the number of leases: every instance has its own
/// file. This is a file made for the purpose and held for the life of the instance; it is not a lock on a data file, which proves nothing (a Studio opens its files only for a moment).
/// </summary>
public sealed class FolderLease : IDisposable
{
    private readonly FileStream stream;

    private FolderLease(FileStream stream) => this.stream = stream;

    /// <summary>The folder of the lease files.</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>The folder (not made).</returns>
    internal static string FolderOf(string localAppData) => Path.Combine(localAppData, "ample", "stairway-leases");

    /// <summary>Makes a lease; null when the file cannot be made (the instance then works in the folder without protection and the notice says so).</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>The lease.</returns>
    internal static FolderLease? Acquire(string localAppData)
    {
        try
        {
            string folder = FolderOf(localAppData);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".lease");
            return new FolderLease(new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether any Stairway holds a lease now. A lease file that cannot be opened is held (an open handle without sharing); one that can be opened was left behind by a process that ended, and is
    /// removed. A file that cannot be opened for another reason (no rights) counts as held: the earlier folder is then not moved.
    /// </summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>True when another instance uses the earlier folder.</returns>
    internal static bool InUse(string localAppData)
    {
        string folder = FolderOf(localAppData);
        if (!Directory.Exists(folder)) return false;
        bool held = false;
        foreach (string path in Directory.EnumerateFiles(folder, "*.lease"))
        {
            try
            {
                using FileStream probe = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);   // free: left behind, and gone when closed
            }
            catch (FileNotFoundException)
            {
                // closed and deleted by its holder between the listing and now
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                held = true;
            }
        }

        return held;
    }

    /// <summary>Lets go of the earlier folder: another Stairway may take it over now.</summary>
    public void Dispose() => stream.Dispose();
}
