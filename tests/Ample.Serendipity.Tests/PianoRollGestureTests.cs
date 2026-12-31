using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The gestures, the snap and the layers of the piano roll without a mouse; the same with a real mouse is in RollNectarUiTests.</summary>
public sealed class PianoRollGestureTests
{
    private const string Four = "1:0:0.5:60:96 1:1:0.5:60:96 1:2:0.5:60:96 1:3:0.5:60:96";

    private static void Sta(Action work)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static PianoRollView Laid(string notes, out List<string> changes, bool full = true)
    {
        PianoRollView roll = new() { Width = 900, Height = 420, FullGestures = full };
        List<string> seen = [];
        roll.NotesChanged += seen.Add;
        roll.Show(notes, 4, 4);
        Grid host = new() { Width = 900, Height = 420, Children = { roll } };
        host.Measure(new Size(900, 420));
        host.Arrange(new Rect(0, 0, 900, 420));
        host.UpdateLayout();
        changes = seen;
        return roll;
    }

    [Fact]
    public void A_fast_wipe_takes_every_note_on_its_line_as_one_change() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen);
        roll.StartErase(roll.GridSpot(0.1, 60));
        roll.LaneDrag(roll.GridSpot(3.2, 60));   // one move over all four
        Assert.Empty(seen);
        roll.LaneUp(roll.GridSpot(3.2, 60));
        Assert.Equal([string.Empty], seen);
    });

    [Fact]
    public void For_a_person_who_chose_plain_a_right_click_takes_one_note_and_a_drag_no_more() => Sta(() =>
    {
        Assert.False(new PianoRollView().FullGestures);   // the roll alone starts plain; the Studio gives it the behaviour, which is full in both workflows
        Assert.Equal("full", Workflow.ValueOf("roll.gestures", null, new Dictionary<string, string>()));
        Assert.Equal("full", Workflow.ValueOf("roll.gestures", Workflow.Nectar, new Dictionary<string, string>()));
        Assert.Equal("plain", Workflow.ValueOf("roll.gestures", null, new Dictionary<string, string> { ["roll.gestures"] = "plain" }));
        PianoRollView roll = Laid(Four, out List<string> seen, full: false);
        roll.StartErase(roll.GridSpot(0.1, 60));
        Assert.Equal(["1:1:0.5:60:96 1:2:0.5:60:96 1:3:0.5:60:96"], seen);
        roll.LaneDrag(roll.GridSpot(3.2, 60));
        roll.LaneUp(roll.GridSpot(3.2, 60));
        Assert.Equal(3, roll.AllNotes.Count);
        Assert.Equal(roll.GridBeats, roll.NextLength);
    });

    [Fact]
    public void Esc_during_a_wipe_puts_the_notes_back_and_writes_nothing() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen);
        roll.StartErase(roll.GridSpot(0.1, 60));
        roll.LaneDrag(roll.GridSpot(3.2, 60));
        roll.LaneCancel();
        Assert.Empty(seen);
        Assert.Equal(4, roll.AllNotes.Count);
    });

    [Fact]
    public void A_wipe_in_a_read_only_roll_takes_nothing_and_asks_whether_to_edit() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen);
        int asked = 0;
        roll.EditWanted += () => asked++;
        roll.ReadOnly = true;
        roll.StartErase(roll.GridSpot(0.1, 60));
        Assert.Equal((4, 1), (roll.AllNotes.Count, asked));
        Assert.Empty(seen);
    });

    [Fact]
    public void Without_a_choice_the_grid_is_a_sixteenth_and_a_choice_sets_it()
    {
        Assert.Equal(["Line", "Step", "1/2 step", "1/3 step", "Beat", "1/2 beat", "1/3 beat", "Bar", "None (hold Alt)"], RollSnap.Choices.Select(c => c.Name));
        Assert.Equal(0.25, RollSnap.Beats("something else", 4, 40));
        Assert.Equal(3.5, RollSnap.Beats(RollSnap.Bar, 3.5, 40));
        Assert.Equal(1.0 / 8, RollSnap.Beats(RollSnap.Line, 4, 60), 9);   // 7.5 pixels apart; a 1/64 beat line would be under one pixel
        Assert.Equal("beat", RollSnap.Next("third-step", 1).Id);
        Assert.Equal(RollSnap.None, RollSnap.Next(RollSnap.None, 1).Id);
        Assert.Equal(1.0 / 6, RollSnap.Coarser(1.0 / 12), 9);
        Assert.Equal(1, RollSnap.Coarser(1.0 / 3), 9);   // two thirds of a beat is no line of the grid
        Sta(() =>
        {
            PianoRollView roll = new();
            Assert.Equal(0.25, roll.GridBeats);
            roll.UseSnap("third-beat");
            Assert.Equal(1.0 / 3, roll.GridBeats, 9);
        });
    }

    [Fact]
    public void Quantize_uses_the_chosen_grid() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0.3:0.25:60:96 1:0.7:0.25:60:96", out List<string> seen);
        roll.UseSnap("third-beat");
        Assert.True(roll.RunCommand("roll-quantize"));
        Assert.Equal(["1:0.333333:0.25:60:96 1:0.666667:0.25:60:96"], seen);
    });

    [Fact]
    public void Repeating_twice_puts_a_bar_with_a_rest_at_its_end_on_the_same_places_of_bars_2_and_3() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:0.5:60:96 1:1:0.5:62:96 1:2:0.5:64:96", out List<string> seen);
        roll.SelectAll();
        Assert.True(roll.RunCommand("roll-duplicate"));
        Assert.True(roll.RunCommand("roll-duplicate"));   // the copy is chosen, so the next one follows it
        Assert.Equal([0, 1, 2, 4, 5, 6, 8, 9, 10], roll.AllNotes.Select(n => n.Start).Order());
        Assert.Equal(2, seen.Count);
        PianoRollView plain = Laid("1:0:0.5:60:96 1:1:0.5:62:96 1:2:0.5:64:96", out _, full: false);
        plain.SelectAll();
        Assert.True(plain.RunCommand("roll-duplicate"));
        Assert.Equal([0, 1, 2, 2.5, 3.5, 4.5], plain.AllNotes.Select(n => n.Start).Order());   // who never chose: right behind the last note, as before
    });

    [Fact]
    public void A_scale_has_its_rows_and_its_names_in_both_lists()
    {
        RollScale minor = RollScale.Parse("\"a:minor\"")!;
        Assert.Equal([0, 2, 4, 5, 7, 9, 11], Enumerable.Range(0, 12).Where(minor.Has));   // C D E F G A B
        Assert.True(minor.IsRoot(69));
        Assert.Equal(("A minor", "a:minor", "minor"), (minor.Name, minor.Text, minor.KeyboardName));
        Assert.Equal("minor pentatonic", RollScale.Parse("bb:pentatonic-minor")!.KeyboardName);
        Assert.Equal(10, RollScale.Parse("bb:pentatonic-minor")!.Root);
        Assert.Null(RollScale.Parse("c:locrian")!.KeyboardName);
        Assert.Null(RollScale.Parse("none"));
        Assert.Null(RollScale.Parse("h:major"));
    }

    [Fact]
    public void Grey_notes_stand_on_the_bar_where_they_sound_beside_the_open_clip()
    {
        const string Song = "composition \"ghosts\" { ample 4 }\n\n"
            + "midi-clip lead at 5 for 4 {\n  notes 1:0:1:72:96\n}\n\n"
            + "midi-clip bass at 1 for 8 {\n  notes \"1:0:1:36:96 5:2:1:38:96 5:3:1:40:96;tie=1 6:0:1:40:96;tie=1\"\n}\n\n"
            + "midi-clip later at 20 for 2 {\n  notes 1:0:1:50:96\n}\n";
        AmpleDocument doc = Parser.Parse(Song, Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        IReadOnlyList<GhostNote> found = RollGhosts.Of(doc, "lead", b => b.Parameters.Last(p => p.Name == "notes").Value);
        Assert.Equal([new GhostNote(2, 1, 38, "bass"), new GhostNote(3, 2, 40, "bass")], found);   // bar 5 of bass is bar 1 of lead; bar 20 does not meet it
    }

    [Fact]
    public void Grey_notes_stand_behind_the_bars_that_the_open_clip_hides_and_without_those_of_their_own_clip()
    {
        const string Song = "composition \"ghosts\" { ample 4 }\n\n"
            + "midi-clip lead at 5 for 4 {\n  offset -2bars\n  notes 1:0:1:72:96\n}\n\n"
            + "midi-clip bass at 5 for 4 {\n  offset -1bars\n  notes \"1:0:1:36:96 2:2:1:38:96\"\n}\n";
        AmpleDocument doc = Parser.Parse(Song, Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        Assert.Equal([new GhostNote(10, 1, 38, "bass")], RollGhosts.Of(doc, "lead", b => ClipWindow.Seen(doc.Project, b)));   // bar 5 of the song is bar 3 of the roll of lead
    }

    [Fact]
    public void The_snap_is_kept_and_an_unknown_one_is_a_sixteenth()
    {
        StudioSettings settings = new();
        Assert.Equal(RollSnap.Step, settings.Roll.Snap);
        settings.Roll.Snap = "third-beat";
        settings.Roll.Normalize();
        Assert.Equal("third-beat", settings.Roll.Snap);
        settings.Roll.Snap = "no such grid";
        settings.Roll.Normalize();
        Assert.Equal(RollSnap.Step, settings.Roll.Snap);
    }
}
