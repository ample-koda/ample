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
    public void The_store_keeps_the_groups_per_song_and_reads_a_broken_file_as_none()
    {
        string folder = Directory.CreateTempSubdirectory("ample-groups-").FullName;
        try
        {
            GroupStore store = new(Path.Combine(folder, "p"));
            Assert.Empty(store.Load("song.amplet"));
            Assert.True(store.Save("song.amplet", [new BoardGroup("group-1", "Group 1", ["a", "b"])]));
            Assert.Equal(["a", "b"], Assert.Single(store.Load("song.amplet")).Members);
            Assert.Empty(store.Load("other.amplet"));
            foreach (string file in Directory.GetFiles(store.Folder)) File.WriteAllText(file, "{not json");
            Assert.Empty(store.Load("song.amplet"));
            Assert.True(store.Save("song.amplet", []));
            Assert.Empty(Directory.GetFiles(store.Folder));
            Assert.NotEqual(GroupStore.FolderFor(folder, @"C:\a"), GroupStore.FolderFor(folder, @"C:\b"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
