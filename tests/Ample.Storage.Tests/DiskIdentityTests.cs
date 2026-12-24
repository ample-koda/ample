using Ample.Audio.IO;
using Ample.Storage.Disks;

namespace Ample.Core.Tests;

/// <summary>Which physical disk a folder is on (plan D step 7): Windows for real, Linux and macOS through captured text.</summary>
public sealed class DiskIdentityTests
{
    [WindowsFact("the volume calls are Windows only")]
    public void Two_folders_on_one_volume_have_one_key_and_it_names_the_disk()
    {
        string a = Directory.CreateTempSubdirectory("ample-disk-a").FullName;
        string b = Directory.CreateTempSubdirectory("ample-disk-b").FullName;
        try
        {
            DiskInfo first = DiskIdentity.Of(a);
            Assert.Equal(first, DiskIdentity.Of(Path.Combine(b, "not", "there", "yet")));
            Assert.StartsWith("disk:", first.Key, StringComparison.Ordinal);
            Assert.True(first.Sure);
        }
        finally
        {
            Directory.Delete(a, true);
            Directory.Delete(b, true);
        }
    }

    [SecondVolumeFact]
    public void A_junction_to_another_volume_has_the_key_of_that_volume()
    {
        (DriveInfo here, DriveInfo there, string target) = SecondVolumeFactAttribute.Find()!.Value;
        string folder = Directory.CreateTempSubdirectory("ample-disk-link").FullName;
        string link = Path.Combine(folder, "elsewhere");
        try
        {
            Assert.True(Junction.TryCreate(link, target), "the junction could not be made");
            Assert.Equal(DiskIdentity.Of(there.Name), DiskIdentity.Of(link));
            Assert.Equal(DiskIdentity.Of(here.Name), DiskIdentity.Of(folder));
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData(@"\\?\UNC\Nas\Music\takes", @"\\nas\music")]
    [InlineData(@"\\nas\music", @"\\nas\music")]
    [InlineData(@"\\?\C:\x", null)]
    [InlineData(@"\\.\Volume{1}\x", null)]
    [InlineData(@"\\nas", null)]
    public void A_path_on_a_share_is_keyed_by_the_share(string final, string? share)
    {
        Assert.Equal(share, DiskIdentity.NetworkShare(final));
    }

    private const string SdaLink = "../../devices/pci0000:00/0000:00:17.0/ata1/host0/target0:0:0/0:0:0:0/block/sda";
    private const string NvmeLink = "../../devices/pci0000:00/0000:00:1d.0/0000:3d:00.0/nvme/nvme0/nvme0n1";

    private static readonly Dictionary<string, string> Links = new(StringComparer.Ordinal)
    {
        ["/sys/dev/block/8:1"] = SdaLink + "/sda1",
        ["/sys/class/block/sda1"] = SdaLink + "/sda1",
        ["/sys/class/block/sda2"] = SdaLink + "/sda2",
        ["/sys/class/block/sdb1"] = "../../devices/pci0000:00/0000:00:17.0/ata2/host1/target1:0:0/1:0:0:0/block/sdb/sdb1",
        ["/sys/class/block/nvme0n1p1"] = NvmeLink + "/nvme0n1p1",
        ["/sys/class/block/nvme0n1p2"] = NvmeLink + "/nvme0n1p2",
        ["/sys/dev/block/253:0"] = "../../devices/virtual/block/dm-0",
        ["/sys/dev/block/259:2"] = NvmeLink + "/nvme0n1p2",
        ["/dev/mapper/vg-data"] = "../dm-0",
    };

    private const string MountInfo = """
        22 1 259:2 / / rw,relatime shared:1 - ext4 /dev/nvme0n1p2 rw
        29 22 8:1 / /mnt/old rw,relatime shared:2 - ext4 /dev/sda1 rw
        30 22 253:0 / /data rw,relatime shared:3 - xfs /dev/mapper/vg-data rw
        35 22 0:31 /@srv /srv rw,relatime shared:4 - btrfs /dev/nvme0n1p1 rw,space_cache
        40 22 0:40 / /tmp rw,nosuid shared:5 - tmpfs tmpfs rw
        50 22 0:50 / /mnt/nas rw,relatime shared:6 - nfs4 nas:/export rw
        51 22 0:51 / /mnt/my\040disk rw,relatime shared:7 - fuse.sshfs me@host:/x rw
        60 22 8:1 / /mnt/old/inner rw,relatime shared:8 - ext4 /dev/sda1 rw
        """;

    [Theory]
    [InlineData("/", "disk:nvme0n1", DiskKind.Ssd, true)]
    [InlineData("/mnt/old/a/b", "disk:sda", DiskKind.Hdd, true)]
    [InlineData("/mnt/olden", "disk:nvme0n1", DiskKind.Ssd, true)]
    [InlineData("/data/takes", "disk:nvme0n1+sda+sdb", DiskKind.Hdd, true)]
    [InlineData("/srv/music/ample", "disk:nvme0n1", DiskKind.Ssd, true)]
    [InlineData("/tmp/x", "mount:/tmp", DiskKind.Unknown, false)]
    [InlineData("/mnt/nas/songs", "net:nas:/export", DiskKind.Network, true)]
    [InlineData("/mnt/my disk/x", "net:me@host:/x", DiskKind.Network, true)]
    public void A_linux_folder_is_keyed_by_the_disks_under_its_mount(string path, string key, DiskKind kind, bool sure)
    {
        Assert.Equal(new DiskInfo(key, kind, sure), DiskIdentity.Linux(path, new FakeLinux()));
    }

    [Fact]
    public void A_linux_view_that_cannot_be_read_gives_an_unsure_key()
    {
        Assert.Equal(new DiskInfo("mount:/", DiskKind.Unknown, false), DiskIdentity.Linux("/x", new FakeLinux(noMounts: true)));
    }

    private const string MacMounts = """
        /dev/disk3s1s1 on / (apfs, sealed, local, read-only, journaled)
        /dev/disk3s5 on /System/Volumes/Data (apfs, local, journaled, nobrowse, protect)
        /dev/disk5s2 on /Volumes/Music Drive (hfs, local, nodev, nosuid, journaled)
        //me@nas/music on /Volumes/music (smbfs, nodev, nosuid, mounted by me)
        map -hosts on /System/Volumes/Data/net (autofs, automounted, nobrowse)
        """;

    [Theory]
    [InlineData("/Applications/x", "disk:disk3", DiskKind.Unknown)]
    [InlineData("/System/Volumes/Data/Applications/x", "disk:disk3", DiskKind.Unknown)]
    [InlineData("/Volumes/Music Drive/takes", "disk:disk5", DiskKind.Unknown)]
    [InlineData("/Volumes/music/a", "net://me@nas/music", DiskKind.Network)]
    [InlineData("/System/Volumes/Data/net/x", "mount:/System/Volumes/Data/net", DiskKind.Unknown)]
    public void A_mac_folder_is_keyed_by_the_whole_disk_of_its_mount(string path, string key, DiskKind kind)
    {
        DiskInfo found = DiskIdentity.Mac(path, MacMounts);
        Assert.Equal(key, found.Key);
        Assert.Equal(kind, found.Kind);
        Assert.Equal(kind == DiskKind.Network, found.Sure);
    }

    /// <summary>The files of a Linux machine with an NVMe system disk, an old SATA disk, LVM over three partitions, btrfs, tmpfs, NFS and sshfs.</summary>
    private sealed class FakeLinux(bool noMounts = false) : ILinuxView
    {
        private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
        {
            ["/sys/block/sda/queue/rotational"] = "1\n",
            ["/sys/block/sdb/queue/rotational"] = "0\n",
            ["/sys/block/nvme0n1/queue/rotational"] = "0\n",
        };

        private static readonly HashSet<string> Partitions = ["sda1", "sda2", "sdb1", "nvme0n1p1", "nvme0n1p2"];

        public string? Read(string path) => path == "/proc/self/mountinfo" ? (noMounts ? null : MountInfo) : Files.GetValueOrDefault(path);

        public string? Link(string path) => Links.GetValueOrDefault(path);

        public bool Exists(string path)
        {
            const string Prefix = "/sys/class/block/";
            if (!path.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            string[] parts = path[Prefix.Length..].Split('/');
            return parts.Length == 1 ? Partitions.Contains(parts[0]) || parts[0] is "sda" or "sdb" or "nvme0n1" or "dm-0"
                : parts[1] == "partition" && Partitions.Contains(parts[0]);
        }

        public IReadOnlyList<string> List(string folder) => folder == "/sys/block/dm-0/slaves" ? ["sda2", "sdb1", "nvme0n1p1"] : [];
    }
}
