using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// All the controls of a block in a window of their own (plan B12): the board's Shift+F4, here through View > Controls of the chosen block, opens it, a second
/// request brings the same window forward, closing works. Only UI Automation patterns: the block is chosen through the board's card list (Z29), no real key.
/// </summary>
[StudioCloses]
public sealed class ControlsWindowUiTests
{
    [UiFact]
    public void The_controls_command_opens_one_controls_window_for_the_chosen_block()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        string name = studio.ChooseBlock();
        studio.Menu("View", "Windows", "Controls of the chosen block");
        AutomationElement? window = Retry.WhileNull(() => studio.FindAnywhere("Controls of " + name), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(window);
        Assert.Contains("Opened the controls of " + name, studio.StatusText(), StringComparison.Ordinal);
        // a second request does not open a second window for the same block
        studio.Menu("View", "Windows", "Controls of the chosen block");
        Thread.Sleep(500);
        // a window owned by the Studio is a child of the main window for UI Automation, not of the desktop: count both places
        int count = studio.Automation.GetDesktop().FindAllChildren(studio.By.ByProcessId(studio.ProcessId)).Count(w => w.Name == "Controls of " + name)
            + studio.Main.FindAllChildren(studio.By.ByName("Controls of " + name)).Length;
        Assert.Equal(1, count);
        window.AsWindow().Close();
        UiAssert.True(Retry.WhileFalse(() => studio.FindAnywhere("Controls of " + name) is null, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result);
    }

    [UiFact]
    public void The_board_lists_its_blocks_for_ui_automation_and_choosing_one_shows_it_in_properties()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.BlockBoard();
        AutomationElement[] cards = Retry.WhileEmpty(
            () => board.FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result ?? [];
        Assert.NotEmpty(cards);
        string last = cards[^1].Name;
        Assert.Equal(last, studio.ChooseBlock(last));
        UiAssert.True(cards[^1].Patterns.SelectionItem.Pattern.IsSelected.Value);
        UiAssert.False(cards[0].Name != last && cards[0].Patterns.SelectionItem.Pattern.IsSelected.Value);
    }
}
