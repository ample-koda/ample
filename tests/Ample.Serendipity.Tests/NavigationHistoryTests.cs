using System.IO;
using System.Windows;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>Back and Forward: the side buttons of the mouse, Alt+Left and Alt+Right.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class NavigationHistoryTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip c at 1 for 4 {\n  notes 1:1 C4 1/4\n}\n\n"
        + "synth pad at 1 for 4 {\n  from c.notes -> notes\n}\n\nmaster out {\n  from pad.audio -> audio\n}\n";

    private readonly object song = new(), other = new();

    private static bool Always(NavPlace place) => true;

    private NavPlace At(int view, string? block = null) => new(song, view, block, null);

    [Fact]
    public void From_the_rack_to_the_notes_back_and_forward_again()
    {
        NavigationHistory history = new();
        history.Visit(At(6, "sophie"));
        history.Visit(At(3, "melody"));
        Assert.Equal(At(6, "sophie"), history.Back(Always));
        Assert.Null(history.Back(Always));
        Assert.Equal(At(3, "melody"), history.Forward(Always));
        Assert.Null(history.Forward(Always));
    }

    [Fact]
    public void A_place_that_is_gone_is_passed_over()
    {
        NavigationHistory history = new();
        history.Visit(At(0));
        history.Visit(At(3, "gone"));
        history.Visit(At(0));
        history.Visit(new NavPlace(other, 0, null, null));
        history.Visit(At(1));
        bool IsThere(NavPlace p) => p.Block != "gone" && !ReferenceEquals(p.Document, other);
        Assert.Equal(At(0), history.Back(IsThere));
        Assert.Null(history.Back(IsThere));   // the first Blocks is the same place as the one that shows
        Assert.Equal(At(1), history.Forward(IsThere));
    }

    [Fact]
    public void A_new_place_ends_the_way_forward_and_another_choice_in_a_view_is_no_new_place()
    {
        NavigationHistory history = new();
        history.Visit(At(0, "a"));
        history.Visit(At(0, "b"));
        history.Visit(At(4));
        Assert.Equal(At(0, "b"), history.Back(Always));
        history.Visit(At(1));
        Assert.Null(history.Forward(Always));
        Assert.Equal(At(0, "b"), history.Back(Always));
    }

    [Fact]
    public void A_closed_file_is_forgotten_and_the_list_does_not_grow_on()
    {
        NavigationHistory history = new();
        history.Visit(new NavPlace(other, 0, null, null));
        for (int i = 0; i < 500; i++) history.Visit(At(i % 2));
        int steps = 0;
        while (history.Back(Always) is not null) steps++;
        Assert.Equal(NavigationHistory.Most, steps);
        history.Forget(d => !ReferenceEquals(d, song));
        Assert.Null(history.Current);
        Assert.Null(history.Forward(Always));
    }

    [Fact]
    public void The_keys_go_back_and_forward()
    {
        Assert.Equal("go-back", KeyMap.CommandFor(null, new KeyChord(Key.Left, ModifierKeys.Alt), KeyMap.ProfileVisualStudio)?.Id);
        Assert.Equal("go-forward", KeyMap.CommandFor(null, new KeyChord(Key.Right, ModifierKeys.Alt), KeyMap.ProfileFlStudio)?.Id);
    }

    [Fact]
    public async Task A_song_shows_its_notes_again_and_refuses_a_block_and_a_group_that_are_gone()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-nav-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "t.amplet"), Song);
                Window window = new() { Width = 900, Height = 600, Content = doc, ShowActivated = false };
                window.Show();
                try
                {
                    WpfThread.PumpUntilChecked(doc);
                    doc.SelectBlock("c");
                    doc.ViewIndex = 3;
                    NavPlace notes = doc.Here;
                    doc.SelectBlock("pad");
                    doc.ViewIndex = 0;
                    Assert.True(doc.CanShow(notes));
                    doc.ShowAgain(notes);
                    Assert.Equal(notes, doc.Here);
                    Assert.False(doc.CanShow(notes with { Block = "gone" }));
                    Assert.False(doc.CanShow(notes with { View = 0, Group = "gone" }));
                    Assert.False(doc.CanShow(notes with { View = 99 }));
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }
}
