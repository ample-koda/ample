using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The arrangement through the real window (plan/native-studio-gaps.md C3, C5): the ruler as a keyboard stop for the chosen bars, a split and a refused copy from the keys,
/// and the exact timing of a clip through its dialog. What the view chose is read from its item status, what the song did from the status bar.
/// </summary>
public sealed class ArrangementClipTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(150);

    private static string Status(AutomationElement view) => view.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

    private static string WaitStatus(AutomationElement view, Func<string, bool> done) =>
        Retry.WhileFalse(() => done(Status(view)), Patience, Poll).Success ? Status(view) : throw new TimeoutException("the view says: \"" + Status(view) + "\"");

    private static void WaitStatusBar(StudioApp studio, string part) =>
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains(part, StringComparison.Ordinal), Patience, Poll).Result, studio.StatusText());

    private static void Press(VirtualKeyShort key, params VirtualKeyShort[] held)
    {
        if (held.Length == 0) Keyboard.Type(key);
        else Keyboard.TypeSimultaneously([.. held, key]);
        Wait.UntilInputIsProcessed();
    }

    private static AutomationElement OpenArrangement(StudioApp studio)
    {
        studio.WaitForTab("song.amplet");
        studio.WaitFor("Arrangement").AsTabItem().Select();
        AutomationElement timeline = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("TimelineView")), Patience, Poll).Result
            ?? throw new InvalidOperationException("no arrangement view");
        studio.Main.SetForeground();
        timeline.Focus();
        return timeline;
    }

    [UiFact]
    public void The_ruler_chooses_bars_with_the_arrow_keys_and_delete_clears_them()
    {
        using StudioApp studio = StudioApp.Start();
        AutomationElement timeline = OpenArrangement(studio);
        Press(VirtualKeyShort.TAB);
        WaitStatus(timeline, s => s == "ruler, no bars chosen");
        Press(VirtualKeyShort.RIGHT);
        WaitStatus(timeline, s => s == "Bar 1 selected");
        Press(VirtualKeyShort.RIGHT);
        WaitStatus(timeline, s => s == "Bar 2 selected");
        Press(VirtualKeyShort.LEFT);
        WaitStatus(timeline, s => s == "Bar 1 selected");
        // Shift with an arrow (more or fewer bars) is not sent here: a simulated Shift+arrow reaches WPF as a numpad arrow without Shift; ArrangementKeysTests covers the rule
        Press(VirtualKeyShort.DELETE);   // Escape is the Stop of the window, which takes it first
        WaitStatus(timeline, s => s == "ruler, no bars chosen");
    }

    [UiFact]
    public void A_clip_is_split_from_the_keys_a_copy_over_another_clip_is_refused_and_its_timing_is_typed_in()
    {
        using StudioApp studio = StudioApp.Start();
        AutomationElement timeline = OpenArrangement(studio);
        Press(VirtualKeyShort.TAB);   // the ruler
        Press(VirtualKeyShort.TAB);   // the clip of sq (bars 1 to 8 in the starter song)
        string clip = WaitStatus(timeline, s => s.StartsWith("clip ", StringComparison.Ordinal));
        string block = clip["clip ".Length..].Split(' ')[0];
        Press(VirtualKeyShort.KEY_S);   // nothing plays: the split goes in the middle
        WaitStatusBar(studio, $"Split clip 1 of {block} at bar 5.");
        studio.WaitForTab("song.amplet*");
        Press(VirtualKeyShort.KEY_D);   // the copy of bars 1 to 4 would lie over the second piece (bars 5 to 8)
        WaitStatusBar(studio, "lie over the clip at bar 5");

        WaitStatus(timeline, s => s.StartsWith("clip ", StringComparison.Ordinal));   // the clip is still selected after the song was read again
        timeline.Focus();
        Press(VirtualKeyShort.RETURN);   // the exact timing of the selected clip
        Window dialog = Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "Clip timing"), Patience, Poll).Result
            ?? throw new TimeoutException("no timing dialog");
        dialog.FindFirstDescendant(studio.By.ByName("Start bar").And(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.Edit)))!.Patterns.Value.Pattern.SetValue("9");
        dialog.FindFirstDescendant(studio.By.ByName("Apply timing"))!.Patterns.Invoke.Pattern.Invoke();
        WaitStatusBar(studio, $"{block} now plays from bar 9 for 4 bar(s).");
    }
}
