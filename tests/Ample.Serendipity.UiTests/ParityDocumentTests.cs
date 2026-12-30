using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>Native counterparts of the browser specs about documents, tabs and the transport keys (plan/native-studio-parity.md, task P).</summary>
[StudioCloses]
public sealed class ParityDocumentTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    // spec parity/tabs: "the open song has a tab, and opening files adds tabs that can be switched and closed"
    [RealInputUiFact]
    public void Opening_files_adds_tabs_that_can_be_switched_and_closed_with_the_keys()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("File", "New song…");
        Window ask = FlaUI.Core.Tools.Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "New song"), Wait, Poll).Result
            ?? throw new TimeoutException("no name question");
        ask.FindFirstDescendant(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))!.Patterns.Value.Pattern.SetValue("second");
        ask.FindFirstDescendant(studio.By.ByName("Create"))!.Patterns.Invoke.Pattern.Invoke();
        studio.WaitForTab("second.amplet");
        studio.Need(studio.DocumentTab("song.amplet"));   // the first tab stays
        studio.DocumentTab("song.amplet")!.Parent.Patterns.SelectionItem.Pattern.Select();   // the tab item is the parent of its text
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.DocumentTab("song.amplet")!.Parent.Patterns.SelectionItem.Pattern.IsSelected.Value, Wait, Poll).Result);
        studio.FocusForKeys(studio.Main);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.F4);   // closes the active tab (song.amplet has no changes: no question)
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.DocumentTab("song.amplet") is null, Wait, Poll).Result);
        studio.Need(studio.DocumentTab("second.amplet"));
    }

    // spec parity/transport: "Space plays and stops, Ctrl+B builds, and typing in a field keeps the space"
    [RealInputUiFact]
    public void A_space_typed_in_a_text_field_stays_in_the_field_and_starts_nothing()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement search = studio.WaitFor("Search Project");
        studio.FocusForKeys(search);
        studio.Type("a b");
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => search.Patterns.Value.Pattern.Value.Value == "a b", Wait, Poll).Result, search.Patterns.Value.Pattern.Value.Value);
        Assert.DoesNotContain("Building", studio.StatusText(), StringComparison.Ordinal);   // the space did not play (or build) the song
    }
}
