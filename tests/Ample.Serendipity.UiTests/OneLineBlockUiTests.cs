using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// A song whose blocks stand on one line, through the real window (#3570): a value in the synth editor, a split in the arrangement and the piano roll from the code. The
/// block that is changed is written over several lines, the others stay as they were, and one Undo gives the line back.
/// </summary>
[StudioCloses]
public sealed class OneLineBlockUiTests
{
    private const string Clip = "midi-clip melody at 1 for 4 { notes \"1:0:1:60:100 1:1:1:64:100\" }\n";
    private const string End = "master output { from pad.audio -> audio }\n";

    // the synth stands behind two spaces: the parser reads it there too. Written out in full, Clip and End included: UiNamesTests reads the texts of this constant
    private const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip melody at 1 for 4 { notes \"1:0:1:60:100 1:1:1:64:100\" }\n"
        + "  synth pad { osc 1 { wave saw }  filter 1 { type lowpass  cutoff 800 Hz }  from melody.notes -> notes }  # the pad\n"
        + "master output { from pad.audio -> audio }\n";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    private static StudioApp Prepared()
    {
        StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);
        return StudioApp.Start(scratch);
    }

    private static string Saved(StudioApp studio)
    {
        studio.Menu("File", "Save");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Patience, Poll).Result);
        return StudioApp.TextOf(Path.Combine(studio.ProjectFolder, "song.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    [UiFact]
    public void A_value_in_the_synth_editor_writes_only_that_block_over_several_lines_and_one_Undo_takes_it_back()
    {
        using StudioApp studio = Prepared();
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("pad");
        studio.WaitFor("Synth editor").Patterns.Invoke.Pattern.Invoke();
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Synth pad"), Patience, Poll).Result ?? throw new TimeoutException("the editor did not open");
        TextBox Cutoff() => studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("cutoff of filter1")), Patience, Poll).Result).AsTextBox();

        Cutoff().Text = "2 kHz";
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Patience, Poll).Result);
        studio.Menu("Edit", "Undo");
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet"), Patience, Poll).Result);   // the saved text, on its one line, is back

        Cutoff().Text = "2 kHz";
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Patience, Poll).Result);
        string saved = Saved(studio);
        UiAssert.True(saved.Contains("  synth pad {\n    # the pad\n    osc 1 { wave saw }\n    filter 1 {", StringComparison.Ordinal), saved);
        UiAssert.True(saved.Contains(Clip, StringComparison.Ordinal) && saved.EndsWith(End, StringComparison.Ordinal), saved);
        studio.Pictures("one-line-block");
    }

    [RealInputUiFact]
    public void The_piano_roll_opens_on_a_clip_on_one_line_and_a_split_in_the_arrangement_keeps_the_other_lines()
    {
        using StudioApp studio = Prepared();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Source");
        studio.FocusForKeys(studio.WaitFor("Source editor"));
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.HOME);
        studio.Keys(VirtualKeyShort.DOWN, 2);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_P);
        AutomationElement roll = Retry.WhileNull(() => studio.FindAnywhere("Piano roll · song.amplet · melody"), Patience, Poll).Result
            ?? throw new TimeoutException("the piano roll window did not open; status: " + studio.StatusText());
        roll.AsWindow().Close();

        studio.ViewTab("Arrangement").Select();
        AutomationElement timeline = studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("TimelineView")), Patience, Poll).Result);
        studio.FocusForKeys(timeline);
        studio.Keys(VirtualKeyShort.TAB);   // the ruler
        studio.Keys(VirtualKeyShort.TAB);   // the only clip
        studio.Keys(VirtualKeyShort.KEY_S);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Split clip 1 of melody", StringComparison.Ordinal), Patience, Poll).Result, studio.StatusText());
        string saved = Saved(studio);
        UiAssert.True(saved.Contains("melody at 1 for 2, 3 for 2 {", StringComparison.Ordinal), saved);
        UiAssert.True(saved.Contains("\n  synth pad { osc 1 { wave saw }", StringComparison.Ordinal) && saved.EndsWith(End, StringComparison.Ordinal), saved);
    }
}
