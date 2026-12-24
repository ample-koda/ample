using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Ample.Storage.Disks;

/// <summary>Windows: links resolved, then the volume, then the physical disk numbers of its extents and the seek penalty of each disk.</summary>
public static partial class DiskIdentity
{
    private const uint OpenExisting = 3;
    private const uint ShareAll = 7;
    private const uint BackupSemantics = 0x02000000;
    private const uint VolumeDiskExtents = 0x00560000;
    private const uint StorageQueryProperty = 0x002D1400;
    private const int SeekPenaltyProperty = 7;
    private const uint DriveRemote = 4;

    [SupportedOSPlatform("windows")]
    private static DiskInfo Windows(string folder)
    {
        string final = FinalPath(folder) ?? folder;
        if (NetworkShare(final) is { } share) return new DiskInfo(share, DiskKind.Network, true);
        string path = final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;

        char[] buffer = new char[1024];
        string volumePath = Native.GetVolumePathNameW(path, buffer, (uint)buffer.Length) ? Text(buffer) : Path.GetPathRoot(path) ?? path;
        if (Native.GetDriveTypeW(volumePath) == DriveRemote) return new DiskInfo("net:" + volumePath, DiskKind.Network, false);
        if (!Native.GetVolumeNameForVolumeMountPointW(volumePath, buffer, (uint)buffer.Length))
        {
            return new DiskInfo("volume:" + volumePath, DiskKind.Unknown, false);
        }

        string volume = Text(buffer);
        int[]? disks = DisksOf(@"\\.\" + volume.TrimEnd('\\')[4..]);
        if (disks is null) return new DiskInfo("volume:" + volume, DiskKind.Unknown, false);
        DiskKind[] kinds = [.. disks.Select(SeekKind)];
        DiskKind kind = kinds.Contains(DiskKind.Hdd) ? DiskKind.Hdd : kinds.All(k => k == DiskKind.Ssd) ? DiskKind.Ssd : DiskKind.Unknown;
        return new DiskInfo(KeyOf(disks.Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture))), kind, true);
    }

    /// <summary>The share of a final path that is on the network (<c>\\?\UNC\server\share\x</c> or <c>\\server\share\x</c>), as <c>\\server\share</c>.</summary>
    /// <param name="final">The path.</param>
    /// <returns>The share, or null when the path is not on a share.</returns>
    internal static string? NetworkShare(string final)
    {
        string rest;
        if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) rest = final[8..];
        else if (final.StartsWith(@"\\", StringComparison.Ordinal) && !final.StartsWith(@"\\?\", StringComparison.Ordinal)
            && !final.StartsWith(@"\\.\", StringComparison.Ordinal)) rest = final[2..];
        else return null;
        string[] parts = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length < 2 ? null : (@"\\" + parts[0] + @"\" + parts[1]).ToLowerInvariant();
    }

    /// <summary>The disk key of a set of disk names: <c>disk:</c> and the names sorted, joined with <c>+</c>.</summary>
    internal static string KeyOf(IEnumerable<string> disks) => "disk:" + string.Join("+", disks.Distinct().Order(StringComparer.Ordinal));

    [SupportedOSPlatform("windows")]
    private static string? FinalPath(string folder)
    {
        using SafeFileHandle handle = Native.CreateFileW(folder, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        char[] buffer = new char[1024];
        uint length = Native.GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        return length == 0 || length >= buffer.Length ? null : new string(buffer, 0, (int)length);
    }

    [SupportedOSPlatform("windows")]
    private static int[]? DisksOf(string device)
    {
        using SafeFileHandle handle = Native.CreateFileW(device, 0, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        byte[] output = new byte[8 + (24 * 64)];
        if (!Native.DeviceIoControl(handle, VolumeDiskExtents, null, 0, output, output.Length, out int returned, IntPtr.Zero) || returned < 8) return null;
        int count = BitConverter.ToInt32(output, 0);
        if (count <= 0 || 8 + (24 * count) > returned) return null;
        return [.. Enumerable.Range(0, count).Select(i => BitConverter.ToInt32(output, 8 + (24 * i))).Distinct().Order()];
    }

    [SupportedOSPlatform("windows")]
    private static DiskKind SeekKind(int disk)
    {
        using SafeFileHandle handle = Native.CreateFileW(@"\\.\PhysicalDrive" + disk.ToString(System.Globalization.CultureInfo.InvariantCulture), 0, ShareAll,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return DiskKind.Unknown;
        byte[] query = new byte[12];
        BitConverter.TryWriteBytes(query.AsSpan(0, 4), SeekPenaltyProperty);
        byte[] output = new byte[12];
        if (!Native.DeviceIoControl(handle, StorageQueryProperty, query, query.Length, output, output.Length, out int returned, IntPtr.Zero) || returned < 9)
        {
            return DiskKind.Unknown;
        }

        return output[8] != 0 ? DiskKind.Hdd : DiskKind.Ssd;
    }

    private static string Text(char[] buffer)
    {
        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    private static class Native
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] path, uint length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetVolumePathNameW(string file, [Out] char[] volume, uint length);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, [Out] char[] volume, uint length);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        internal static extern uint GetDriveTypeW(string root);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputLength, [Out] byte[] output, int outputLength,
            out int returned, IntPtr overlapped);
    }
}
