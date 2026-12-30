using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.History;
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
