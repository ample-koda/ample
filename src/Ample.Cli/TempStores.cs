using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Cli;

/// <summary>
/// The temp folders of CLI builds (<c>ample-cache-*</c>, <c>ample-stage-*</c>): a claim file next to each that the running build holds open, a sweep
/// of the folders a killed build left behind, and a free-space check that counts the room the other running builds still need (plan/takebank step 2).
/// </summary>
internal static partial class TempStores
{
    /// <summary>A temp folder whose claim is not held and that has not changed for this long is left over from a build that was stopped.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(12);

    [GeneratedRegex(@"\Aample-(cache|stage)-[0-9a-f]{32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    /// <summary>The claim file of a temp folder.</summary>
    public static string ClaimOf(string folder) => folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".lock";

    /// <summary>
    /// Claims a temp folder for this process: its claim file is held open (others may read it, not delete it) and goes when the handle closes, also
    /// when the process is killed (Windows). The file holds the bytes the build reserved (<see cref="CheckSpace"/>).
    /// </summary>
    public static FileStream Claim(string folder) =>
        new(ClaimOf(folder), FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 64, FileOptions.DeleteOnClose);

    /// <summary>True while a process holds the claim file open.</summary>
    public static bool IsHeld(string claim)
    {
        try
        {
            using FileStream probe = new(claim, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Removes the temp folders of CLI builds that no process claims and that have not changed for <paramref name="staleAfter"/>. A link inside a folder
    /// (a stage links the song's folders) is removed as a link: nothing it points to is touched.
    /// </summary>
    /// <returns>The folders removed and their bytes.</returns>
    public static (int Folders, long Bytes) Sweep(string tempRoot, DateTime nowUtc, TimeSpan staleAfter)
    {
        int folders = 0;
        long bytes = 0;
        IEnumerable<string> found;
        try
        {
            found = Directory.EnumerateDirectories(tempRoot, "ample-*");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, 0);
        }

        foreach (string folder in found.ToList())
        {
            if (!Name().IsMatch(Path.GetFileName(folder))) continue;
            DirectoryInfo info = new(folder);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            string claim = ClaimOf(folder);
            if (IsHeld(claim) || nowUtc - info.LastWriteTimeUtc < staleAfter) continue;
            long size = SizeOf(folder);
            if (!RemoveWithoutFollowing(info)) continue;
            folders++;
            bytes += size;
            try { File.Delete(claim); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        return (folders, bytes);
    }

    /// <summary>The bytes of the files in a folder, links not followed.</summary>
    public static long SizeOf(string folder)
    {
        long total = 0;
        try
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                total += entry is FileInfo file ? file.Length : SizeOf(entry.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        return total;
    }

    private static bool RemoveWithoutFollowing(DirectoryInfo folder)
    {
        try
        {
            foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    // a link: remove the link itself, never what it points to
                    if (entry is DirectoryInfo) Directory.Delete(entry.FullName, false);
                    else File.Delete(entry.FullName);
                }
                else if (entry is DirectoryInfo sub)
                {
                    if (!RemoveWithoutFollowing(sub)) return false;
                }
                else
                {
                    entry.Attributes = FileAttributes.Normal;
                    entry.Delete();
                }
            }

            folder.Delete(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Refuses a build (AMP5497) when the drive of its store has less room than the build needs plus what the other running CLI builds in the same
    /// temp folder still need (their reservation minus what they have written). The check and the reservation are one step under a lock, so two
    /// builds that start at once count each other. A build that fits writes its own reservation into its claim.
    /// </summary>
    /// <param name="tempRoot">The temp folder the claims are in.</param>
    /// <param name="storeRoot">The folder the build writes its takes to.</param>
    /// <param name="needBytes">The estimate of what the build stores.</param>
    /// <param name="mine">The claim of this build's temp store, or null (a project or --cache store reserves nothing).</param>
    /// <param name="freeBytes">The free bytes of the drive of a folder (a seam for the tests).</param>
    public static void CheckSpace(string tempRoot, string storeRoot, long needBytes, FileStream? mine, Func<string, long> freeBytes)
    {
        ArgumentNullException.ThrowIfNull(freeBytes);
        using FileStream gate = Gate(tempRoot);
        long others = 0;
        string myClaim = mine is null ? string.Empty : Path.GetFullPath(mine.Name);
        bool sameDrive = string.Equals(Path.GetPathRoot(Path.GetFullPath(storeRoot)), Path.GetPathRoot(Path.GetFullPath(tempRoot)),
            StringComparison.OrdinalIgnoreCase);
        if (sameDrive)
        {
            foreach (string claim in Directory.EnumerateFiles(tempRoot, "ample-cache-*.lock"))
            {
                if (string.Equals(Path.GetFullPath(claim), myClaim, StringComparison.OrdinalIgnoreCase) || !IsHeld(claim)) continue;
                long reserved = ReadReservation(claim);
                if (reserved <= 0) continue;
                others += Math.Max(0, reserved - SizeOf(claim[..^".lock".Length]));
            }
        }

        // the free space is read after the others are counted: what another build reserved is then never missed nor counted twice
        long free = freeBytes(storeRoot);
        if (!StorageService.Fits(needBytes, free - others))
        {
            string room = others > 0 ? $"{Gb(free)} free, of which other running builds still need {Gb(others)}" : $"{Gb(free)} free";
            throw new AmpleException("AMP5497", $"Not enough disk space for this build: it stores about {Gb(needBytes)} of takes in {storeRoot}, "
                + $"and the drive has {room}. Free some space, wait for the other builds, or give --cache <folder> on a drive with room.");
        }

        if (mine is null) return;
        mine.SetLength(0);
        byte[] text = Encoding.ASCII.GetBytes(needBytes.ToString(CultureInfo.InvariantCulture));
        mine.Write(text);
        mine.Flush(true);
    }

    private static long ReadReservation(string claim)
    {
        try
        {
            using FileStream s = new(claim, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(s, Encoding.ASCII);
            return long.TryParse(reader.ReadToEnd().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long bytes) ? bytes : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    // one check at a time per temp folder; a gate held for more than 30 s (it is held for a moment) fails the build with the IOException
    private static FileStream Gate(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "ample-space.lock");
        DateTime until = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                Thread.Sleep(50);
            }
        }
    }

    private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
}
