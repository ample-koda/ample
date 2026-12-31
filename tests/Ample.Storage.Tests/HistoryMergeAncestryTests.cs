using Ample.Language;
using Ample.Storage.History;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// What a branch holds is asked per branch: a merge that one branch took back with a restore is still held by a branch that was made after it. And where two branches
/// parted is one checkpoint or it is said that there are more.
/// </summary>
public sealed class HistoryMergeAncestryTests
{
    private static readonly string SpecFolder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec");

    private static readonly SpecData Spec = SpecData.FromFiles(Directory.GetFiles(SpecFolder, "*.json", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(SpecFolder, f).Replace('\\', '/'), File.ReadAllText));

    private const string Head = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n";

    private static readonly HashSet<MergeChoice> Mine = [];

    // Pins: whether a merge still counted was one answer for the whole history. A merge that garage took back with a restore and that a branch made after it still
    // holds was "not taken back", and the views drew it on garage: idea was shown as merged into garage, which no longer has its work.
    [Fact]
    public async Task A_merge_is_held_by_the_branches_whose_files_are_made_from_it()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        NodeInfo merged = await r.History.MergeAsync(first, Of(first).Files(Mine));
        IReadOnlyList<string>? Held() => r.History.AllNodes().Single(n => n.NodeId == merged.NodeId).HeldBy;
        bool Undone() => r.History.AllNodes().Single(n => n.NodeId == merged.NodeId).Undone;
        Assert.Equal(["garage"], Held());
        Assert.All(r.History.AllNodes().Where(n => n.Kind is "checkpoint" or "start"), n => Assert.Null(n.HeldBy));

