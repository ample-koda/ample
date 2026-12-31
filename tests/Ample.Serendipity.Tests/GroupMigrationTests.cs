using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The Studio's older groups (a file next to the settings) of a song with no view groups: they show until the song is saved with the groups in its view block, and
/// a change that is undone or not saved never loses them.
/// </summary>
public sealed class GroupMigrationTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "piano p at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "piano q at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "delay-llama d at 1 for 2 {\n}\n";

    private static async Task With(string text, bool olderGroups, Action<Func<SongDocument>, GroupStore> body)
    {
        string root = Directory.CreateTempSubdirectory("ample-group-migration-").FullName;
        string project = Path.Combine(root, "p");
        Directory.CreateDirectory(project);
        GroupStore store = new(Path.Combine(root, "store"));
        if (olderGroups) store.SaveForTest("song.amplet", [("group-1", "Group 1", ["c", "p"], false)]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            SongDocument.StoreFoldersForTests[session.ProjectRoot] = store.Folder;
            try
            {
                WpfThread.Run(() => body(
                    () =>
                    {
                        SongDocument doc = new(session, Path.Combine(project, "song.amplet"), text);
                        WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 120_000);
                        return doc;
                    },
                    store));
            }
            finally
            {
                SongDocument.StoreFoldersForTests.TryRemove(session.ProjectRoot, out _);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static bool Aside(GroupStore store) => Directory.GetFiles(store.Folder, "*.migrated").Length > 0;

    [Fact]
    public Task A_rename_that_is_undone_or_not_saved_keeps_the_older_groups() => With(Song, olderGroups: true, (open, store) =>
    {
        SongDocument doc = open();
        Assert.Equal("Group 1", Assert.Single(doc.Groups).Title);
        Assert.Null(doc.ApplyGroupTitle("group-1", "Lead"));
        Assert.Contains("title \"Lead\"", doc.Text, StringComparison.Ordinal);
        Assert.False(Aside(store));   // not saved yet: the older file stays
        doc.Undo();
        Assert.DoesNotContain("view {", doc.Text, StringComparison.Ordinal);
        Assert.Equal("Group 1", Assert.Single(doc.Groups).Title);   // Undo shows the older groups again

        Assert.Null(doc.ApplyGroupTitle("group-1", "Lead"));
        doc.Close();   // closed without saving
        Assert.Equal("Group 1", Assert.Single(open().Groups).Title);
        Assert.False(Aside(store));
    });

    // the door of the Studio (the board's F2, the block window, the source editor): a rename follows a value that reads the block
    [Fact]
    public Task A_rename_follows_a_value_that_reads_the_block() => With(
        "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip theme at 1 for 4 { notes 1:0:1:60:100 }\nmidi-clip echo at 1 for 4 { notes theme.notes |> transpose(+7) }\n",
        olderGroups: false,
        (open, _) =>
        {
            SongDocument doc = open();
            Assert.Null(doc.RenameBlock("theme", "tune"));
            Assert.Contains("notes tune.notes |> transpose(+7)", doc.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("theme", doc.Text, StringComparison.Ordinal);
        });

    [Fact]
    public Task An_edit_that_renames_or_deletes_a_block_takes_the_older_groups_into_the_song_in_the_same_step() => With(Song, olderGroups: true, (open, store) =>
    {
        SongDocument doc = open();
        Assert.Null(doc.RenameBlock("p", "lead"));
        Assert.Contains("member c\n    member lead", doc.Text.Replace("\"", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
        Assert.Equal(["c", "p"], Assert.Single(doc.Groups).Members);

        doc.DeleteChosen(["q"], "Removed q.");   // not in the group: the song stays without a view block
        Assert.DoesNotContain("view {", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        doc.DeleteChosen(["p"], "Removed p.");   // the group would hold one block: it goes, and one Undo brings both back
        Assert.DoesNotContain("view {", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(["c", "p"], Assert.Single(doc.Groups).Members);
        Assert.False(Aside(store));
    });

    [Fact]
    public Task A_save_with_the_groups_in_the_song_moves_the_older_file_aside() => With(Song, olderGroups: true, (open, store) =>
    {
        SongDocument doc = open();
        Assert.Null(doc.ApplyGroupTitle("group-1", "Lead"));
        doc.MarkSaved(doc.Text);
        Assert.True(Aside(store));
        Assert.Empty(store.Load("song.amplet"));
        Assert.Equal("Lead", Assert.Single(doc.Groups).Title);
    });

    [Fact]
    public Task A_save_of_a_song_without_its_groups_keeps_the_older_file() => With(Song, olderGroups: true, (open, store) =>
    {
        SongDocument doc = open();
        doc.MarkSaved(doc.Text);
        Assert.False(Aside(store));
        Assert.Single(doc.Groups);
    });

    [Fact]
    public Task Ungrouping_the_last_older_group_removes_it() => With(Song, olderGroups: true, (open, store) =>
    {
        SongDocument doc = open();
        doc.Ungroup("group-1");
        Assert.Empty(doc.Groups);
        Assert.True(Aside(store));   // kept as .json.migrated, never deleted
        Assert.Empty(open().Groups);
    });

    [Fact]
    public Task A_song_with_view_groups_never_shows_the_older_ones_also_after_its_last_group_goes() =>
        With(Song + "\nview {\n  group g {\n    title \"Web\"\n    member p\n    member q\n  }\n}\n", olderGroups: true, (open, store) =>
        {
            SongDocument doc = open();
            Assert.Equal("Web", Assert.Single(doc.Groups).Title);
            doc.Ungroup("g");
            Assert.Empty(doc.Groups);
        });

    [Fact]
    public Task A_link_bundled_into_a_collapsed_point_is_removed_alone_and_Undo_brings_it_back() =>
        With(Song + "\nview {\n  group g {\n    title \"Pianos\"\n    member p\n    member q\n    collapsedPorts true\n  }\n}\n", false, (open, _) =>
        {
            SongDocument doc = open();
            BlockGraph shown = doc.ShownBoard ?? throw new InvalidOperationException("no board");
            GraphLink toQ = shown.Links.Single(l => l.To == "g" && shown.RealLinks[l].To == "q");
            string before = doc.Text;
            doc.RemoveShownLink(toQ);
            Assert.Contains("piano p at 1 for 2 {\n  from c.notes -> notes\n}", doc.Text, StringComparison.Ordinal);   // the other link stays
            Assert.DoesNotContain("piano q at 1 for 2 {\n  from c.notes -> notes\n}", doc.Text, StringComparison.Ordinal);
            doc.Undo();
            Assert.Equal(before, doc.Text);
        });

    [Fact]
    public Task A_line_that_stands_for_several_links_is_not_deleted_and_says_why() =>
        With(Song + "\nview {\n  group g {\n    title \"Pianos\"\n    member p\n    member q\n  }\n}\n", false, (open, _) =>
        {
            SongDocument doc = open();
            BlockGraph shown = doc.ShownBoard ?? throw new InvalidOperationException("no board");
            GraphLink line = shown.Links.Single(l => l.From == "c" && l.To == "g");   // c feeds both pianos
            List<string> said = [];
            doc.StatusChanged += said.Add;
            string before = doc.Text;
            doc.RemoveShownLink(line);
            Assert.Equal(before, doc.Text);
            Assert.Equal(["This line stands for several links. Open the group to delete one of them."], said);
        });

    [Fact]
    public Task An_action_keeps_a_member_that_is_not_on_the_board() =>
        With(Song + "\nview {\n  group g {\n    title \"A\"\n    member p\n    member gone\n  }\n  group h {\n    title \"B\"\n    member q\n    member d\n  }\n}\n", false, (open, _) =>
        {
            SongDocument doc = open();
            Assert.Null(doc.ApplyGroupTitle("h", "Bee"));
            Assert.Contains("  group g {\n    title \"A\"\n    member p\n    member gone\n  }\n", doc.Text, StringComparison.Ordinal);
        });
}
