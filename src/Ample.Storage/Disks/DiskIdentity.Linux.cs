using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Ample.Storage.Disks;

/// <summary>What the Linux lookup reads: <c>/proc</c> and <c>/sys</c> through a seam, so a test can give it captured text.</summary>
internal interface ILinuxView
{
    /// <summary>The text of a file, or null when it cannot be read.</summary>
    string? Read(string path);

    /// <summary>The target of a link as it is written (often relative), or null when the path is no link.</summary>
    string? Link(string path);

    /// <summary>Whether a file or folder exists.</summary>
    bool Exists(string path);

    /// <summary>The names in a folder (none when it does not exist).</summary>
    IReadOnlyList<string> List(string folder);
}

/// <summary>Linux: the mount of the folder (<c>/proc/self/mountinfo</c>), its block device and the disks under it in <c>/sys</c>.</summary>
public static partial class DiskIdentity
{
    private static readonly HashSet<string> NetworkFileSystems = new(StringComparer.Ordinal)
    {
        "nfs", "nfs4", "cifs", "smb3", "smbfs", "ceph", "glusterfs", "afs", "9p", "fuse.sshfs", "davfs", "fuse.rclone",
    };

    /// <summary>The disk of a folder whose links are resolved, as the files of <paramref name="sys"/> say.</summary>
    /// <param name="realPath">The folder, absolute, links resolved.</param>
    /// <param name="sys">The files.</param>
    /// <returns>The disk.</returns>
    internal static DiskInfo Linux(string realPath, ILinuxView sys)
    {
        if (sys.Read("/proc/self/mountinfo") is not { } info || Mount(info, realPath) is not { } mount)
        {
            return new DiskInfo("mount:/", DiskKind.Unknown, false);
        }

        if (NetworkFileSystems.Contains(mount.Type)) return new DiskInfo("net:" + mount.Source, DiskKind.Network, true);
        string? name = null;
        if (!mount.Device.StartsWith("0:", StringComparison.Ordinal))
        {
            name = sys.Link("/sys/dev/block/" + mount.Device) is { } link ? LastPart(link) : null;
        }
        else if (mount.Source.StartsWith("/dev/", StringComparison.Ordinal))
        {
            // btrfs and the like give a device number of their own (major 0); the mount's source names the block device (a /dev/mapper name is a link)
            string source = sys.Link(mount.Source) is { } target ? LastPart(target) : LastPart(mount.Source);
            name = sys.Exists("/sys/class/block/" + source) ? source : null;
        }

        if (name is null) return new DiskInfo("mount:" + mount.Point, DiskKind.Unknown, false);
        List<string> leaves = [];
        Leaves(sys, DiskOf(sys, name), leaves, 0);
        if (leaves.Count == 0) return new DiskInfo("mount:" + mount.Point, DiskKind.Unknown, false);
        string[] rotational = [.. leaves.Select(l => sys.Read("/sys/block/" + l + "/queue/rotational")?.Trim() ?? string.Empty)];
        DiskKind kind = rotational.Contains("1") ? DiskKind.Hdd : rotational.All(r => r == "0") ? DiskKind.Ssd : DiskKind.Unknown;
        return new DiskInfo(KeyOf(leaves), kind, true);
    }

    /// <summary>The disk of a block device: the device itself, or its parent when it is a partition.</summary>
    private static string DiskOf(ILinuxView sys, string name)
    {
        if (!sys.Exists("/sys/class/block/" + name + "/partition")) return name;
        string? link = sys.Link("/sys/class/block/" + name);
        string[] parts = link?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        return parts.Length >= 2 ? parts[^2] : name;
    }

    /// <summary>The physical disks under a device: itself, or the leaves under <c>slaves/</c> for LVM, LUKS and RAID.</summary>
    private static void Leaves(ILinuxView sys, string disk, List<string> leaves, int depth)
    {
        IReadOnlyList<string> slaves = depth < 8 ? sys.List("/sys/block/" + disk + "/slaves") : [];
        if (slaves.Count == 0)
        {
            if (!leaves.Contains(disk)) leaves.Add(disk);
            return;
        }

        foreach (string slave in slaves) Leaves(sys, DiskOf(sys, slave), leaves, depth + 1);
    }

    private static string LastPart(string path) => path.TrimEnd('/').Split('/')[^1];

    /// <summary>A line of <c>mountinfo</c>: the device number, the mount point, the file system and its source.</summary>
    internal sealed record MountLine(string Device, string Point, string Type, string Source);

    /// <summary>The mount a path is on: the longest mount point that holds it (the last one listed wins: it is mounted over the others).</summary>
    /// <param name="mountInfo">The text of <c>/proc/self/mountinfo</c>.</param>
    /// <param name="path">The path, absolute.</param>
    /// <returns>The mount, or null when no line can be read.</returns>
    internal static MountLine? Mount(string mountInfo, string path)
    {
        MountLine? best = null;
        foreach (string line in mountInfo.Split('\n'))
        {
            string[] f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int dash = Array.IndexOf(f, "-");
            if (f.Length < 7 || dash < 6 || dash + 2 >= f.Length) continue;
            MountLine m = new(f[2], Unescape(f[4]), f[dash + 1], Unescape(f[dash + 2]));
            bool holds = m.Point == "/" || path == m.Point || path.StartsWith(m.Point + "/", StringComparison.Ordinal);
            if (holds && (best is null || m.Point.Length >= best.Point.Length)) best = m;
        }

        return best;
    }

    /// <summary>A field of <c>mountinfo</c> with its octal escapes (<c>\040</c> for a space) read back.</summary>
    private static string Unescape(string field)
    {
        if (!field.Contains('\\', StringComparison.Ordinal)) return field;
        StringBuilder text = new();
        for (int i = 0; i < field.Length; i++)
        {
            if (field[i] == '\\' && i + 3 < field.Length && int.TryParse(field.AsSpan(i + 1, 3), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                text.Append((char)Convert.ToInt32(field.Substring(i + 1, 3), 8));
                i += 3;
            }
            else
            {
                text.Append(field[i]);
            }
        }

        return text.ToString();
    }

    /// <summary>The path with its links resolved (<c>realpath</c>), or the full path when that fails.</summary>
    private static string RealPath(string path)
    {
        IntPtr resolved = Unix.realpath(Encoding.UTF8.GetBytes(path + "\0"), IntPtr.Zero);
        if (resolved == IntPtr.Zero) return path;
        try
        {
            return Marshal.PtrToStringUTF8(resolved) ?? path;
        }
        finally
        {
            Unix.free(resolved);
        }
    }

    private static class Unix
    {
        [DllImport("libc", SetLastError = true)]
        internal static extern IntPtr realpath(byte[] path, IntPtr resolved);

        [DllImport("libc")]
        internal static extern void free(IntPtr pointer);
    }

    /// <summary>The real files of <c>/proc</c> and <c>/sys</c>.</summary>
    private sealed class LinuxView : ILinuxView
    {
        internal static readonly LinuxView Real = new();

        public string? Read(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public string? Link(string path)
        {
            try
            {
                return new FileInfo(path).LinkTarget;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        public IReadOnlyList<string> List(string folder)
        {
            try
            {
                return Directory.Exists(folder) ? [.. Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>()] : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }
}
