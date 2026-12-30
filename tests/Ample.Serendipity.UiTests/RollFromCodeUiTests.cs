using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// Open in Piano Roll from the code (owner, 2026-12-17), through the real window: Ctrl+Alt+P with the caret in a midi-clip opens the piano roll window on that clip;
/// in a block without notes it opens nothing and the status bar says so. The keys are real key presses, each sent only after a check that the window in front
/// belongs to the Studio (StudioApp.Keys).
/// </summary>
[StudioCloses]
public sealed class RollFromCodeUiTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    // line 4 is inside the clip, line 8 inside the synth (which gets its notes through a connection)
    private const string Song = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "midi-clip melody at 1 for 1 {\n  notes \"1:0:1:60:100 1:1:1:64:100\"\n}\n\n"
        + "synth pad {\n  wave saw\n  from melody.notes -> notes\n}\n\n"
        + "master output {\n  from pad.audio -> audio\n}\n";

    // a clip written with a melody (line 4 is inside it)
    private const string Tune = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "midi-clip tune at 1 for 2 {\n  melody c4 e4 g4 c5\n}\n\n"
        + "synth pad {\n  wave saw\n  from tune.notes -> notes\n}\n\n"
        + "master output {\n  from pad.audio -> audio\n}\n";

    private static StudioApp Prepared(string song = Song)
    {
        StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), song);
        return StudioApp.Start(scratch);
    }

    // the title of the piano roll window on a block (its name for a screen reader too)
    private static string Title(string block) => "Piano roll · song.amplet · " + block;

    // the caret on a line of the code (1 first), with the editor in focus
    private static void CaretOn(StudioApp studio, AutomationElement editor, int line)
    {
        studio.FocusForKeys(editor);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.HOME);
        studio.Keys(VirtualKeyShort.DOWN, line - 1);
        studio.Keys(VirtualKeyShort.END);
    }

    [RealInputUiFact]
    public void Ctrl_Alt_P_in_a_clip_opens_the_piano_roll_window_on_it_and_a_block_without_notes_says_so()
    {
        using StudioApp studio = Prepared();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Source");
        AutomationElement editor = studio.WaitFor("Source editor");

        // a synth fed through a connection: no window, a word in the status bar
        CaretOn(studio, editor, 8);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_P);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("pad has no notes", StringComparison.Ordinal), Patience, Poll).Result,
            "status: " + studio.StatusText());
        Assert.Null(studio.FindAnywhere(Title("pad")));

        // the clip: the piano roll window opens on it, pinned. The mouse waits in the corner: over the notes the status bar says the place under it instead
        System.Drawing.Rectangle main = studio.Main.BoundingRectangle;
        studio.MoveTo(new System.Drawing.Point(main.Left + 12, main.Top + 6));
        CaretOn(studio, editor, 4);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_P);
        AutomationElement roll = Retry.WhileNull(() => studio.FindAnywhere(Title("melody")), Patience, Poll).Result
            ?? throw new TimeoutException("the piano roll window did not open; status: " + studio.StatusText() + studio.Dump());
        studio.Need(Retry.WhileNull(() => roll.FindFirstDescendant(studio.By.ByClassName("PianoRollView")), Patience, Poll).Result);
        UiAssert.True(studio.StatusText().Contains("shows melody until you unpin it", StringComparison.Ordinal), "status: " + studio.StatusText());
        studio.Pictures("roll-from-code");
    }
    [RealInputUiFact]
    public void A_clip_written_with_a_melody_is_written_out_as_notes_from_the_strip_of_the_roll_window()
    {
        using StudioApp studio = Prepared(Tune);
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Source");
        CaretOn(studio, studio.WaitFor("Source editor"), 4);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_P);
        AutomationElement roll = Retry.WhileNull(() => studio.FindAnywhere(Title("tune")), Patience, Poll).Result
            ?? throw new TimeoutException("the piano roll window did not open; status: " + studio.StatusText());
        studio.Need(Retry.WhileNull(() => roll.FindFirstDescendant(studio.By.ByName("written with melody", FlaUI.Core.Definitions.PropertyConditionFlags.MatchSubstring)), Patience, Poll).Result);
        studio.Pictures("roll-written-strip");
        FlaUI.Core.Conditions.ConditionBase writeButton = studio.By.ByName("Write as notes").And(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.Button));
        AutomationElement write = studio.Need(Retry.WhileNull(() => roll.FindFirstDescendant(writeButton), Patience, Poll).Result);
        write.AsButton().Invoke();
        AutomationElement dialog = Retry.WhileNull(() => studio.FindAnywhere("Write the clip as notes?"), Patience, Poll).Result
            ?? throw new TimeoutException("no question before the write-out");
        AutomationElement yes = studio.Need(Retry.WhileNull(
            () => dialog.FindFirstDescendant(studio.By.ByName("Write 4 notes").And(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.Button))), Patience, Poll).Result);
        yes.AsButton().Invoke();
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Patience, Poll).Result);
        studio.Menu("File", "Save");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Patience, Poll).Result);
        string saved = StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "song.amplet"));
        UiAssert.True(!saved.Contains("melody", StringComparison.Ordinal) && saved.Contains("notes \"", StringComparison.Ordinal), saved);
        // the strip is gone: the roll edits the notes now
        UiAssert.True(Retry.WhileFalse(() => roll.FindFirstDescendant(studio.By.ByName("Write as notes")) is null, Patience, Poll).Result, "the strip stayed");
    }
}
