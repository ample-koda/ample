using System.Collections.Concurrent;

namespace Ample.Storage.Disks;

/// <summary>What kind of drive a folder is on, as far as the system says.</summary>
public enum DiskKind
{
    /// <summary>Not known.</summary>
    Unknown,

    /// <summary>A spinning disk (it has a seek penalty).</summary>
    Hdd,

    /// <summary>A solid-state disk (no seek penalty).</summary>
    Ssd,

    /// <summary>A network share.</summary>
    Network,
}

/// <summary>The physical disk (or disks) a folder is on.</summary>
/// <param name="Key">The disk key: <c>disk:0</c>, <c>disk:0+1</c> for a volume over two disks, <c>\\server\share</c>, or a volume or mount key when the disk is not known.</param>
/// <param name="Kind">The kind of drive.</param>
/// <param name="Sure">Whether the key names the physical disk; false when it names a volume or a mount (two such keys may be one disk).</param>
public sealed record DiskInfo(string Key, DiskKind Kind, bool Sure);

/// <summary>
/// Finds the physical disk a folder is on (plan D step 7), so takes are written by one writer per disk. It never throws: a call that fails gives a key by
/// volume or mount with <see cref="DiskInfo.Sure"/> false. The key is kept per folder for the process; it never enters an id or a plan.
/// </summary>
public static partial class DiskIdentity
{
    private static readonly ConcurrentDictionary<string, DiskInfo> Known = new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    /// <summary>The disk of a folder (or of the nearest folder above it that exists).</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The disk.</returns>
    public static DiskInfo Of(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        string full;
        try
        {
            full = Path.GetFullPath(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new DiskInfo("path:" + folder, DiskKind.Unknown, false);
        }

        return Known.GetOrAdd(full, Find);
    }

    private static DiskInfo Find(string full)
    {
        string existing = Existing(full);
        try
        {
            if (OperatingSystem.IsWindows()) return Windows(existing);
            if (OperatingSystem.IsLinux()) return Linux(RealPath(existing), LinuxView.Real);
            if (OperatingSystem.IsMacOS()) return Mac(RealPath(existing), MacMounts());
        }
#pragma warning disable CA1031 // a disk that cannot be identified must never fail a build: it is written by a writer of its own
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        return new DiskInfo("volume:" + (Path.GetPathRoot(existing) ?? existing), DiskKind.Unknown, false);
    }

    /// <summary>The folder itself when it exists, else the nearest folder above it that does.</summary>
    private static string Existing(string full)
    {
        string? at = full;
        while (at is not null && !Directory.Exists(at)) at = Path.GetDirectoryName(at);
        return at ?? full;
    }
}
