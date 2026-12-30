using Ample.Core.Abstractions;
using Ample.Storage.History;
using Ample.Storage.Takes;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>A checkpoint knows the samples it was made with: what is gone or another file later is said, and the samples themselves are not copied.</summary>
[Trait("Category", "History")]
public sealed class HistorySamplesTests
{
    private const string Song = "audio a at 1 for 2 {\n  file samples/kick.wav   # not samples/other.wav\n}\n";

    [Fact]
    public async Task A_sample_that_is_gone_or_another_file_is_named_and_one_that_no_text_names_is_not()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Sample(r, "samples/kick.wav", 10);
        Sample(r, "samples/other.wav", 10);
        r.Write("song.amplet", Song);
        string made = (await r.History.CheckpointAsync("with a kick"))!.NodeId;
        Assert.Empty(r.History.SampleChanges(made)!);

        Sample(r, "samples/other.wav", 20);
        Assert.Empty(r.History.SampleChanges(made)!);
        Sample(r, "samples/kick.wav", 20);
        Assert.Equal([new FileChange("samples/kick.wav", "changed")], r.History.SampleChanges(made));
        File.Delete(Path.Combine(r.Root, "samples", "kick.wav"));
        Assert.Equal([new FileChange("samples/kick.wav", "removed")], r.History.SampleChanges("line:garage"));
        Assert.Empty(r.History.SampleChanges("line:studio")!);   // the first revision names no sample
    }

    [Fact]
    public async Task A_folder_a_map_and_a_component_bring_their_samples_along()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        foreach (string path in (string[])["kits/own/kick.wav", "maps/a/low.wav", "loops/bass.wav"]) Sample(r, path, 10);
        r.Write("maps/a.sfz", "<control> default_path=a/\n<region> sample=low.wav key=36\n<region> sample=gone.wav key=37\n");
        r.Write("components/part.amplec", "audio b {\n  file loops/bass.wav\n}\n");
        r.Write("song.amplet", "import part\ndrums d {\n  kit kits/own\n}\ninstrument i {\n  set maps/a.sfz\n}\n");
        string made = (await r.History.CheckpointAsync("all kinds"))!.NodeId;
        foreach (string path in (string[])["kits/own/kick.wav", "maps/a/low.wav", "maps/a.sfz", "loops/bass.wav"]) File.Delete(Path.Combine(r.Root, path));
        Assert.Equal(["kits/own/kick.wav", "loops/bass.wav", "maps/a.sfz", "maps/a/low.wav"], r.History.SampleChanges(made)!.Select(c => c.Path));
    }

    [Fact]
    public async Task A_promote_takes_over_what_the_checkpoint_knew_and_not_what_is_on_the_disk()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Sample(r, "samples/kick.wav", 10);
        r.Write("song.amplet", Song);
        await r.History.CheckpointAsync("with a kick");
        Sample(r, "samples/kick.wav", 20);
        await r.History.PromoteAsync();
        Assert.Equal([new FileChange("samples/kick.wav", "changed")], r.History.SampleChanges("line:studio"));
    }

    [Fact]
    public async Task A_sample_that_is_gone_stays_known_in_later_checkpoints_and_after_a_restore()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Sample(r, "samples/kick.wav", 10);
        r.Write("song.amplet", Song);
        string made = (await r.History.CheckpointAsync("with a kick"))!.NodeId;
        File.Delete(Path.Combine(r.Root, "samples", "kick.wav"));
        r.Write("song.amplet", Song + "# more\n");
        await r.History.CheckpointAsync("still names it");
        Assert.Equal([new FileChange("samples/kick.wav", "removed")], r.History.SampleChanges("line:garage"));
        r.Write("song.amplet", "two");
        await r.History.CheckpointAsync("names it no more");
        Assert.Empty(r.History.SampleChanges("line:garage")!);
        Assert.NotNull(await r.History.RestoreRevisionAsync(made));
        Assert.Equal([new FileChange("samples/kick.wav", "removed")], r.History.SampleChanges("line:garage"));
    }

    [Fact]
    public async Task A_map_that_another_program_holds_does_not_stop_a_checkpoint()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Sample(r, "maps/a.sfz", 10);
        r.Write("song.amplet", "instrument i {\n  set maps/a.sfz\n}\n");
        using FileStream held = new(Path.Combine(r.Root, "maps", "a.sfz"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.NotNull(await r.History.CheckpointAsync("held"));
    }

    [Fact]
    public async Task A_history_from_before_says_that_it_does_not_know_and_goes_on_working()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Change(r, "DROP TABLE h_node_samples");
        HistoryService read = HistoryService.OpenForReading(r.Context.Fs, r.Clock, r.Root)!;
        Assert.Null(read.SampleChanges("line:garage"));
        Change(r, HistorySamples.Table);
        Assert.Null(r.History.SampleChanges("line:garage"));
    }

    [Theory]
    [InlineData("../outside.wav")]
    [InlineData(".ample/project.json")]
    [InlineData("./.AMPLE/project.json")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("/etc/hostname")]
    public async Task A_path_that_the_history_of_a_received_project_makes_up_is_not_read(string path)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        File.WriteAllText(Path.Combine(r.Root, "..", "outside.wav"), "x");
        string json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { [path] = "sha256:0" });
        Assert.Empty(HistorySamples.Changes(r.Context.Fs, r.Root, json, CancellationToken.None));
    }

    // an AMPLE from before the table refuses a project with a trigger it does not know, and takes a plain table
    [Fact]
    public async Task The_table_has_no_trigger_so_an_older_program_still_opens_the_project()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        using SqliteConnection c = TakeDatabase.OpenReadOnly(Database(r));
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = "SELECT group_concat(type) FROM sqlite_master WHERE tbl_name = 'h_node_samples' AND sql IS NOT NULL";
        Assert.Equal("table", command.ExecuteScalar());
    }

    [Fact]
    public async Task A_sample_that_only_the_other_branch_knew_and_that_is_gone_is_named_after_a_merge()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        Sample(r, "samples/kick.wav", 10);
        r.Write("song.amplet", Song);
        await r.History.CheckpointAsync("with a kick");
        await r.History.GoAsync("garage");
        File.Delete(Path.Combine(r.Root, "samples", "kick.wav"));
        MergeSides sides = await r.History.ReadMergeAsync("idea");

        await r.History.MergeAsync(sides, sides.Theirs);

        Assert.Equal([new FileChange("samples/kick.wav", "removed")], r.History.SampleChanges("line:garage"));
    }

    private static string Database(HistoryRig r) => Path.Combine(r.Root, ".ample", "history.db");

    private static void Change(HistoryRig r, string sql)
    {
        using SqliteConnection c = TakeDatabase.Open(Database(r));
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Sample(HistoryRig r, string path, int length)
    {
        string full = Path.Combine(r.Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, new byte[length]);
    }
}
