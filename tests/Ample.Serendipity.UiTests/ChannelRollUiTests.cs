using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>The piano roll of a channel of the sequencer with a real mouse: it is the roll of a clip, over a row of the sequence, so a note crosses the bar line and one sweep wipes.</summary>
[StudioCloses]
public sealed class ChannelRollUiTests
{
    private const double KeysWidth = 68, RulerHeight = 22, LaneHeight = 80, RowHeight = 16, PixelsPerBeat = 40;

    private const string Sequence = "sequencer 1\nchannel lead notes\nchannel pad gm program=4\npattern a bars=2\n"
        + "  lead 1:0:1:66:96 1:2:1:66:96\n  pad 1:0:4:66:96\nplaylist\n  clip a track=1 at=1 for=2\n";

    private const string Song = "composition \"channel roll\" { ample 4  tempo 120  master-seed 3 }\n\n"
        + "sequencer beat at 1 for 2 {\n  file \"beat.ampleseq\"\n}\n\nmaster master {\n  from beat.audio -> audio\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    private static void InRoll(Action<StudioApp, AutomationElement> work)
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        first.CloseApp();
        string project = Path.Combine(first.ScratchFolder, "project");
        File.WriteAllText(Path.Combine(project, "song.amplet"), Song);
        File.WriteAllText(Path.Combine(project, "beat.ampleseq"), Sequence);
        first.ChooseOwn("roll.gestures", "full");
        using StudioApp studio = StudioApp.Start(first.ScratchFolder);
        studio.WaitForTab("song.amplet");
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("file:beat.ampleseq")), Wait, Poll).Result).Patterns.Invoke.Pattern.Invoke();
        studio.WaitForTab("beat.ampleseq");
        AutomationElement rack = studio.WaitFor("Channel rack");
        Rectangle place = rack.BoundingRectangle;
        studio.Click(new Point(place.Left + 60, place.Top + 15), MouseButton.Right);   // the card of lead, the first channel
        studio.Need(Retry.WhileNull(() => studio.FindMenuItem("Piano roll"), Wait, Poll).Result).AsMenuItem().Invoke();
        AutomationElement window = studio.Need(Retry.WhileNull(() => studio.FindAnywhere("Piano roll of lead in a"), Wait, Poll).Result);
        work(studio, studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByClassName("PianoRollView")), Wait, Poll).Result));
    }

    // the roll opens with the middle of its notes (66) in the middle of the grid
    private static Point Spot(AutomationElement roll, double beat, int pitch)
    {
        Rectangle r = roll.BoundingRectangle;
        double grid = r.Height - RulerHeight - LaneHeight, y = RulerHeight + ((66 - pitch) * RowHeight) + (grid / 2) + (RowHeight / 2);
        return new Point((int)(r.Left + KeysWidth + (beat * PixelsPerBeat)), (int)(r.Top + y));
    }

    private static void Saved(StudioApp studio, Func<string, bool> holds)
    {
        string last = string.Empty;
        bool found = Retry.WhileFalse(() => holds(last = StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "beat.ampleseq"))), Wait, Poll, ignoreException: true).Result;
        UiAssert.True(found, "beat.ampleseq: " + last);
    }

    [RealInputUiFact]
    public void A_note_goes_over_the_bar_line_the_window_says_what_that_is_and_undo_takes_it_back() => InRoll((studio, roll) =>
    {
        studio.Drag(Spot(roll, 2.95, 66), Spot(roll, 6, 66));   // the right edge of the second note, to half of bar 2
        Saved(studio, text => text.Contains("lead 1:0:1:66:96 1:2:2:66:96;tie=0 2:0:2:66:96;tie=0", StringComparison.Ordinal));
        AutomationElement said = studio.Need(Retry.WhileNull(() => studio.FindAnywhere(
            "A note over a bar line is written as tied notes. lead strikes it again at the bar line: only a General MIDI channel holds it."), Wait, Poll).Result);
        Assert.False(said.IsOffscreen);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Saved(studio, text => text.Contains("lead 1:0:1:66:96 1:2:1:66:96\n", StringComparison.Ordinal));
    });

    [RealInputUiFact]
    public void One_sweep_of_the_right_button_wipes_the_notes_it_passes() => InRoll((studio, roll) =>
    {
        studio.Sweep(Spot(roll, 0.2, 66), Spot(roll, 3.2, 66), MouseButton.Right);
        Saved(studio, text => !text.Contains("  lead ", StringComparison.Ordinal) && text.Contains("  pad 1:0:4:66:96", StringComparison.Ordinal));   // the grey notes of pad stay
    });
}
