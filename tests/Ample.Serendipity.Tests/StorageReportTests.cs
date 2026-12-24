using System.IO;
using System.Text.RegularExpressions;
using Ample.Storage.Disks;
using Ample.Storage.Takes;
namespace Ample.Serendipity.Tests;

/// <summary>M5: the lines of the storage window.</summary>
public sealed class StorageReportTests
{
    private static StorageOverview Overview(bool over = false, bool low = false) =>
        new(5_000_000, 12, 3_000_000, 2_000_000, 100, 200, 300, 10_000_000_000, 100_000_000_000, 1.5, over, low, [], [], 0, "data");

    private static StorageCleanPlan Plan(int takes, long bytes) =>
        new([.. Enumerable.Range(0, takes).Select(i => "t" + i)], [], bytes, [new StorageLine("superseded", takes, bytes)], [], 0, 0, 0, [], 0, "fp");

    [Fact]
    public void The_lines_say_what_is_used_protected_and_reclaimable()
    {
        IReadOnlyList<string> lines = StorageReport.Lines(Overview(), Plan(2, 1_000_000));
        Assert.Contains(lines, l => l.StartsWith("Takes: 12", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("Protected", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("Could be given back", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("would remove 2 take(s)", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("superseded: 2 take(s)", StringComparison.Ordinal));
    }

    [Fact]
    public void An_empty_plan_says_it_removes_nothing_and_the_warnings_show()
    {
        IReadOnlyList<string> lines = StorageReport.Lines(Overview(over: true, low: true), Plan(0, 0));
        Assert.Contains("A clean-up would remove nothing.", lines);
        Assert.Contains(lines, l => l.Contains("soft limit", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith("(low)", StringComparison.Ordinal));
    }

    [Fact]
    public void The_summary_rows_hold_the_numbers_and_the_free_space_names_the_drive_of_the_data()
    {
        StorageOverview o = Overview() with { DataFolder = "F:\\takes\\data" };
        IReadOnlyList<StorageRow> rows = StorageReport.Rows(o, Plan(2, 1_000_000));
        Assert.Equal("12", rows.Single(r => r.Label == "Takes").Value);
        Assert.Contains(rows, r => r.Label == "Free on F:" && r.Value.Contains(" of ", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Indent && r.Label.StartsWith("superseded", StringComparison.Ordinal));
        Assert.Equal("nothing", StorageReport.Rows(o, Plan(0, 0)).Single(r => r.Label == "A clean-up frees").Value);
        Assert.Equal(2, StorageReport.Warnings(Overview(over: true, low: true)).Count);
        Assert.Empty(StorageReport.Warnings(Overview()));
    }

    [Fact]
    public void The_clean_up_dialog_sums_to_what_the_header_says_it_frees()
    {
        StorageCleanPlan plan = new(["a", "b"], [], 5_000, [new StorageLine("superseded", 1, 3_000), new StorageLine("missing", 1, 2_000)], [], 0, 0, 0, ["tmp1"], 700, "fp");
        DryRunPlan dry = DryRunPlan.ForProjectClean(plan);
        Assert.Equal(plan.Bytes + plan.TempBytes, dry.Bytes);
    }

    [Theory]
    [InlineData("ListView")]
    [InlineData("ListViewItem")]
    [InlineData("GridViewColumnHeader")]
    [InlineData("DataGrid")]
    [InlineData("DataGridColumnHeader")]
    [InlineData("DataGridRow")]
    [InlineData("DataGridCell")]
    public void A_table_style_takes_every_brush_from_the_theme_by_dynamic_resource(string target)
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "src", "Ample.Serendipity", "App.xaml"))) dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException("App.xaml");
        string xaml = File.ReadAllText(Path.Combine(dir, "src", "Ample.Serendipity", "App.xaml"));
        Match style = Regex.Match(xaml, "<Style TargetType=\"" + target + "\">.*?\n    </Style>", RegexOptions.Singleline);
        Assert.True(style.Success, target + " has a style in App.xaml");
        MatchCollection brushes = Regex.Matches(style.Value, "Property=\"(Background|Foreground|BorderBrush|[A-Za-z]*GridLinesBrush|RowBackground)\" Value=\"([^\"]*)\"");
        Assert.NotEmpty(brushes);
        foreach (Match m in brushes) Assert.StartsWith("{DynamicResource ", m.Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("StaticResource Back", style.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void The_table_per_block_sums_takes_and_puts_the_biggest_first()
    {
        DateTimeOffset t = DateTimeOffset.UnixEpoch;
        StorageTake[] takes =
        [
            new("a", "kick", 100, true, "current", t),
            new("b", "kick", 50, false, "superseded", t),
            new("c", "pad", 400, false, "orphan", t),
            new("d", "", 10, false, "orphan", t),
            new("e", "bass", 150, false, "orphan", t),
        ];
        IReadOnlyList<StorageBlockRow> rows = StorageReport.ByBlock(takes);
        Assert.Equal(["pad", "bass", "kick", "(no block)"], rows.Select(r => r.Block));
        StorageBlockRow kick = rows.Single(r => r.Block == "kick");
        Assert.Equal(2, kick.Takes);
        Assert.Equal(150, kick.Bytes);
        Assert.Equal(100, kick.ProtectedBytes);
        Assert.Equal(50, kick.Reclaimable);
        Assert.Empty(StorageReport.ByBlock([]));
    }

    [Fact]
    public void Take_data_moves_only_to_a_whole_path_outside_the_project_or_back_into_it()
    {
        string root = Path.Combine(Path.GetTempPath(), "proj");
        Assert.Null(StorageReport.MoveTargetError(root, null));
        Assert.Null(StorageReport.MoveTargetError(root, ""));
        Assert.Null(StorageReport.MoveTargetError(root, Path.Combine(Path.GetTempPath(), "elsewhere")));
        Assert.Null(StorageReport.MoveTargetError(root, Path.Combine(Path.GetTempPath(), "proj-data")));
        Assert.NotNull(StorageReport.MoveTargetError(root, "relative"));
        Assert.NotNull(StorageReport.MoveTargetError(root, root));
        Assert.NotNull(StorageReport.MoveTargetError(root, Path.Combine(root, "data")));
        Assert.NotNull(StorageReport.MoveTargetError(root, Path.Combine(root, "x", "..", "data")));
    }

    [Fact]
    public void The_disk_line_names_the_disk_and_its_kind_or_the_folder_entry_that_holds_the_take_folder()
    {
        string data = Path.Combine(Path.GetTempPath(), "ample-line", "data");
        static DiskInfo Sure(string _) => new("disk:3", DiskKind.Ssd, true);
        static DiskInfo Unsure(string _) => new("volume:X", DiskKind.Unknown, false);
        Assert.Equal(("disk:3, SSD", "disk:3", 1), StorageReport.DiskLine(data, DiskWriters.Standard, Sure));
        Assert.Equal(("disk:3, SSD", "disk:3", 2), StorageReport.DiskLine(data, DiskWriters.Standard.With("disk:3", 2), Sure));
        Assert.Equal(("volume:X, kind unknown, may share a disk", "volume:X", 1), StorageReport.DiskLine(data, DiskWriters.Standard, Unsure));
        string parent = Path.GetDirectoryName(data)!;
        Assert.Equal(("set for " + parent, parent, 3), StorageReport.DiskLine(data, DiskWriters.Standard.With(parent, 3), Sure));
    }

    [Fact]
    public void The_extra_folders_line_names_each_folder_with_its_cap_or_that_it_is_not_reachable()
    {
        Assert.Null(StorageReport.ExtraRootsLine([]));
        string line = StorageReport.ExtraRootsLine([new DataRoot("D:\\cache", 50), new DataRoot("E:\\more", 0), new DataRoot("F:\\gone", 5)], p => !p.StartsWith('F'))!;
        Assert.Equal("Extra take folders: D:\\cache (cap 50 GB), E:\\more, F:\\gone (not reachable)", line);
    }
}
