using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>Merging a branch into the open one: from where the two parted, with a choice where both changed the same.</summary>
public sealed class HistoryMergeTests
{
    private static readonly string SpecFolder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec");

    private static readonly SpecData Spec = SpecData.FromFiles(Directory.GetFiles(SpecFolder, "*.json", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(SpecFolder, f).Replace('\\', '/'), File.ReadAllText));

    private const string Head = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n";

    [Fact]
    public async Task Both_branches_keep_their_work_and_the_result_is_a_checkpoint()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        r.Write("new here.amplet", "n");
        r.Write("new here.amplet", "n2");
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        ProjectMerge merge = Of(sides);
        Assert.Empty(merge.Choices);
        Assert.Equal(["notes.txt notes.txt added", "song.amplet b changed"], merge.Arrivals.Select(a => $"{a.Path} {a.What} {a.Change}"));
        Assert.Empty(merge.NewErrors(merge.Files(new HashSet<MergeChoice>())));
        NodeInfo made = await r.History.MergeAsync(sides, merge.Files(new HashSet<MergeChoice>()));
        Assert.Equal(("merge", "Merged idea into garage"), (made.Kind, made.Message));
        Assert.Equal(Song(2, 3), r.Read("song.amplet"));
        Assert.Equal("of idea", r.Read("notes.txt"));
        Assert.Equal("n2", r.Read("new here.amplet"));
        Assert.Equal("Automatic checkpoint before idea was merged into garage", r.History.Node(made.ParentId!).Message);   // the new file was in no checkpoint
        Assert.False(await r.History.IsDirtyAsync());
        string idea = r.History.Lines().Single(l => l.Name == "idea").Head;
        Assert.Equal([(made.NodeId, idea)], r.History.AllNodes().Where(n => n.OtherId is not null).Select(n => (n.NodeId, n.OtherId!)));   // the graph draws this line
    }

    [Fact]
    public async Task The_same_block_changed_on_both_is_a_choice()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(3, 1));
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        MergeChoice choice = Assert.Single(merge.Choices);
        Assert.Equal(("song.amplet", "a"), (choice.Path, choice.What));
        Assert.Equal(Song(2, 1), merge.Files(new HashSet<MergeChoice>())["song.amplet"]);
        Assert.Equal(Song(3, 1), merge.Files(new HashSet<MergeChoice> { choice })["song.amplet"]);
    }

    // Pins: that a merge is behind a branch was taken as proof that the branch has its work. After the files went back to before the merge, the next merge brought nothing,
    // and after new work on the other branch only that new work.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]   // a restore from before they were remembered: its message and its files say which checkpoint it put back
    [InlineData(true, false)]
    public async Task A_branch_is_merged_again_after_the_files_went_back_to_before_the_merge(bool moreWorkFirst, bool remembered)
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        NodeInfo merged = await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));
        Assert.Equal(Song(2, 3), r.Read("song.amplet"));
        Assert.DoesNotContain(r.History.AllNodes(), n => n.Undone);

        Assert.NotNull(await r.History.RestoreRevisionAsync(first.ToHead));
        Assert.Equal(Song(2, 1), r.Read("song.amplet"));
        if (!remembered) Change(r, "DROP TABLE h_node_restores");
        Assert.Equal([merged.NodeId], r.History.AllNodes().Where(n => n.Undone).Select(n => n.NodeId));   // "merged into" is not said any more
        if (moreWorkFirst)
        {
            await r.History.GoAsync("idea");
            r.Write("notes.txt", "of idea, and more");
            await r.History.CheckpointAsync("more");
            await r.History.GoAsync("garage");
        }

        MergeSides again = await r.History.ReadMergeAsync("idea");
        Assert.False(again.Nothing);
        ProjectMerge merge = Of(again);
        Assert.False(merge.ChangesNothing);
        Assert.Empty(merge.Choices);
        await r.History.MergeAsync(again, merge.Files(new HashSet<MergeChoice>()));
        Assert.Equal(Song(2, 3), r.Read("song.amplet"));   // the older work of idea too, not only what came after
        Assert.Equal(moreWorkFirst ? "of idea, and more" : "of idea", r.Read("notes.txt"));
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
        Assert.Single(r.History.AllNodes(), n => n.Undone);
    }

    [Fact]
    public async Task A_merge_stays_when_the_files_go_back_to_a_checkpoint_after_it()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        NodeInfo merged = await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));
        r.Write("song.amplet", Song(4, 3));
        await r.History.CheckpointAsync("on");
        Assert.NotNull(await r.History.RestoreRevisionAsync(merged.NodeId));
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
        Assert.DoesNotContain(r.History.AllNodes(), n => n.Undone);
    }

    // an archive that left out what a restore put back would bring the fault back after an import: the database goes along as it is
    [Fact]
    public async Task An_export_carries_what_a_restore_put_back()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));
        NodeInfo restore = (await r.History.RestoreRevisionAsync(first.ToHead))!;
        string file = Path.Combine(Path.GetDirectoryName(r.Root)!, "out.ample"), imported = Path.Combine(Path.GetDirectoryName(r.Root)!, "imported");
        Ample.Storage.Backup.Archive.Export(r.Root, ProjectFile.Load(Path.Combine(r.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile)).Id, "p", file, includeTakes: true, r.Clock);
        Ample.Storage.Backup.Archive.Import(file, imported, newId: false);
        using SqliteConnection c = new($"Data Source={Path.Combine(imported, ".ample", "history.db")};Pooling=False;Mode=ReadOnly");
        c.Open();
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = "SELECT node_id || ' ' || of_id FROM h_node_restores";
        Assert.Equal(restore.NodeId + " " + first.ToHead, command.ExecuteScalar());
    }

    // the promote dialog says "only on studio, so it leaves the song": work of studio that the branch merged and then took back by a restore is not in its files
    [Fact]
    public async Task The_warning_before_a_promote_names_work_of_studio_that_the_branch_merged_and_then_restored_away_from()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));
        await r.History.PromoteAsync();
        string before = r.History.Lines().Single(l => l.Name == "garage").Head;
        await r.History.GoAsync("studio");
        r.Write("song.amplet", Song(1, 5));
        NodeInfo own = (await r.History.CheckpointAsync("studio's own bars"))!;
        await r.History.GoAsync("garage");
        MergeSides sides = await r.History.ReadMergeAsync("studio");
        await r.History.MergeAsync(sides, Of(sides).Files(new HashSet<MergeChoice>()));
        Assert.Equal(Song(1, 5), r.Read("song.amplet"));
        Assert.Empty(r.History.OnlyOnPromoted());   // garage has it

        Assert.NotNull(await r.History.RestoreRevisionAsync(before));
        Assert.Equal(Song(1, 1), r.Read("song.amplet"));
        Assert.Equal([own.NodeId], r.History.OnlyOnPromoted().Select(n => n.NodeId));   // and now it has not: a promote takes it out of the song
    }

    // a restore can name a checkpoint of another branch: the files of the open branch are then made from that one, so what the other branch merged counts here too,
    // and what the open branch merged before does not
    [Fact]
    public async Task A_restore_of_a_checkpoint_of_another_branch_takes_what_is_behind_that_one()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        await r.History.ForkAsync("third");
        MergeSides first = await r.History.ReadMergeAsync("idea");
        await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));   // garage has idea; third parted before that
        await r.History.GoAsync("third");
        r.Write("song.amplet", Song(7, 1));
        NodeInfo own = (await r.History.CheckpointAsync("of third"))!;
        await r.History.GoAsync("garage");
        Assert.NotNull(await r.History.RestoreRevisionAsync(own.NodeId));
        Assert.Equal(Song(7, 1), r.Read("song.amplet"));
        MergeSides again = await r.History.ReadMergeAsync("idea");
        Assert.False(again.Nothing);   // the files are those of third, which never had idea
        await r.History.MergeAsync(again, Of(again).Files(new HashSet<MergeChoice>()));
        Assert.Equal(Song(7, 3), r.Read("song.amplet"));
        Assert.True((await r.History.ReadMergeAsync("third")).Nothing);   // and third has nothing that garage lacks
    }

    [Fact]
    public async Task A_merge_counts_again_when_a_second_restore_goes_back_to_after_it()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        NodeInfo merged = await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));
        Assert.NotNull(await r.History.RestoreRevisionAsync(first.ToHead));
        Assert.False((await r.History.ReadMergeAsync("idea")).Nothing);
        Assert.NotNull(await r.History.RestoreRevisionAsync(merged.NodeId));
        Assert.Equal(Song(2, 3), r.Read("song.amplet"));
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
        Assert.DoesNotContain(r.History.AllNodes(), n => n.Undone);
    }

    // the other side: the branch that was merged goes back itself. What the open branch got stays, and a new merge takes nothing away
    [Fact]
    public async Task A_restore_on_the_branch_that_was_merged_takes_nothing_from_the_branch_that_has_it()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));
        await r.History.GoAsync("idea");
        Assert.NotNull(await r.History.RestoreRevisionAsync(r.History.Node(first.FromHead).ParentId!));   // idea as it was when it began
        Assert.Equal(Song(1, 1), r.Read("song.amplet"));
        await r.History.GoAsync("garage");
        Assert.DoesNotContain(r.History.AllNodes(), n => n.Undone);   // garage still has the merge behind it
        string idea = r.History.Lines().Single(l => l.Name == "idea").Head;
        Assert.DoesNotContain(r.History.AllNodes(), n => n.OtherId == idea);   // and the newest checkpoint of idea is merged nowhere: no "merged into"
        MergeSides again = await r.History.ReadMergeAsync("idea");
        Assert.True(Of(again).ChangesNothing);
        Assert.Equal(Song(2, 3), r.Read("song.amplet"));
    }

    // a checkpoint that only says "Restored:" and holds new files put nothing back: everything behind it stays behind it
    [Fact]
    public async Task A_checkpoint_that_is_only_called_a_restore_takes_no_merge_back()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));
        r.Write("song.amplet", Song(5, 3));
        await r.History.CheckpointAsync("Restored: my own words");
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
        Assert.DoesNotContain(r.History.AllNodes(), n => n.Undone);
    }

    [Fact]
    public async Task A_second_merge_starts_from_the_first_one()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(3, 1));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        await r.History.MergeAsync(first, Of(first).Files(new HashSet<MergeChoice>()));   // the block of garage was chosen
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
        await r.History.GoAsync("idea");
        r.Write("song.amplet", Song(3, 5));
        await r.History.CheckpointAsync("more");
        await r.History.GoAsync("garage");
        ProjectMerge again = Of(await r.History.ReadMergeAsync("idea"));
        Assert.Empty(again.Choices);   // the choice of the first merge is not asked again
        Assert.Equal(Song(2, 5), again.Files(new HashSet<MergeChoice>())["song.amplet"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_promote_counts_as_a_merge_also_one_from_before_merges_were_remembered(bool remembered)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));
        r.Write("song.amplet", Song(2, 1));
        await r.History.CheckpointAsync("two");
        await r.History.PromoteAsync();
        if (!remembered) Change(r, "DROP TABLE h_node_merges");
        r.Write("song.amplet", Song(2, 4));
        await r.History.CheckpointAsync("three");
        await r.History.GoAsync("studio");
        r.Write("song.amplet", Song(6, 1));
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("garage"));
        Assert.Empty(merge.Choices);
        Assert.Equal(Song(6, 4), merge.Files(new HashSet<MergeChoice>())["song.amplet"]);
    }

    [Fact]
    public async Task Work_that_was_merged_does_not_leave_the_song_at_a_promote()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));
        r.Write("song.amplet", Song(2, 1));
        await r.History.CheckpointAsync("on garage");
        await r.History.GoAsync("studio");
        r.Write("song.amplet", Song(1, 3));
        await r.History.CheckpointAsync("on studio");
        await r.History.GoAsync("garage");
        Assert.Equal(["on studio"], r.History.OnlyOnPromoted().Select(n => n.Message));
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("studio"));
        await r.History.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()));
        Assert.Empty(r.History.OnlyOnPromoted());
        await r.History.PromoteAsync();
        Assert.True(Of(await r.History.ReadMergeAsync("studio")).ChangesNothing);
    }

    [Fact]
    public async Task A_file_that_is_no_song_is_a_choice_as_a_whole_and_a_removed_one_goes()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)), ("words.txt", "one"), ("gone.txt", "g"));
        await r.History.ForkAsync("idea");
        r.Write("words.txt", "mine");
        await r.History.CheckpointAsync("mine");
        await r.History.GoAsync("idea");
        r.Write("words.txt", "theirs");
        File.Delete(Path.Combine(r.Root, "gone.txt"));
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        MergeChoice choice = Assert.Single(merge.Choices);
        Assert.Equal(("words.txt", null), (choice.Path, choice.Key));
        IReadOnlyDictionary<string, string> files = merge.Files(new HashSet<MergeChoice> { choice });
        Assert.Equal("theirs", files["words.txt"]);
        Assert.DoesNotContain("gone.txt", files.Keys);
        await r.History.MergeAsync(merge.Sides, files);
        Assert.False(File.Exists(Path.Combine(r.Root, "gone.txt")));
    }

    [Fact]
    public async Task Nothing_is_written_when_a_file_or_a_branch_changed_since_it_was_shown()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        IReadOnlyDictionary<string, string> files = Of(sides).Files(new HashSet<MergeChoice>());
        r.Write("song.amplet", Song(7, 1));
        int nodes = r.History.AllNodes().Count;
        Assert.Equal("AMP5244", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.MergeAsync(sides, files))).DiagnosticCode);
        Assert.Equal(Song(7, 1), r.Read("song.amplet"));
        Assert.Equal(nodes, r.History.AllNodes().Count);
        Assert.Equal("AMP5243", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.ReadMergeAsync("garage"))).DiagnosticCode);
    }

    [Fact]
    public async Task A_block_that_reads_one_that_is_gone_is_a_new_error()
    {
        string mine = Song(1, 1) + "master out {\n  from b.audio -> audio\n}\n";
        using HistoryRig r = await PartedAsync(mine, theirs: Head + Synth("a", 1));
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        Assert.Contains("b", Assert.Single(merge.NewErrors(merge.Files(new HashSet<MergeChoice>()))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_module_that_the_other_branch_removed_is_gone_from_the_checkpoint_and_from_the_disk()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)), ("modules/lead.module", "m1"), ("modules/pad.module", "m2"));
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        File.Delete(Path.Combine(r.Root, "modules", "lead.module"));
        await r.History.CheckpointAsync("without lead");
        await r.History.GoAsync("garage");
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        Assert.Equal(["modules/lead.module removed"], merge.Arrivals.Select(a => $"{a.What} {a.Change}"));
        NodeInfo made = await r.History.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()));
        Assert.Equal(["modules/pad.module", "song.amplet"], made.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Null(r.Read("modules/lead.module"));
        Assert.Equal("m2", r.Read("modules/pad.module"));
        Assert.False(await r.History.IsDirtyAsync());
        Assert.True(Of(await r.History.ReadMergeAsync("idea")).ChangesNothing);
    }

    [Fact]
    public async Task A_module_that_a_checkpoint_does_not_know_stays_when_the_files_go_back()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));   // the first checkpoint: from before the module, or from before modules were kept
        await r.History.ForkAsync("idea");
        r.Write("modules/lead.module", "m1");
        await r.History.CheckpointAsync("with lead");
        await r.History.GoAsync("idea");
        Assert.Equal("m1", r.Read("modules/lead.module"));
        r.Write("song.amplet", Song(1, 2));
        await r.History.CheckpointAsync("theirs", ["song.amplet"]);
        await r.History.GoAsync("garage");
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        NodeInfo made = await r.History.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()));
        Assert.Contains("modules/lead.module", made.Files.Keys);   // nobody removed it: the other branch never had it
        Assert.Equal("m1", r.Read("modules/lead.module"));
    }

    // Pins: "which modules did this branch remove" walked what the files were made from, which leaves out the checkpoints between a restore and what it put back. A
    // module that was made and removed there was "never held", so going to the branch and a promote of it left the module of another branch on the disk
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_module_that_a_branch_removed_before_a_restore_is_still_one_it_removed(bool promote)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));
        string without = r.History.Lines().Single(l => l.Name == "garage").Head;
        r.Write("modules/lead.module", "m");
        await r.History.CheckpointAsync("lead made");
        await r.History.ForkAsync("idea");   // idea keeps the module
        File.Delete(Path.Combine(r.Root, "modules", "lead.module"));
        r.Write("song.amplet", Song(1, 2));
        await r.History.CheckpointAsync("lead removed");
        Assert.NotNull(await r.History.RestoreRevisionAsync(without));
        Assert.False(File.Exists(Path.Combine(r.Root, "modules", "lead.module")));
        if (promote)
        {
            await r.History.GoAsync("studio");
            r.Write("modules/lead.module", "of studio");
            await r.History.CheckpointAsync("studio's own lead");
            await r.History.PromoteAsync();
        }
        else
        {
            await r.History.GoAsync("idea");
            Assert.Equal("m", r.Read("modules/lead.module"));
            await r.History.GoAsync("garage");
        }

        Assert.False(File.Exists(Path.Combine(r.Root, "modules", "lead.module")));
        Assert.False(await r.History.IsDirtyAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_module_that_the_source_of_a_promote_removed_is_gone_from_the_disk_too(bool throughAMerge)
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)), ("modules/lead.module", "m1"), ("modules/pad.module", "m2"));
        if (throughAMerge)
        {
            // the module came to garage by a merge and was never in studio's own past; studio gets one of that name later
            File.Delete(Path.Combine(r.Root, "modules", "lead.module"));
            await r.History.CheckpointAsync("without lead");
            await r.History.PromoteAsync();
            await r.History.ForkAsync("idea");
            await r.History.GoAsync("idea");
            r.Write("modules/lead.module", "m1");
            await r.History.CheckpointAsync("lead again");
            await r.History.GoAsync("garage");
            File.Delete(Path.Combine(r.Root, "modules", "lead.module"));   // going back leaves a module
            ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
            await r.History.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()));
            Assert.Equal("m1", r.Read("modules/lead.module"));
        }

        await r.History.GoAsync("studio");
        r.Write("modules/lead.module", "of studio");
        await r.History.CheckpointAsync("studio's own lead");
        await r.History.GoAsync("garage");
        File.Delete(Path.Combine(r.Root, "modules", "lead.module"));
        r.Write("song.amplet", Song(1, 2));
        await r.History.CheckpointAsync("lead removed");
        await r.History.GoAsync("studio");
        Assert.Equal("of studio", r.Read("modules/lead.module"));

        NodeInfo made = await r.History.PromoteAsync();

        Assert.Equal(["modules/pad.module", "song.amplet"], made.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Null(r.Read("modules/lead.module"));
        Assert.Equal("m2", r.Read("modules/pad.module"));
        Assert.False(await r.History.IsDirtyAsync());
        Assert.Equal("of studio", (await r.History.PeekAsync(made.ParentId!))["modules/lead.module"]);   // the history still has it
    }

    // a source whose checkpoints are all from before modules were kept, or that never had this one: it says nothing about the module, so the file stays, as an unsaved change
    [Fact]
    public async Task A_module_that_the_source_of_a_promote_never_knew_stays()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));
        r.Write("song.amplet", Song(1, 2));
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("studio");
        r.Write("modules/lead.module", "of studio");
        await r.History.CheckpointAsync("lead");

        NodeInfo made = await r.History.PromoteAsync();

        Assert.Equal(["song.amplet"], made.Files.Keys);
        Assert.Equal("of studio", r.Read("modules/lead.module"));
        Assert.Equal(["modules/lead.module added"], (await r.History.WorkingChangesAsync()).Select(c => $"{c.Path} {c.Change}"));
    }

    [Fact]
    public async Task Blocks_that_only_changed_places_on_the_other_branch_come_along()
    {
        string moved = Head + Synth("b", 1) + Synth("a", 1);
        using HistoryRig r = await PartedAsync(mine: Song(1, 1) + "# mine\n", theirs: moved);
        await r.History.CheckpointAsync("same");
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        Assert.False(merge.ChangesNothing);
        Assert.Empty(merge.Choices);
        Assert.Contains("song.amplet order of the blocks changed", merge.Arrivals.Select(a => $"{a.Path} {a.What} {a.Change}"));
        await r.History.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()));
        string song = r.Read("song.amplet")!;
        Assert.True(song.IndexOf("synth b", StringComparison.Ordinal) < song.IndexOf("synth a", StringComparison.Ordinal), song);
        Assert.Contains("# mine", song, StringComparison.Ordinal);
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
    }

    [Fact]
    public async Task Nothing_but_another_order_is_a_change()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        r.Write("song.amplet", Head + Synth("b", 1) + Synth("a", 1));
        await r.History.CheckpointAsync("moved");
        await r.History.GoAsync("garage");
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        Assert.False(merge.ChangesNothing);
        await r.History.MergeAsync(merge.Sides, merge.Files(new HashSet<MergeChoice>()));
        Assert.Equal(Head + Synth("b", 1) + Synth("a", 1), r.Read("song.amplet"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_order_on_both_branches_is_a_choice(bool theirs)
    {
        string mine = Head + Synth("b", 1) + Synth("a", 1) + Synth("c", 1), other = Head + Synth("c", 1) + Synth("a", 1) + Synth("b", 1);
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1) + Synth("c", 1)));
        await r.History.ForkAsync("idea");
        r.Write("song.amplet", mine);
        await r.History.CheckpointAsync("mine");
        await r.History.GoAsync("idea");
        r.Write("song.amplet", other);
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        MergeChoice choice = Assert.Single(merge.Choices);
        Assert.Equal("order of the blocks", choice.What);
        Assert.False(merge.ChangesNothing);
        await r.History.MergeAsync(merge.Sides, merge.Files(theirs ? new HashSet<MergeChoice> { choice } : []));
        Assert.Equal(theirs ? other : mine, r.Read("song.amplet"));
    }

    private static async Task<HistoryRig> PartedAsync(string mine, string theirs)
    {
        HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song(1, 1)));
        await r.History.ForkAsync("idea");
        r.Write("song.amplet", mine);
        await r.History.CheckpointAsync("mine");
        await r.History.GoAsync("idea");
        r.Write("song.amplet", theirs);
        r.Write("notes.txt", "of idea");
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        return r;
    }

    private static void Change(HistoryRig r, string sql)
    {
        using SqliteConnection c = new($"Data Source={Path.Combine(r.Root, ".ample", "history.db")};Pooling=False");
        c.Open();
        using SqliteCommand command = c.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string Song(int a, int b) => Head + Synth("a", a) + Synth("b", b);

    private static string Synth(string name, int octave) => $"synth {name} at 1 for 1 {{\n  notes C{octave}:1/4\n}}\n\n";

    private static ProjectMerge Of(MergeSides sides) => ProjectMerge.Of(sides, (text, _) => Parser.Parse(text, Spec));
}
