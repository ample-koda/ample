using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The breakpoints of a project (BL6): kept per file outside the song, following edits, read back for a Debug build; and the stack of an error.</summary>
public sealed class BreakpointBookTests
{
    [Fact]
    public void A_breakpoint_is_kept_outside_the_song_and_read_back_by_a_new_book()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-bp-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(folder, "project");
        string store = Path.Combine(folder, "studio", "bp");
        try
        {
            Directory.CreateDirectory(project);
            string song = Path.Combine(project, "song.amplet");
            File.WriteAllText(song, "composition \"x\" { ample 1 tempo 120 }\n");
            BreakpointBook book = new(store, project);
            List<string> changed = [];
            book.Changed += changed.Add;

            Assert.True(book.Toggle(song, 4));
            Assert.True(book.Toggle(song, 2));
            Assert.Equal([2, 4], book.LinesOf(song));
            Assert.Equal(2, changed.Count);
            Assert.Equal("composition \"x\" { ample 1 tempo 120 }\n", File.ReadAllText(song));   // the song text is never touched

            BreakpointBook again = new(store, project);
            (string file, IReadOnlyList<int> lines) = Assert.Single(again.All());
            Assert.Equal(Path.GetFullPath(song), file, ignoreCase: true);
            Assert.Equal([2, 4], lines);

            Assert.False(again.Toggle(song, 4));
            Assert.False(again.Toggle(song, 2));
            Assert.Empty(new BreakpointBook(store, project).All());   // the last one removed: nothing is kept
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_condition_is_kept_with_the_breakpoint_follows_edits_and_goes_with_the_breakpoint()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-bpc-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(folder, "project");
        string store = Path.Combine(folder, "studio", "bp");
        try
        {
            Directory.CreateDirectory(project);
            string song = Path.Combine(project, "song.amplet");
            File.WriteAllText(song, "a\nb\nc\n");
            BreakpointBook book = new(store, project);
            book.SetCondition(song, 2, " i == 3 ");
            Assert.Equal([2], book.LinesOf(song));   // the line got its breakpoint
            Assert.Equal("i == 3", book.ConditionAt(song, 2));

            BreakpointBook again = new(store, project);
            Assert.Equal("i == 3", again.ConditionAt(song, 2));   // read back from disk
            again.Follow(song, "a\nb\nc\n", "new\na\nb\nc\n");
            Assert.Equal([3], again.LinesOf(song));
            Assert.Equal("i == 3", again.ConditionAt(song, 3));   // the condition moved with its line
            Assert.Equal(string.Empty, again.ConditionAt(song, 2));

            again.SetCondition(song, 3, string.Empty);
            Assert.Equal(string.Empty, again.ConditionAt(song, 3));
            Assert.Equal([3], again.LinesOf(song));   // an empty condition keeps the breakpoint
            again.SetCondition(song, 3, "n > 1");
            again.Toggle(song, 3);   // removing the breakpoint drops the condition
            again.Toggle(song, 3);
            Assert.Equal(string.Empty, again.ConditionAt(song, 3));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_stored_path_that_leaves_the_project_or_names_the_private_folder_is_not_read_back()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-bp-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(folder, "project");
        string store = Path.Combine(folder, "bp");
        try
        {
            Directory.CreateDirectory(project);
            Directory.CreateDirectory(store);
            string[] hostile = ["../outside.amplet", "./.ample/x.amplet", ".AMPLE/x.amplet", "a/../.ample/x.amplet", "C:/elsewhere/x.amplet", "/etc/x.amplet"];
            for (int i = 0; i < hostile.Length; i++)
            {
                string json = System.Text.Json.JsonSerializer.Serialize(new BreakpointFile(hostile[i], [3]));
                File.WriteAllText(Path.Combine(store, "h" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json"), json);
            }

            Assert.Empty(new BreakpointBook(store, project).All());
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_file_outside_the_project_keeps_its_breakpoints_in_memory_only()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-bp-" + Guid.NewGuid().ToString("N"));
        try
        {
            string project = Path.Combine(folder, "project");
            string store = Path.Combine(folder, "bp");
            Directory.CreateDirectory(project);
            BreakpointBook book = new(store, project);
            Assert.True(book.Toggle(Path.Combine(folder, "outside.amplet"), 3));
            Assert.False(Directory.Exists(store));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Breakpoints_follow_lines_that_move_stay_on_a_line_that_is_typed_on_and_go_with_a_removed_line()
    {
        const string before = "a\nb\nc\nd\n";
        Assert.Equal([3, 5], BreakpointBook.Follow([2, 4], before, "new\na\nb\nc\nd\n"));   // a line above: both move down
        Assert.Equal([2, 4], BreakpointBook.Follow([2, 4], before, "a\nb changed\nc\nd\n"));   // typed on line 2: it stays
        Assert.Equal([3], BreakpointBook.Follow([2, 4], before, "a\nc\nd\n"));   // line 2 removed: its breakpoint goes, 4 becomes 3
        Assert.Equal([2], BreakpointBook.Follow([2], before, before));
        Assert.Empty(BreakpointBook.Follow([], before, "x"));
    }

    [Fact]
    public void The_stack_of_an_error_is_read_from_its_hint_innermost_first()
    {
        IReadOnlyList<ErrorFrame> frames = ErrorStack.Parse("Check the value. Called from: gain (song:12:5) <- __c_demo.echo_1_0_0 (components/e.amplec:8:3) <- clip in lead");

        Assert.Equal(3, frames.Count);
        Assert.Equal(new ErrorFrame("gain", "song", 12, 5), frames[0]);
        Assert.Equal(new ErrorFrame("demo.echo", "components/e.amplec", 8, 3), frames[1]);
        Assert.Equal(new ErrorFrame("clip", string.Empty, 0, 0), frames[2]);
        Assert.Empty(ErrorStack.Parse("No stack here."));
        Assert.Empty(ErrorStack.Parse(null));
    }

    [Fact]
    public void The_first_error_with_a_stack_is_the_one_the_Debug_panel_shows()
    {
        Diagnostic warning = new("AMP2043", Severity.Warning, 1, 1, 2, "w", "Called from: a (song:1:1)", null, null);
        Diagnostic plain = new("AMP2024", Severity.Error, 2, 1, 2, "e", "no stack", null, null);
        Diagnostic deep = new("AMP2040", Severity.Error, 9, 1, 2, "deep", "Called from: inner (song:4:3) <- outer (song:9:7)", null, null);

        (Diagnostic error, IReadOnlyList<ErrorFrame> frames) = ErrorStack.FirstOf([warning, plain, deep])!.Value;

        Assert.Same(deep, error);
        Assert.Equal(["inner", "outer"], frames.Select(f => f.Name));
        Assert.Null(ErrorStack.FirstOf([warning, plain]));
    }
}
