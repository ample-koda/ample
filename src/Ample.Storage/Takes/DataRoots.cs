using System.Collections.Concurrent;

namespace Ample.Storage.Takes;

/// <summary>An extra folder for take data (plan D step 8): room on another disk, used next to the project's own take folder.</summary>
/// <param name="Path">The folder, a full path.</param>
/// <param name="CapGb">The most take data it may hold, in GB; 0 for no cap (only the free space of its disk).</param>
public sealed record DataRoot(string Path, double CapGb);

/// <summary>Where new take data goes when there is more than one take folder (plan D step 8).</summary>
public static class DataRoots
{
    /// <summary>The free space a disk keeps: a take folder whose disk has less gets no new data.</summary>
    public const long FreeFloorBytes = 2L * 1024 * 1024 * 1024;

    private static readonly ConcurrentDictionary<string, (long Bytes, DateTime At)> Used = new(StringComparer.OrdinalIgnoreCase);

    private static readonly TimeSpan Recount = TimeSpan.FromMinutes(5);

    /// <summary>A take folder as the choice sees it.</summary>
    /// <param name="Folder">The folder.</param>
    /// <param name="Room">Whether it may take new data (it exists, its disk has room, it is under its cap).</param>
    /// <param name="Waiting">The writes running or waiting on its disk.</param>
    public readonly record struct Candidate(string Folder, bool Room, int Waiting);

    /// <summary>
    /// The folder new data goes to: of the folders with room, the one whose disk has the fewest writes running or waiting; on a tie the first in
    /// order. The first folder (the project's own) when none has room. The choice is a matter of speed only: it never enters an id.
    /// </summary>
    /// <param name="candidates">The folders, the project's own first.</param>
    /// <returns>The folder.</returns>
    public static string Pick(IReadOnlyList<Candidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        Candidate? best = null;
        foreach (Candidate c in candidates)
        {
            if (c.Room && (best is null || c.Waiting < best.Value.Waiting)) best = c;
        }

        return (best ?? candidates[0]).Folder;
    }

    /// <summary>Whether an extra folder may take new data: it exists, its disk keeps <see cref="FreeFloorBytes"/> free and it is under its cap.</summary>
    /// <param name="root">The folder.</param>
    /// <returns>True when it has room.</returns>
    public static bool HasRoom(DataRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);
        try
        {
            if (!Directory.Exists(root.Path)) return false;
            if (FreeBytes(root.Path) is { } free && free < FreeFloorBytes) return false;
            return root.CapGb <= 0 || UsedBytes(root.Path) < root.CapGb * 1024 * 1024 * 1024;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The free space of the disk of a folder, or null when it cannot be read.</summary>
    public static long? FreeBytes(string folder)
    {
        try
        {
            return new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(folder)) ?? folder).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The bytes of take data in a folder: counted at most every 5 minutes, with what this process wrote there since added.</summary>
    public static long UsedBytes(string folder)
    {
        string key = System.IO.Path.GetFullPath(folder);
        if (Used.TryGetValue(key, out var known) && DateTime.UtcNow - known.At < Recount) return known.Bytes;
        long bytes = 0;
        foreach (string file in Directory.EnumerateFiles(key, "*", SearchOption.AllDirectories)) bytes += new FileInfo(file).Length;
        Used[key] = (bytes, DateTime.UtcNow);
        return bytes;
    }

    /// <summary>
    /// The folder of one project inside an extra take folder: <c>&lt;extra&gt;/&lt;project folder name&gt;-&lt;12 hex of its full path&gt;</c>. Several projects can share one
    /// extra folder, and the clean-up of one never sees the data of another. A project that is moved to another folder gets a new one (its old data there
    /// is no longer read; what is missing renders again).
    /// </summary>
    /// <param name="extra">The extra folder.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string FolderOf(DataRoot extra, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(extra);
        string full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(projectRoot));
        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(OperatingSystem.IsLinux() ? full : full.ToUpperInvariant()));
        string name = new([.. System.IO.Path.GetFileName(full).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').Take(40)]);
        return System.IO.Path.Combine(extra.Path, (name.Length > 0 ? name : "project") + "-" + Convert.ToHexStringLower(hash)[..12]);
    }

    /// <summary>Notes bytes written into a folder since it was counted.</summary>
    internal static void Wrote(string folder, long bytes)
    {
        string key = System.IO.Path.GetFullPath(folder);
        Used.AddOrUpdate(key, _ => (bytes, DateTime.MinValue), (_, v) => (v.Bytes + bytes, v.At));
    }
}