        await r.History.ForkAsync("keeper");   // made after the merge: it has the work of idea
        Assert.Equal(["garage", "keeper"], Held());
        Assert.NotNull(await r.History.RestoreRevisionAsync(first.ToHead));   // garage goes back to before the merge
        Assert.Equal(["keeper"], Held());
        Assert.False(Undone());   // keeper holds it
        Assert.False((await r.History.ReadMergeAsync("idea")).Nothing);   // garage can merge idea again
        await r.History.GoAsync("keeper");
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);   // keeper has everything of idea

        DropLineAct drop = new(r.History, "keeper");
        await r.History.GoAsync("garage");
        await drop.RunAsync(r.Journal, r.Context, "user", drop.Acceptance, "done");
        Assert.Empty(Held()!);   // only a dropped branch has it: no open branch holds it
        Assert.True(Undone());   // and on the way to garage it was taken back
        await r.History.RestoreLineAsync("keeper", "back");
        Assert.Equal(["keeper"], Held());
        Assert.False(Undone());

        Assert.NotNull(await r.History.RestoreRevisionAsync(merged.NodeId));   // garage goes back to the merge itself
        Assert.Equal(["garage", "keeper"], Held());
    }

    // Pins: a restore from before they were written down was taken for one of the NEWEST checkpoint behind it with the same files. When the person had put the files
    // back by hand after the merge, that checkpoint lies after the merge and the one that was restored before it: the merge kept counting, and the work of the other
    // branch could not be merged again. The message of a restore names what it put back.
    [Fact]
    public async Task An_old_restore_is_one_of_the_checkpoint_its_message_names_not_of_a_newer_one_with_the_same_files()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        await r.History.MergeAsync(first, Of(first).Files(Mine));
        r.Write("song.amplet", Song(2, 1));   // by hand: the same files as before the merge, in a checkpoint that has the merge behind it
        File.Delete(Path.Combine(r.Root, "notes.txt"));
        await r.History.CheckpointAsync("by hand");
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
        r.Write("song.amplet", Song(5, 1));
        await r.History.CheckpointAsync("on");
        Assert.NotNull(await r.History.RestoreRevisionAsync(first.ToHead));   // "Restored: mine"
        Assert.False((await r.History.ReadMergeAsync("idea")).Nothing);

        Change(r, "DELETE FROM h_node_restores");   // as an AMPLE from before the table wrote it
        Assert.False((await r.History.ReadMergeAsync("idea")).Nothing);
    }

    // Pins: an old restore of a checkpoint of another branch was not known as one at all (only the checkpoints behind the restore were looked at).
    [Fact]
    public async Task An_old_restore_of_a_checkpoint_of_another_branch_is_known_by_its_message_and_its_files()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        await r.History.ForkAsync("third");
        MergeSides first = await r.History.ReadMergeAsync("idea");
        await r.History.MergeAsync(first, Of(first).Files(Mine));
        await r.History.GoAsync("third");
        r.Write("song.amplet", Song(7, 1));
        NodeInfo own = (await r.History.CheckpointAsync("of third"))!;
        await r.History.GoAsync("garage");
        NodeInfo restore = (await r.History.RestoreRevisionAsync(own.NodeId))!;
        Change(r, "DELETE FROM h_node_restores");

        Assert.Equal(own.NodeId, r.History.AllNodes().Single(n => n.NodeId == restore.NodeId).RestoredId);
        Assert.False((await r.History.ReadMergeAsync("idea")).Nothing);
    }

    // a checkpoint that a person called "Restored: ..." and that names no checkpoint with its files is no restore of a checkpoint of another branch
    [Fact]
    public async Task A_checkpoint_that_is_called_a_restore_of_something_else_than_what_has_its_files_is_none()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        await r.History.GoAsync("idea");
        r.Write("song.amplet", Song(2, 1));
        File.Delete(Path.Combine(r.Root, "notes.txt"));
        NodeInfo named = (await r.History.CheckpointAsync("Restored: my own words"))!;   // the files of "mine" on garage, by chance
        Assert.Null(r.History.AllNodes().Single(n => n.NodeId == named.NodeId).RestoredId);
    }

    // The checkpoint that a restore put back can be of a branch that was dropped and cleaned up since. Its files are those of the restore, so they are still there, and
    // it is still where two branches parted that both went back to it.
    [Fact]
    public async Task A_checkpoint_that_two_branches_went_back_to_is_where_they_parted_also_after_its_branch_was_cleaned_up()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(1, 3));
        string theirs = r.History.LineOf("idea").Head;
        await r.History.ForkAsync("third");
        Assert.NotNull(await r.History.RestoreRevisionAsync(theirs));
        r.Write("song.amplet", Song(1, 4));
        await r.History.CheckpointAsync("garage on");
        await r.History.GoAsync("third");
        Assert.NotNull(await r.History.RestoreRevisionAsync(theirs));
        r.Write("song.amplet", Song(6, 3));
        await r.History.CheckpointAsync("third on");
        DropLineAct drop = new(r.History, "idea");
        await drop.RunAsync(r.Journal, r.Context, "user", drop.Acceptance, "done");
        CleanupAct clean = new(r.History);
        await clean.RunAsync(r.Journal, r.Context, "user", clean.Acceptance, "reclaim");
        Assert.True(r.History.Node(theirs).Reclaimed);

        MergeSides sides = await r.History.ReadMergeAsync("garage");
        Assert.Equal(Song(1, 3), sides.Start!["song.amplet"]);
        ProjectMerge merge = Of(sides);
        Assert.Empty(merge.Choices);
        await r.History.MergeAsync(sides, merge.Files(Mine));
        Assert.Equal(Song(6, 4), r.Read("song.amplet"));
    }

    // Pins: two branches that each took an older state of the other have two checkpoints where they parted, and neither is behind the other. The newest was taken, so
    // what one branch chose in its merge was put aside for the other's choice without a question.
    [Fact]
    public async Task Two_branches_that_merged_each_other_crosswise_ask_for_what_they_chose_differently()
    {
        using HistoryRig r = await PartedAsync(mine: Song(2, 1), theirs: Song(3, 1));   // both changed a
        await r.History.ForkAsync("garage then");
        await r.History.ForkAsync("idea then", "idea");
        ProjectMerge one = Of(await r.History.ReadMergeAsync("idea then"));
        Assert.Single(one.Choices);
        await r.History.MergeAsync(one.Sides, one.Files(Mine));   // garage keeps its own a
        Assert.Equal(Song(2, 1), r.Read("song.amplet"));
        await r.History.GoAsync("idea");
        ProjectMerge two = Of(await r.History.ReadMergeAsync("garage then"));
        Assert.Single(two.Choices);
        await r.History.MergeAsync(two.Sides, two.Files(Mine));   // and idea keeps its own a
        Assert.Equal(Song(3, 1), r.Read("song.amplet"));

        MergeSides sides = await r.History.ReadMergeAsync("garage");
        Assert.True(sides.SeveralStarts);
        ProjectMerge merge = Of(sides);
        Assert.Contains(merge.Choices, c => c.Key is not null && c.Mine!.Contains("C3", StringComparison.Ordinal) && c.Theirs!.Contains("C2", StringComparison.Ordinal));
        Assert.Equal(Song(3, 1), merge.Files(Mine)["song.amplet"]);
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
