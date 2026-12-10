using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The shell of the open files (H2-H4): the stack of closed tabs, the order of the open-files list and the remembered tabs in the settings.</summary>
public sealed class DocumentTabsTests
{
    private static readonly DocumentPlace Somewhere = new(42, 300, 0, 1);

    [Fact]
    public void The_file_closed_last_comes_back_first_with_its_place()
    {
        ClosedDocuments closed = new();
        closed.Push(@"C:\p\a.amplet", default);
        closed.Push(@"C:\p\b.amplet", Somewhere);
        Assert.True(closed.TryPop(_ => false, out (string Path, DocumentPlace Place) entry));
        Assert.Equal(@"C:\p\b.amplet", entry.Path);
        Assert.Equal(Somewhere, entry.Place);
        Assert.True(closed.TryPop(_ => false, out entry));
        Assert.Equal(@"C:\p\a.amplet", entry.Path);
        Assert.False(closed.TryPop(_ => false, out _));
    }

    [Fact]
    public void A_file_that_is_open_again_is_skipped_and_a_file_closed_twice_is_kept_once()
    {
        ClosedDocuments closed = new();
        closed.Push(@"C:\p\a.amplet", default);
        closed.Push(@"C:\p\b.amplet", default);
        closed.Push(@"C:\p\A.AMPLET", Somewhere);   // closed again (another case of the same path): it moves up, once
        Assert.Equal(2, closed.Count);
        Assert.True(closed.TryPop(p => p.EndsWith("A.AMPLET", StringComparison.Ordinal), out (string Path, DocumentPlace Place) entry));
        Assert.Equal(@"C:\p\b.amplet", entry.Path);
        Assert.Equal(0, closed.Count);
    }

    [Fact]
    public void The_stack_keeps_at_most_its_capacity()
    {
        ClosedDocuments closed = new();
        for (int i = 0; i < ClosedDocuments.Capacity + 5; i++) closed.Push($@"C:\p\{i}.amplet", default);
        Assert.Equal(ClosedDocuments.Capacity, closed.Count);
        Assert.True(closed.TryPop(_ => false, out (string Path, DocumentPlace Place) newest));
        Assert.Equal($@"C:\p\{ClosedDocuments.Capacity + 4}.amplet", newest.Path);
    }

    [Fact]
    public void The_open_files_list_shows_the_one_used_last_first_then_the_tab_order()
    {
        string[] open = ["a.amplet", "b.amplet", "c.amplet", "d.amplet"];
        IReadOnlyList<string> shown = ActivationOrder.Rank(open, string.Empty, ["c.amplet", "a.amplet", "gone.amplet"]);
        Assert.Equal(["c.amplet", "a.amplet", "b.amplet", "d.amplet"], shown);
    }

    [Fact]
    public void Typing_filters_the_open_files()
    {
        string[] open = ["songs/bass.amplet", "songs/drums.amplet", "kit/snare.ampletx"];
        IReadOnlyList<string> shown = ActivationOrder.Rank(open, "drum", []);
        Assert.Equal(["songs/drums.amplet"], shown);
    }

    [Fact]
    public void Activation_order_moves_a_touched_file_up_and_forgets_a_closed_one()
    {
        ActivationOrder order = new();
        order.Touch(@"C:\p\a");
        order.Touch(@"C:\p\b");
        order.Touch(@"C:\P\A");
        Assert.Equal([@"C:\P\A", @"C:\p\b"], order.Paths);
        order.Forget(@"c:\p\b");
        Assert.Equal([@"C:\P\A"], order.Paths);
    }

    [Theory]
    [InlineData("song.amplet", true)]
    [InlineData("songs/intro.amplet", true)]
    [InlineData("../outside.amplet", false)]
    [InlineData("a/../../outside.amplet", false)]
    [InlineData(@"a\..\..\outside.amplet", false)]
    [InlineData(@"C:\Windows\win.ini", false)]
    [InlineData("C:relative.amplet", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData(@"\\server\share\x.amplet", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void Only_relative_shapes_are_remembered(string path, bool kept) => Assert.Equal(kept, DocumentSettings.IsRelativeShape(path));

    [Fact]
    public void Remembered_tabs_survive_a_save_and_bad_entries_are_dropped_at_load()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-tabs-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(folder, "settings.json");
        try
        {
            StudioSettings settings = new();
            settings.Documents.LastProject = Path.Combine(folder, "project");
            settings.Documents.LastTabs =
            [
                new OpenTabState { Path = "song.amplet", Caret = 12, Top = 80, View = 1, Active = true },
                new OpenTabState { Path = "../escape.amplet" },
                new OpenTabState { Path = "kit/snare.ampletx", Caret = -5, Top = double.NaN, View = 99 },
                new OpenTabState { Path = "SONG.amplet" },
            ];
            Assert.True(settings.Save(file));
            StudioSettings read = StudioSettings.Load(file);
            Assert.True(read.Documents.ReopenLast);
            Assert.True(read.Documents.PreviewTab);
            Assert.Equal(settings.Documents.LastProject, read.Documents.LastProject);
            Assert.Equal(["song.amplet", "kit/snare.ampletx"], read.Documents.LastTabs.Select(t => t.Path));
            OpenTabState song = read.Documents.LastTabs[0];
            Assert.Equal(new DocumentPlace(12, 80, 0, 1), song.Place);
            Assert.True(song.Active);
            Assert.Equal(new DocumentPlace(0, 0, 0, 16), read.Documents.LastTabs[1].Place);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("relative/project")]
    [InlineData("")]
    public void A_project_that_is_not_a_full_path_is_not_reopened(string project)
    {
        DocumentSettings documents = new() { LastProject = project };
        documents.Normalize();
        Assert.Equal(string.Empty, documents.LastProject);
    }

    [Fact]
    public void The_new_shortcuts_read_and_clash_with_nothing_in_either_profile()
    {
        Assert.Equal("Ctrl+Shift+T", KeyMap.DefaultFor(KeyMap.ProfileVisualStudio, "reopen-closed"));
        Assert.Equal("Ctrl+Alt+Down", KeyMap.DefaultFor(KeyMap.ProfileFlStudio, "open-files"));
        foreach (string profile in new[] { KeyMap.ProfileVisualStudio, KeyMap.ProfileFlStudio })
        {
            Assert.DoesNotContain(KeyMap.Conflicts(null, profile), c => c.First.Id is "reopen-closed" or "open-files" || c.Second.Id is "reopen-closed" or "open-files");
        }
    }
}
