using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Groups of blocks on the board: view data of a song (web/app/graph.js), kept outside the song text.</summary>
public sealed class BlockGroupsTests
{
    private static readonly string[] Blocks = ["a", "b", "c", "d"];

    [Fact]
    public void Two_or_more_free_blocks_make_a_group_and_a_block_is_in_one_group_only()
    {
        (IReadOnlyList<BoardGroup>? groups, BoardGroup? made, string? error) = BlockGroups.Group([], Blocks, ["b", "a", "zz"]);
        Assert.Null(error);
        Assert.Equal(["a", "b"], made!.Members);   // in the order of the song, unknown names left out
        Assert.Equal(("group-1", "Group 1"), (made.Id, made.Title));
        (_, _, string? refused) = BlockGroups.Group(groups!, Blocks, ["a", "c"]);   // a is taken: only c is left
        Assert.NotNull(refused);
        (IReadOnlyList<BoardGroup>? two, BoardGroup? second, _) = BlockGroups.Group(groups!, Blocks, ["c", "d"]);
        Assert.Equal("group-2", second!.Id);
        Assert.Equal("group-2", BlockGroups.Of(two!, "d")!.Id);
        Assert.Null(BlockGroups.Of(two!, "zz"));
        Assert.Equal("group-2", Assert.Single(BlockGroups.Ungroup(two!, "group-1")).Id);
    }

    [Fact]
    public void A_group_shrinks_when_its_blocks_go_and_goes_below_two()
    {
        IReadOnlyList<BoardGroup> groups = [new("group-1", "Group 1", ["a", "b", "c"]), new("group-2", "Group 2", ["d", "e"])];
        IReadOnlyList<BoardGroup> pruned = BlockGroups.Prune(groups, ["a", "c", "d"]);
        Assert.Equal(["a", "c"], Assert.Single(pruned).Members);
    }

    [Fact]
    public void The_lines_of_a_group_are_the_links_that_cross_its_edge()
    {
        BoardGroup g = new("group-1", "Group 1", ["b", "c"]);
        GraphLink[] links = [new("a", "notes", "b", "notes"), new("b", "audio", "c", "audio"), new("c", "audio", "d", "in1"), new("a", "notes", "d", "x")];
        GroupLines lines = BlockGroups.Lines(g, links);
        Assert.Equal("a", Assert.Single(lines.Ins).From);
        Assert.Equal("d", Assert.Single(lines.Outs).To);
        Assert.Equal("1 in, 1 out", BlockGroups.LinesText(lines));
    }

    [Fact]
    public void A_new_group_shows_its_contents_and_sits_at_the_middle_of_its_blocks_as_on_the_web()
    {
        Dictionary<string, (double X, double Y)> at = new() { ["a"] = (100, 40), ["b"] = (500, 241) };
        BoardGroup made = BlockGroups.Group([], Blocks, ["a", "b"], b => at.TryGetValue(b, out var p) ? p : null).Made!;
        Assert.True(made.Expanded);
        Assert.Equal((300d, 141d), (made.X!.Value, made.Y!.Value));   // 140.5 rounds up, as JavaScript's Math.round does
    }

    [Fact]
    public void The_older_groups_of_the_Studio_are_read_and_moved_aside_never_deleted()
    {
        string folder = Directory.CreateTempSubdirectory("ample-groups-").FullName;
        try
        {
            GroupStore store = new(Path.Combine(folder, "p"));
            Assert.Empty(store.Load("song.amplet"));
            store.SaveForTest("song.amplet", [("group-1", "Group 1", ["a", "b"], false), ("group-2", "Drums", ["c", "d"], true)]);
            IReadOnlyList<BoardGroup> read = store.Load("song.amplet");
            Assert.Equal(["a", "b"], read[0].Members);
            Assert.True(read[0].Expanded);   // a frame then is a card that shows its contents now
            Assert.False(read[1].Expanded);   // a collapsed card stays a card
            Assert.Empty(store.Load("other.amplet"));
            Assert.True(store.MarkMigrated("song.amplet"));
            Assert.Empty(store.Load("song.amplet"));
            Assert.Single(Directory.GetFiles(store.Folder, "*.migrated"));
            store.SaveForTest("song.amplet", [("group-1", "Group 1", ["a", "b"], false)]);
            foreach (string file in Directory.GetFiles(store.Folder, "*.json")) File.WriteAllText(file, "{not json");
            Assert.Empty(store.Load("song.amplet"));
            Assert.True(store.MarkMigrated("song.amplet"));
            Assert.Equal(2, Directory.GetFiles(store.Folder, "*.migrated").Length);   // a second one gets its own name
            Assert.NotEqual(GroupStore.FolderFor(folder, @"C:\a"), GroupStore.FolderFor(folder, @"C:\b"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
