using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>Slides in the piano roll, and the colour of its notes.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class RollSlideTests
{
    private static RollItem Note(double start, double length, int pitch, bool slide = false, string voice = "") =>
        new(start, length, pitch, 100, slide ? ";slide=1" : string.Empty, voice);

    [Fact]
    public void The_selection_becomes_slides_and_back_and_without_one_nothing_changes()
    {
        RollPick[] notes = [new(Note(0, 4, 60), false), new(Note(1, 1, 67) with { Marks = ";pan=20" }, true), new(Note(2, 1, 64, true), true)];
        IReadOnlyList<RollPick> made = RollTools.Slide(notes);
        Assert.Equal(["", ";pan=20;slide=1", ";slide=1"], made.Select(p => p.Note.Marks));   // one was a slide already: all of them are now
        Assert.Equal(["", ";pan=20", ""], RollTools.Slide(made).Select(p => p.Note.Marks));
        Assert.Equal(["", ";pan=20", ";slide=1"], RollTools.Slide([.. notes.Select(n => n with { Selected = false })]).Select(p => p.Note.Marks));
    }

    [Fact]
    public void A_slide_is_heard_only_while_a_note_of_its_voice_sounds()
    {
        Assert.Equal(0, RollTools.SilentSlides([Note(0, 2, 60), Note(1, 2, 67, true), Note(3, 1, 64, true)]));   // the first slide makes the note longer
        Assert.Equal(1, RollTools.SilentSlides([Note(0, 1, 60), Note(1.5, 1, 67, true)]));
        Assert.Equal(1, RollTools.SilentSlides([Note(0, 1, 67, true), Note(1, 1, 60)]));
        Assert.Equal(1, RollTools.SilentSlides([Note(0, 4, 60), Note(1, 1, 67, true, ":1")]));   // another channel
        Assert.Equal(0, RollTools.SilentSlides([Note(0, 1, 67, true), Note(0, 1, 60)]));
    }

    [Fact]
    public async Task The_roll_and_its_window_have_the_colour_of_the_instrument_that_plays_the_clip()
    {
        const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip n at 1 for 4 {\n  notes 1:0:1:60:90\n}\n"
            + "synth a at 1 for 4 {\n  tint \"orange\"\n  from n.notes -> notes\n}\nmaster out {\n  from a.audio -> audio\n}\n";
        string folder = Path.Combine(Path.GetTempPath(), "ample-rolltint-" + Guid.NewGuid().ToString("N"));
        using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder))
        {
            WpfThread.Run(() =>
            {
                using InTheme metal = new(StudioTheme.Metal);
                SongDocument document = new(session, session.FirstSong, Song);
                Window window = new() { Width = 900, Height = 600, Content = document, ShowActivated = false };
                window.Show();
                try
                {
                    WpfThread.PumpUntil(() => document.Parsed is not null, 0);
                    document.SelectBlock("n");
                    document.OpenRollWindow(window, activate: false);
                    PianoRollView[] rolls = [document.ToolRoll, Find<PianoRollView>(document.RollWindow!)!];
                    Assert.NotSame(rolls[0], rolls[1]);
                    Assert.All(rolls, r => Assert.Equal(document.GroupColours.TintOf("a"), r.Tint));
                    Assert.NotNull(rolls[1].Tint);
                }
                finally
                {
                    document.RollWindow?.Close();
                    window.Close();
                    document.Close();
                }
            });
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private static T? Find<T>(DependencyObject from)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, i);
            if ((child as T ?? Find<T>(child)) is { } found) return found;
        }

        return null;
    }

    [Fact]
    public void The_command_writes_the_mark_and_says_what_is_not_heard() => WpfThread.Run(() =>
    {
        PianoRollView roll = new() { Width = 700, Height = 420, PlayedBy = () => "synth", FullGestures = false };
        List<string> written = [];
        List<string?> said = [];
        roll.NotesChanged += written.Add;
        roll.StatusLine += said.Add;
        roll.Show("1:0:2:60:96 1:1:1:67:96", RollBars.Of(4), 4);
        Grid host = new() { Width = 700, Height = 420, Children = { roll } };
        host.Measure(new Size(700, 420));
        host.Arrange(new Rect(0, 0, 700, 420));
        host.UpdateLayout();

        Assert.False(roll.RunCommand("roll-slide"));
        Assert.Equal("No notes selected for a slide", said[^1]);
        roll.Press(roll.GridSpot(1.5, 67), System.Windows.Input.MouseButton.Left, 1);   // a press on a note chooses it
        roll.LaneUp(roll.GridSpot(1.5, 67));
        Assert.True(roll.RunCommand("roll-slide"));
        Assert.Contains("1:1:1:67:96;slide=1", written[^1], StringComparison.Ordinal);
        Assert.Contains("1:0:2:60:96", written[^1], StringComparison.Ordinal);
        Assert.Equal("1 slide", said[^1]);
        host.UpdateLayout();   // the ramp is drawn
        Assert.True(roll.RunCommand("roll-slide"));
        Assert.DoesNotContain("slide", written[^1], StringComparison.Ordinal);
        roll.PlayedBy = () => "piano";
        Assert.True(roll.RunCommand("roll-slide"));
        Assert.Equal("1 slide, but a piano block has no slides", said[^1]);
    });
}
