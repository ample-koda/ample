using Ample.Storage.Disks;

namespace Ample.Core.Tests;

/// <summary>The person's writers per disk in <c>disks.json</c> (plan D step 7).</summary>
public sealed class DiskWritersTests
{
    private static DiskInfo Disk(string folder) => new(folder.Contains("Fast", StringComparison.Ordinal) ? "disk:1" : "disk:0", DiskKind.Ssd, true);

    [Fact]
    public void Counts_are_clamped_to_one_to_four_and_what_is_no_number_is_left_out()
    {
        DiskWriters w = DiskWriters.Parse("""{ "writers": { "default": 0, "disk:0": 9, "disk:1": 2.4, "disk:2": "3", "": 2 } }""");
        Assert.Equal(1, w.Default);
        Assert.Equal(4, w.Entries["disk:0"]);
        Assert.Equal(2, w.Entries["disk:1"]);
        Assert.False(w.Entries.ContainsKey("disk:2"));
        Assert.Equal(2, w.Entries.Count);
        Assert.Equal(DiskWriters.Standard, DiskWriters.Parse("not json"));
        Assert.Equal(DiskWriters.Standard, DiskWriters.Parse("[1]"));
    }

    [Fact]
    public void A_folder_entry_wins_for_what_is_under_it_and_gets_a_queue_of_its_own()
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ample-lanes"));
        string data = Path.Combine(root, "Data");
        DiskWriters w = DiskWriters.Standard.With("disk:1", 3).With(data, 2).With(Path.Combine(data, "Inner"), 4);
        Assert.Equal(("folder:" + data, 2), w.LaneOf(Path.Combine(data, "takes"), Disk));
        Assert.Equal(("folder:" + data, 2), w.LaneOf(data, Disk));
        Assert.Equal(("folder:" + Path.Combine(data, "Inner"), 4), w.LaneOf(Path.Combine(data, "Inner", "x"), Disk));
        Assert.Equal(("disk:0", 1), w.LaneOf(Path.Combine(root, "DataOther"), Disk));
        Assert.Equal(("disk:1", 3), w.LaneOf(Path.Combine(root, "Fast"), Disk));
        Assert.Equal(("disk:0", 2), w.With("default", 2).LaneOf(root, Disk));
    }

    [Fact]
    public void A_drive_root_entry_holds_every_folder_on_it()
    {
        string root = Path.GetPathRoot(Path.GetTempPath())!;
        DiskWriters w = DiskWriters.Standard.With(root, 3);
        Assert.Equal(3, w.LaneOf(Path.Combine(root, "a", "b"), Disk).Writers);
    }

    [Fact]
    public void The_settings_are_saved_and_read_back_and_an_entry_can_be_removed()
    {
        string home = Directory.CreateTempSubdirectory("ample-disks").FullName;
        try
        {
            Assert.Equal(DiskWriters.Standard, DiskWriters.Load(home));
            DiskWriters.Standard.With("disk:0", 2).With("default", 3).Save(home);
            DiskWriters read = DiskWriters.Load(home);
            Assert.Equal(3, read.Default);
            Assert.Equal(2, read.Entries["disk:0"]);
            read.With("disk:0", null).Save(home);
            Assert.Empty(DiskWriters.Load(home).Entries);
        }
        finally
        {
            Directory.Delete(home, true);
        }
    }
}
