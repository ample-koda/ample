using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// NT19 part 2 through the real window: the chord keys of the piano roll (Alt+Up inversion, Alt+2 drop 2) change the clip text, one Undo takes each
/// back, and the read-only roll of a pipeline refuses them. Both are skipped: simulated Alt keys are not reliably handled on the VM; the command and the key map are tested in
/// RollChordCommandTests and RollKeysTests. The roll is a drawn control, so the keys are real key presses; each one is sent only after a check that the
/// window in front belongs to the Studio (StudioApp.BringToFront). The text is read from the saved file.
/// </summary>
public sealed class RollChordKeysUiTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    private const string Chord = "1:0:1:60:100 1:0:1:64:100 1:0:1:67:100";

    private const string Song = "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"" + Chord + "\"\n}\n\nmidi-clip b at 2 for auto {\n  notes a.notes |> transpose(+12)\n}\n";

    private static StudioApp Prepared()
    {
        StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);
        return StudioApp.Start(scratch);
    }

    private static AutomationElement OpenRoll(StudioApp studio, string block)
    {
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock(block);
        // Select() may not switch the tab at once: try again until the tab says selected
        UiAssert.True(Retry.WhileFalse(() =>
        {
            TabItem tab = studio.WaitFor("Piano roll").AsTabItem();
            tab.Select();
            return tab.IsSelected;
        }, Patience, Poll).Result, "the Piano roll view was not selected");
        return Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PianoRollView")), Patience, Poll).Result
            ?? throw new TimeoutException("no piano roll" + studio.Dump());
    }

    // the roll takes the focus, the Studio must be in front, then the keys go (held keys first)
    private static void Keys(StudioApp studio, AutomationElement roll, VirtualKeyShort key, params VirtualKeyShort[] held)
    {
        roll.Focus();
        if (!studio.BringToFront()) throw new InvalidOperationException("the Studio is not the window in front: no key is sent");
        if (held.Length == 0) Keyboard.Type(key);
        else Keyboard.TypeSimultaneously([.. held, key]);
        Wait.UntilInputIsProcessed();
    }

    private static string Saved(StudioApp studio)
    {
        studio.Menu("File", "Save");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Patience, Poll).Result);
        return File.ReadAllText(Path.Combine(studio.ProjectFolder, "song.amplet"));
    }

    // one chord action from the saved song: the clip text is the expected chord, and one Undo gives the saved song back
    private static void Action(StudioApp studio, AutomationElement roll, string expected, VirtualKeyShort key, params VirtualKeyShort[] held)
    {
        string before = File.ReadAllText(Path.Combine(studio.ProjectFolder, "song.amplet"));
        Keys(studio, roll, VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL);   // select the chord (all notes of the clip)
        Keys(studio, roll, key, held);
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Patience, Poll).Result);
        string after = Saved(studio);
        UiAssert.True(after.Contains("notes \"" + expected + "\"", StringComparison.Ordinal), after);

        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Patience, Poll).Result);
        Assert.Equal(before, Saved(studio));
    }

    [UiFact(Skip = "Simulated Alt keys are not reliably handled on the VM (Alt+Up reached the focused roll unhandled); RollChordCommandTests and RollKeysTests cover it")]
    public void The_chord_keys_change_the_clip_and_one_Undo_takes_each_back()
    {
        using StudioApp studio = Prepared();
        AutomationElement roll = OpenRoll(studio, "a");
        Action(studio, roll, "1:0:1:64:100 1:0:1:67:100 1:0:1:72:100", VirtualKeyShort.UP, VirtualKeyShort.ALT);   // inversion up: 60 goes to 72
        Action(studio, roll, "1:0:1:52:100 1:0:1:60:100 1:0:1:67:100", VirtualKeyShort.KEY_2, VirtualKeyShort.ALT);   // drop 2: 64 goes to 52
        // open (Alt+Shift+Up) is not sent here: a simulated Shift+arrow reaches WPF without Shift on the VM (2 runs); RollKeysTests maps the key,
        // RollChordCommandTests runs the command
    }

    [UiFact(Skip = "Simulated Alt keys are not reliably handled on the VM (Alt+Up reached the focused roll unhandled); RollChordCommandTests and RollKeysTests cover it")]
    public void The_read_only_roll_of_a_pipeline_refuses_a_chord_key()
    {
        using StudioApp studio = Prepared();
        AutomationElement roll = OpenRoll(studio, "b");
        Keys(studio, roll, VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL);
        Keys(studio, roll, VirtualKeyShort.UP, VirtualKeyShort.ALT);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("made by a pipeline", StringComparison.Ordinal), Patience, Poll).Result, studio.StatusText());
        Assert.NotNull(studio.DocumentTab("song.amplet"));   // nothing was written
        Assert.Equal(Song, File.ReadAllText(Path.Combine(studio.ProjectFolder, "song.amplet")));
    }
}
