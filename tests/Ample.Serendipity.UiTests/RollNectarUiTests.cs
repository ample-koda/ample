using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>The piano roll with a real mouse and keyboard: a note over the bar line, the wipe, the copy with Shift, the snap button and the question over chords.</summary>
[StudioCloses]
public sealed class RollNectarUiTests
{
    private const double KeysWidth = 68, RulerHeight = 22, RowHeight = 16, PixelsPerBeat = 40;
    private static readonly double[] Thirds = [4.1, 4.5, 4.8];   // a place inside each third of the first beat of bar 2

    private const string Song = "composition \"nectar roll\" { ample 4  tempo 120  master-seed 3 }\n\n"
        + "midi-clip tune at 1 for 4 {\n  notes \"1:0:1:66:96 1:2:1:66:96\"\n}\n\n"
        + "midi-clip pads at 1 for 4 {\n  chords \"Am F C G\"\n}\n\n"
        + "synth lead {\n  from tune.notes -> notes\n}\n\nmaster master {\n  from lead.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    // the song in a project of its own; the first Studio is kept until the end, because it removes the scratch folder when it goes
    private static void InSong(Action<StudioApp> work)
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        first.CloseApp();
        File.WriteAllText(Path.Combine(first.ScratchFolder, "project", "song.amplet"), Song);
        first.ChooseOwn("roll.gestures", "full");   // Shift copies and the right button wipes, as in the Nectar workflow
        using StudioApp studio = StudioApp.Start(first.ScratchFolder);
        studio.WaitForTab("song.amplet");
        work(studio);
    }

    private static AutomationElement Roll(StudioApp studio, string block)
    {
        studio.ChooseBlock(block);
        studio.ViewTab("Piano roll").Select();
        return studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PianoRollView")), Wait, Poll).Result);
    }

    // the roll opens with the middle of its notes (66) in the middle of the grid
    private static Point Spot(AutomationElement roll, double beat, int pitch, int middle = 66)
    {
        Rectangle r = roll.BoundingRectangle;
        double scale = 1, laneHeight = 80, grid = r.Height - RulerHeight - laneHeight;
        double y = RulerHeight + ((127 - pitch) * RowHeight) - (((127 - middle) * RowHeight) - (grid / 2)) + (RowHeight / 2);
        return new Point((int)(r.Left + ((KeysWidth + (beat * PixelsPerBeat)) * scale)), (int)(r.Top + (y * scale)));
    }

    // Ctrl+S, then the clip as it is in the file, once it holds what is expected
    private static void Saved(StudioApp studio, string clip, Func<string, bool> holds)
    {
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        string last = string.Empty;
        bool found = Retry.WhileFalse(() => holds(last = ClipText(studio, clip)), Wait, Poll, ignoreException: true).Result;   // the file may be in the middle of its write
        UiAssert.True(found, clip + " in the file: " + last);
    }

    private static string ClipText(StudioApp studio, string clip)
    {
        string text = StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "song.amplet"));
        int from = text.IndexOf("midi-clip " + clip, StringComparison.Ordinal);
        return text[from..text.IndexOf('}', from)];
    }

    private static Func<string, bool> With(params string[] parts) => text => parts.All(part => text.Contains(part, StringComparison.Ordinal));

    [RealInputUiFact]
    public void A_note_is_drawn_over_the_bar_line_and_one_undo_takes_it_back() => InSong(studio =>
    {
        AutomationElement roll = Roll(studio, "tune");
        studio.Drag(Spot(roll, 2.95, 66), Spot(roll, 6, 66));   // the right edge of the second note, to half of bar 2
        Saved(studio, "tune", With("1:2:2:66:96;tie=0", "2:0:2:66:96;tie=0"));
        studio.Picture(studio.Main, "roll-nectar-over-the-bar-line");
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Saved(studio, "tune", With("1:0:1:66:96 1:2:1:66:96"));   // one undo
    });

    [RealInputUiFact]
    public void The_right_button_wipes_notes_and_one_undo_brings_them_back() => InSong(studio =>
    {
        AutomationElement roll = Roll(studio, "tune");
        studio.Sweep(Spot(roll, 0.3, 66), Spot(roll, 2.6, 66), MouseButton.Right);
        Saved(studio, "tune", text => !text.Contains(":66:", StringComparison.Ordinal));
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Saved(studio, "tune", With("1:0:1:66:96 1:2:1:66:96"));   // one undo
    });

    [RealInputUiFact]
    public void Shift_and_a_drag_copies_a_note_and_a_click_with_Shift_changes_nothing() => InSong(studio =>
    {
        AutomationElement roll = Roll(studio, "tune");
        studio.WhileHeld(VirtualKeyShort.SHIFT, () =>
        {
            studio.Click(Spot(roll, 0.65, 66), MouseButton.Left);   // not where the drag starts: that would be a double click, which opens the window of the note
            studio.Drag(Spot(roll, 0.4, 66), Spot(roll, 1.4, 68));
        });
        Saved(studio, "tune", With("1:0:1:66:96 1:1:1:68:96 1:2:1:66:96"));
    });

    [RealInputUiFact]
    public void Three_clicks_on_the_triplet_grid_fill_a_beat() => InSong(studio =>
    {
        AutomationElement roll = Roll(studio, "tune");
        studio.Need(studio.Main.FindFirstDescendant(studio.By.ByAutomationId("RollSnap"))).AsButton().Invoke();
        studio.Need(Retry.WhileNull(() => studio.FindAnywhere("1/3 beat, 1/8 T"), Wait, Poll).Result).AsMenuItem().Invoke();
        foreach (double beat in Thirds) studio.Click(Spot(roll, beat, 64), MouseButton.Left);
        Saved(studio, "tune", With("2:0:0.333333:64:96 2:0.333333:0.333334:64:96 2:0.666667:0.333333:64:96"));
    });

    [RealInputUiFact]
    public void A_click_in_notes_made_by_chords_asks_and_one_button_makes_them_editable() => InSong(studio =>
    {
        AutomationElement roll = Roll(studio, "pads");
        Rectangle r = roll.BoundingRectangle;
        studio.Click(new Point(r.Left + 300, r.Top + 40), MouseButton.Left);
        AutomationElement edit = studio.Need(Retry.WhileNull(() => studio.FindAnywhere("Turn into notes and edit"), Wait, Poll).Result);
        studio.Picture(studio.Main, "roll-nectar-chords-question");
        edit.AsButton().Invoke();
        Saved(studio, "pads", text => text.Contains("notes ", StringComparison.Ordinal) && !text.Contains("chords", StringComparison.Ordinal));
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Saved(studio, "pads", With("chords \"Am F C G\""));   // one undo gives the chords back
    });
}
