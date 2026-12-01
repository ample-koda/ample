using System.IO;
using Ample.Docs;
using Ample.Language;
using Microsoft.Data.Sqlite;

namespace Ample.Stairway.Tests;

/// <summary>The Outline panel (agent OS, the twin of the web's Structure tab and web/app/history-model.js): branches, tags and the blocks with their search.</summary>
public sealed class OutlineTests
{
    // studio and garage start at n1; garage goes on to n3; idea is forked from n2 (garage) and has n4; old was forked from studio and dropped
    private static readonly OutlineHistory History = new(
        "idea",
        [new("garage", "n3", false), new("idea", "n4", false), new("old", "n5", true), new("studio", "n1", false)],
        [new("v1", "node:0123456789ab", "first mix")],
        [new("n1", null, "first snapshot"), new("n2", "n1", "verse"), new("n3", "n2", "chorus"), new("n4", "n2", "try a bridge"), new("n5", "n1", "gone")]);

    [Fact]
    public void The_branches_are_the_path_to_the_current_line_and_its_direct_sub_branches()
    {
        IReadOnlyList<BranchRow> rows = OutlineModel.Branches(History);
        Assert.Equal(["studio", "garage", "idea"], rows.Select(r => r.Name));
        Assert.Equal(["★ studio", "└ garage", "└ ● idea"], rows.Select(r => r.Label));
        Assert.Equal("try a bridge", rows[2].Note);   // the note of its newest revision
        OutlineHistory onGarage = History with { Current = "garage" };
        IReadOnlyList<BranchRow> fromGarage = OutlineModel.Branches(onGarage);
        Assert.Equal(["studio", "garage", "idea"], fromGarage.Select(r => r.Name));   // idea is a direct sub-branch of garage
        Assert.Equal([0, 1, 2], fromGarage.Select(r => r.Depth));
        Assert.True(fromGarage[1].Current);
        IReadOnlyList<BranchRow> fromStudio = OutlineModel.Branches(History with { Current = "studio" });
        Assert.Equal(["studio", "garage"], fromStudio.Select(r => r.Name));   // the dropped line is left out
        Assert.Empty(OutlineModel.Branches(OutlineHistory.Empty));
        Assert.Equal("01234567", OutlineModel.ShortId("node:0123456789ab"));
        Assert.Equal("-", OutlineModel.ShortId(null));
    }

    [Fact]
    public void A_line_shows_its_own_revisions_newest_first_down_to_where_it_was_forked_and_a_tag_its_ancestors()
    {
        Assert.Equal(["n4", "n2"], OutlineModel.LineRevisions(History, "idea").Select(n => n.NodeId));   // n2 belongs to garage: the fork point ends it
        Assert.Equal(["n3", "n2", "n1"], OutlineModel.LineRevisions(History, "garage").Select(n => n.NodeId));
        Assert.Equal(["n1"], OutlineModel.LineRevisions(History, "studio").Select(n => n.NodeId));
        Assert.Empty(OutlineModel.LineRevisions(History, "nope"));
        Assert.Equal(["n4", "n2", "n1"], OutlineModel.TagRevisions(History, "n4").Select(n => n.NodeId));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("..\\outside.txt")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("/etc/passwd")]
    public void A_path_or_an_id_from_the_history_never_reads_outside_the_project(string path)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-outline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.Null(OutlineModel.CurrentText(root, path));
            Assert.Null(OutlineModel.TextOf(root, path));   // not a data id
            Assert.Empty(OutlineModel.FilesOf(root, "n1"));   // no history
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
    [Fact]
    public void The_history_is_read_from_the_project_without_changing_it_and_a_project_without_one_has_none()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-outline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        try
        {
            Assert.Same(OutlineHistory.Empty, OutlineModel.Read(root));
            string file = Path.Combine(root, ".ample", "history.db");
            using (SqliteConnection c = new(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
            {
                c.Open();
                using SqliteCommand make = c.CreateCommand();
                make.CommandText = "CREATE TABLE h_nodes (node_id TEXT PRIMARY KEY, parent_id TEXT NULL, kind TEXT, message TEXT, at TEXT, files_json TEXT);"
                    + "CREATE TABLE h_lines (name TEXT PRIMARY KEY, kind TEXT, head TEXT, archived INTEGER, created_at TEXT);"
                    + "CREATE TABLE h_tags (name TEXT PRIMARY KEY, node_id TEXT, reason TEXT, created_at TEXT);"
                    + "CREATE TABLE h_state (key TEXT PRIMARY KEY, value TEXT);"
                    + "INSERT INTO h_nodes VALUES ('n1', NULL, 'start', 'first snapshot', '', '{}'), ('n2', 'n1', 'checkpoint', 'verse', '', '{}');"
                    + "INSERT INTO h_lines VALUES ('studio', 'studio', 'n1', 0, ''), ('garage', 'garage', 'n2', 0, '');"
                    + "INSERT INTO h_tags VALUES ('v1', 'n1', 'first', '');"
                    + "INSERT INTO h_state VALUES ('current', 'garage');";
                make.ExecuteNonQuery();
            }

            DateTime written = File.GetLastWriteTimeUtc(file);
            OutlineHistory read = OutlineModel.Read(root);
            Assert.Equal("garage", read.Current);
            Assert.Equal(["garage", "studio"], read.Lines.Select(l => l.Name));
            Assert.Equal(["v1"], read.Tags.Select(t => t.Name));
            Assert.Equal([null, "n1"], read.Nodes.Select(n => n.ParentId));
            Assert.Equal(["★ studio", "└ ● garage"], OutlineModel.Branches(read).Select(r => r.Label));
            Assert.Equal(written, File.GetLastWriteTimeUtc(file));   // read-only
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Every_block_and_group_is_a_row_with_its_type_and_the_search_matches_name_and_type()
    {
        SpecData spec = SpecRoot.At(FindRoot()).LoadSpecData();
        AmpleDocument doc = Parser.Parse("drums beat {\n}\nmixer mix {\n}\nmaster out {\n}\n", spec, new ParseOptions { RequireProjectLine = false });
        IReadOnlyList<OutlineBlock> rows = OutlinePanel.BlockRows(doc, [new BoardGroup("g1", "Rhythm", ["beat"])]);
        Assert.Equal(["beat", "mix", "out", "g1"], rows.Select(r => r.Name));
        Assert.Equal(["drums", "mixer", "master", "group"], rows.Select(r => r.Type));
        Assert.True(rows[3].Group);
        Assert.Equal("Rhythm", rows[3].Title);
        Assert.Equal("stable", rows[3].Class);   // a group is green
        Assert.True(OutlinePanel.Matches(rows[0], "DRU"));
        Assert.True(OutlinePanel.Matches(rows[1], "mi"));
        Assert.False(OutlinePanel.Matches(rows[0], "mixer"));
        Assert.True(OutlinePanel.Matches(rows[2], "  "));
    }

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public void The_panel_shows_a_history_and_says_so_when_there_is_no_song()
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                OutlinePanel panel = new();
                panel.ShowHistory(History);
                Assert.Equal(["★ studio", "└ garage", "└ ● idea"], panel.BranchLabels);
                Assert.Empty(panel.ShownBlocks);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
