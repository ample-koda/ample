using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Groups of blocks on the board: view data of a song (web/app/graph.js), kept outside the song text.</summary>
public sealed class BlockGroupsTests
{
    [Fact]
    public void A_block_is_found_in_its_group()
    {
        IReadOnlyList<BoardGroup> groups = [new("group-1", "Group 1", ["a", "b"]), new("group-2", "Group 2", ["c", "d"])];
        Assert.Equal("group-2", BlockGroups.Of(groups, "d")!.Id);
        Assert.Null(BlockGroups.Of(groups, "zz"));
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
    public void The_older_groups_of_the_Studio_are_read_and_moved_aside_never_deleted()
    {
        string folder = Directory.CreateTempSubdirectory("ample-groups-").FullName;
        try
        {
            GroupStore store = new(Path.Combine(folder, "p"));
            Assert.Empty(store.Load("song.amplet"));
            store.SaveForTest("song.amplet", [("group-1", "Group 1", ["a", "b"], false), ("group-2", "Drums", ["c", "d"], true)]);
            IReadOnlyList<ViewGroup> read = store.Load("song.amplet");
            Assert.Equal(["a", "b"], read[0].Members);
            Assert.True(read[0].Flag("expanded"));   // a frame then is a card that shows its contents now
            Assert.Equal("Drums", read[1].Title);
            Assert.False(read[1].Flag("expanded"));   // a collapsed card stays a card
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
