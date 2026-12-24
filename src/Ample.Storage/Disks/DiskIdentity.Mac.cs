using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Ample.Storage.Disks;

/// <summary>
/// macOS: the mount of the folder from the output of <c>/sbin/mount</c> (started once, as a program with no shell), keyed by the whole disk of its source
/// (<c>/dev/disk3s1s1</c> gives <c>disk3</c>). For APFS that is the container, not the physical store, so the key is not sure: two containers on one disk get
/// two writers. Not tested on a real Mac.
/// </summary>
public static partial class DiskIdentity
{
    private static readonly HashSet<string> MacNetwork = new(StringComparer.Ordinal) { "nfs", "smbfs", "afpfs", "webdav", "cifs" };

    private static readonly Lazy<string> MountOutput = new(ReadMounts);

    private static string MacMounts() => MountOutput.Value;

    private static string ReadMounts()
    {
        if (!File.Exists("/sbin/mount")) return string.Empty;
        ProcessStartInfo start = new("/sbin/mount") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        using Process? process = Process.Start(start);
        if (process is null) return string.Empty;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(5000);
        return output;
    }

    /// <summary>The disk of a folder whose links are resolved, from the output of <c>mount</c>.</summary>
    /// <param name="realPath">The folder, absolute, links resolved.</param>
    /// <param name="mounts">The output of <c>/sbin/mount</c>: lines such as <c>/dev/disk3s1s1 on / (apfs, sealed, local)</c>.</param>
    /// <returns>The disk.</returns>
    internal static DiskInfo Mac(string realPath, string mounts)
    {
        (string Source, string Point, string Type)? best = null;
        foreach (string line in mounts.Split('\n'))
        {
            Match m = MacMountLine().Match(line.TrimEnd('\r'));
            if (!m.Success) continue;
            string point = m.Groups["point"].Value;
            bool holds = point == "/" || realPath == point || realPath.StartsWith(point + "/", StringComparison.Ordinal);
            if (holds && (best is null || point.Length >= best.Value.Point.Length)) best = (m.Groups["source"].Value, point, m.Groups["type"].Value);
        }

        if (best is not { } mount) return new DiskInfo("mount:/", DiskKind.Unknown, false);
        if (MacNetwork.Contains(mount.Type)) return new DiskInfo("net:" + mount.Source, DiskKind.Network, true);
        Match disk = MacWholeDisk().Match(mount.Source);
        return disk.Success
            ? new DiskInfo("disk:" + disk.Groups[1].Value, DiskKind.Unknown, false)
            : new DiskInfo("mount:" + mount.Point, DiskKind.Unknown, false);
    }

    [GeneratedRegex(@"^(?<source>.+?) on (?<point>/.*) \((?<type>[^,)]+)")]
    private static partial Regex MacMountLine();

    [GeneratedRegex(@"^/dev/(disk\d+)")]
    private static partial Regex MacWholeDisk();
}
