using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// The right to use the earlier folder (<c>stairway</c> or <c>studio-app</c>), held by a Serendipity that could not take it over and works in it for this run: no other Serendipity moves or copies the folder while a
/// lease is held. A lease is a file of its own in <c>%LOCALAPPDATA%\ample\stairway-leases</c>, kept open without sharing and deleted when it is closed. It ends with <see cref="Dispose"/>, or when
/// the process ends or crashes (the system closes the file, and a file that stays behind can be opened, so it is no lease). There is no limit to the number of leases: every instance has its own
/// file. This is a file made for the purpose and held for the life of the instance; it is not a lock on a data file, which proves nothing (a Studio opens its files only for a moment).
/// </summary>
public sealed class FolderLease : IDisposable
{
    private readonly FileStream? stream;
    private readonly EventWaitHandle? marker;

    private FolderLease(FileStream stream) => this.stream = stream;

    private FolderLease(EventWaitHandle marker) => this.marker = marker;

    /// <summary>The folder of the lease files.</summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>The folder (not made).</returns>
    internal static string FolderOf(string localAppData) => Path.Combine(localAppData, "ample", "stairway-leases");

    /// <summary>
    /// The names of the marker that stands in for a lease file when no file can be made (a folder that cannot be written): a named object that exists as long as one instance holds it, so
    /// it also ends with a crash. The first name is for all Windows sessions of the person, the second for this session only (a restricted account may not make the first).
    /// </summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>The names, in the order they are tried.</returns>
    internal static string[] MarkerNames(string localAppData)
    {
        string key = StudioFolder.KeyOf(localAppData);
        return ["Global\\ample-stairway-lease-" + key, "Local\\ample-stairway-lease-" + key];
    }

    /// <summary>
    /// Makes a lease: a file of its own, or, when no file can be made, a named marker that other starts look for. Null only when neither can be made; the instance then works in the folder
    /// without protection (the notice says so).
    /// </summary>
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
            return AcquireMarker(localAppData);
        }
    }

    private static FolderLease? AcquireMarker(string localAppData)
    {
        foreach (string name in MarkerNames(localAppData))
        {
            try
            {
                return new FolderLease(new EventWaitHandle(false, EventResetMode.ManualReset, name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or ArgumentException)
            {
                // this name cannot be made (no rights, or another kind of object has it): the next one
            }
        }

        return null;
    }

    /// <summary>
    /// Whether any Serendipity holds a lease now. A lease file that cannot be opened is held (an open handle without sharing); one that can be opened was left behind by a process that ended, and is
    /// removed. A file that cannot be opened for another reason (no rights) counts as held: the earlier folder is then not moved.
    /// </summary>
    /// <param name="localAppData">The local application data folder.</param>
    /// <returns>True when another instance uses the earlier folder.</returns>
    internal static bool InUse(string localAppData)
    {
        bool held = MarkerHeld(localAppData);
        string folder = FolderOf(localAppData);
        if (!Directory.Exists(folder)) return held;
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

    // a marker that exists is held by a live instance (the system removes it when the last holder ends); one that cannot be looked at for lack of rights counts as held
    private static bool MarkerHeld(string localAppData)
    {
        foreach (string name in MarkerNames(localAppData))
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? probe))
                {
                    probe.Dispose();
                    return true;
                }
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
            catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException or ArgumentException)
            {
                // not a marker of ours that can be looked at: not held through this name
            }
        }

        return false;
    }

    /// <summary>Lets go of the earlier folder: another Serendipity may take it over now.</summary>
    public void Dispose()
    {
        stream?.Dispose();
        marker?.Dispose();
    }
}
