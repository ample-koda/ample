using Ample.Language;
using Ample.Storage.History;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// A branch that only gave the blocks of a song another order has work that a merge brings: at the level of the project and its history, not only of one song
/// (<c>SongMergeTests</c> has the rules for one song).
/// </summary>
public sealed class HistoryMergeOrderTests
{
    private const string Head = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private static readonly string SpecFolder = Path.Combine(RepoRoot.Folder, "spec");

    private static readonly SpecData Spec = SpecData.FromFiles(Directory.GetFiles(SpecFolder, "*.json", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(SpecFolder, f).Replace('\\', '/'), File.ReadAllText));

    private static readonly HashSet<MergeChoice> Mine = [];

    [Fact]
    public async Task A_branch_that_only_reordered_the_blocks_brings_its_order()
    {
        using HistoryRig r = await PartedAsync(mine: null, theirs: Song("cab"));
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        ProjectMerge merge = Of(sides);
        Assert.False(sides.Nothing);
        Assert.False(merge.ChangesNothing);
        Assert.Empty(merge.Choices);
        Assert.Equal(["song.amplet order of the blocks changed"], merge.Arrivals.Select(a => $"{a.Path} {a.What} {a.Change}"));
        Assert.Equal(Song("cab"), merge.Files(Mine)["song.amplet"]);

        NodeInfo made = await r.History.MergeAsync(sides, merge.Files(Mine));
        Assert.Equal(Song("cab"), r.Read("song.amplet"));
        Assert.Equal(sides.FromHead, Stored(r, made).OtherId);

        // and the merge is behind the branch now: there is nothing left to bring, and ChangesNothing says what the files say
        MergeSides again = await r.History.ReadMergeAsync("idea");
        Assert.True(again.Nothing);
        Assert.True(Of(again).ChangesNothing);
    }

    [Fact]
    public async Task A_new_order_comes_along_with_the_content_that_the_open_branch_changed()
    {
        using HistoryRig r = await PartedAsync(mine: Song("abc", b: 5), theirs: Song("cab"));
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        ProjectMerge merge = Of(sides);
        Assert.Empty(merge.Choices);
        Assert.False(merge.ChangesNothing);
        Assert.Equal(Song("cab", b: 5), merge.Files(Mine)["song.amplet"]);
        await r.History.MergeAsync(sides, merge.Files(Mine));
        Assert.Equal(Song("cab", b: 5), r.Read("song.amplet"));
        Assert.True(Of(await r.History.ReadMergeAsync("idea")).ChangesNothing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_branches_that_reordered_differently_give_one_choice_for_the_order(bool takesTheirs)
    {
        using HistoryRig r = await PartedAsync(mine: Song("bac"), theirs: Song("cab"));
        MergeSides sides = await r.History.ReadMergeAsync("idea");
        ProjectMerge merge = Of(sides);
        MergeChoice order = Assert.Single(merge.Choices);
        Assert.Equal(("song.amplet", "order of the blocks"), (order.Path, order.What));
        Assert.False(merge.ChangesNothing);   // a choice is something to decide, whatever is chosen
        HashSet<MergeChoice> chosen = takesTheirs ? [order] : [];
        string expected = takesTheirs ? Song("cab") : Song("bac");
        Assert.Equal(expected, merge.Files(chosen)["song.amplet"]);

        NodeInfo made = await r.History.MergeAsync(sides, merge.Files(chosen));
        Assert.Equal(expected, r.Read("song.amplet"));
        Assert.Equal(sides.FromHead, Stored(r, made).OtherId);

        // decided once: the same merge is not offered again, also when the open branch kept its own order
        MergeSides again = await r.History.ReadMergeAsync("idea");
        Assert.True(again.Nothing);
        Assert.True(Of(again).ChangesNothing);
    }

    [Fact]
    public async Task A_second_reorder_after_a_merge_starts_from_the_first_merge()
    {
        using HistoryRig r = await PartedAsync(mine: Song("abc", a: 4), theirs: Song("cab"));
        MergeSides first = await r.History.ReadMergeAsync("idea");
        NodeInfo merged = await r.History.MergeAsync(first, Of(first).Files(Mine));
        Assert.Equal(Song("cab", a: 4), r.Read("song.amplet"));

        await r.History.GoAsync("idea");
        r.Write("song.amplet", Song("bca"));
        NodeInfo newer = (await r.History.CheckpointAsync("another order"))!;
        await r.History.GoAsync("garage");
        MergeSides second = await r.History.ReadMergeAsync("idea");
        Assert.Equal(Song("cab"), second.Start!["song.amplet"]);   // what was merged is where the two parted now
        ProjectMerge merge = Of(second);
        Assert.Empty(merge.Choices);
        Assert.False(merge.ChangesNothing);
        Assert.Equal(Song("bca", a: 4), merge.Files(Mine)["song.amplet"]);
        NodeInfo made = await r.History.MergeAsync(second, merge.Files(Mine));
        Assert.Equal((merged.NodeId, newer.NodeId), (Stored(r, made).ParentId, Stored(r, made).OtherId));
        Assert.True((await r.History.ReadMergeAsync("idea")).Nothing);
    }

    [Fact]
    public async Task An_order_that_both_branches_made_the_same_changes_nothing()
    {
        using HistoryRig r = await PartedAsync(mine: Song("cab"), theirs: Song("cab"));
        ProjectMerge merge = Of(await r.History.ReadMergeAsync("idea"));
        Assert.Empty(merge.Choices);
        Assert.Empty(merge.Arrivals);
        Assert.True(merge.ChangesNothing);
        Assert.Equal(Song("cab"), merge.Files(Mine)["song.amplet"]);
    }

    private static async Task<HistoryRig> PartedAsync(string? mine, string theirs)
    {
        HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", Song("abc")));
        await r.History.ForkAsync("idea");
        if (mine is not null)
        {
            r.Write("song.amplet", mine);
            await r.History.CheckpointAsync("mine");
        }

        await r.History.GoAsync("idea");
        r.Write("song.amplet", theirs);
        await r.History.CheckpointAsync("theirs");
        await r.History.GoAsync("garage");
        return r;
    }

    private static string Song(string order, int a = 1, int b = 1, int c = 1) =>
        Head + string.Concat(order.Select(name => $"synth {name} at 1 for 1 {{\n  notes C{(name == 'a' ? a : name == 'b' ? b : c)}:1/4\n}}\n\n"));

    // as the history holds it: what a merge was made from is read with the whole history
    private static NodeInfo Stored(HistoryRig r, NodeInfo made) => r.History.AllNodes().Single(n => n.NodeId == made.NodeId);

    private static ProjectMerge Of(MergeSides sides) => ProjectMerge.Of(sides, (text, _) => Parser.Parse(text, Spec));
}
