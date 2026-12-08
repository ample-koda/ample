using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Stairway.UiTests;

/// <summary>
/// The board and the arrangement are worked with the keyboard alone: Tab goes through the blocks and the clips, the arrows move the selection, L picks a link and
/// Delete removes it. What is selected is read from the item status the views give UI Automation.
/// </summary>
public sealed class KeyboardNavigationTests
{
    private static string Status(AutomationElement view) => view.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

    private static string WaitStatus(AutomationElement view, Func<string, bool> done) =>
        Retry.WhileFalse(() => done(Status(view)), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Success
            ? Status(view)
            : throw new TimeoutException("the view says: \"" + Status(view) + "\"");

    private static void Press(VirtualKeyShort key)
    {
        Keyboard.Type(key);
        Wait.UntilInputIsProcessed();
    }

    [UiFact]
    public void Tab_and_the_arrows_walk_the_blocks_and_l_and_delete_remove_a_link()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.WaitFor("Block board");
        studio.Main.SetForeground();   // the keys go to the window in front (the desktop may be shared)
        board.Focus();
        Press(VirtualKeyShort.TAB);
        string first = WaitStatus(board, s => s.StartsWith("block ", StringComparison.Ordinal));
        Press(VirtualKeyShort.TAB);
        string second = WaitStatus(board, s => s.StartsWith("block ", StringComparison.Ordinal) && s != first);
        Press(VirtualKeyShort.LEFT);   // the starter song reads left to right: back to the first block
        Assert.Equal(first, WaitStatus(board, s => s != second));

        Press(VirtualKeyShort.KEY_K);
        string link = WaitStatus(board, s => s.StartsWith("link ", StringComparison.Ordinal));
        Press(VirtualKeyShort.DELETE);
        studio.WaitForTab("song.amplet*");   // the link is gone from the text: one edit, not saved yet
        WaitStatus(board, s => !s.Contains(link, StringComparison.Ordinal));   // the board shows the song again (after its check) without the link
    }

    [UiFact]
    public void F2_on_a_block_of_the_board_renames_it_and_every_use()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.WaitFor("Block board");
        studio.Main.SetForeground();
        board.Focus();
        Press(VirtualKeyShort.TAB);
        string first = WaitStatus(board, s => s.StartsWith("block ", StringComparison.Ordinal));
        string name = first["block ".Length..].Split(' ')[0];
        Press(VirtualKeyShort.F2);
        AutomationElement field = Retry.WhileNull(() => studio.FindAnywhere("Block name"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("no name field");
        Assert.Equal(name, field.Patterns.Value.Pattern.Value.Value);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type("renamed");
        Press(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Renamed " + name + " to renamed", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        studio.WaitForTab("song.amplet*");
        WaitStatus(board, s => s.Contains("renamed", StringComparison.Ordinal));   // the board shows the new name after its check
    }

    [UiFact]
    public void The_name_in_the_properties_renames_the_block_and_every_use()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.WaitFor("Block board");
        studio.Main.SetForeground();
        board.Focus();
        Press(VirtualKeyShort.TAB);
        string first = WaitStatus(board, s => s.StartsWith("block ", StringComparison.Ordinal));
        string name = first["block ".Length..].Split(' ')[0];
        AutomationElement field = studio.WaitFor("Block name property");
        Assert.Equal(name, field.Patterns.Value.Pattern.Value.Value);
        field.Focus();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type("fromprops");
        Press(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Renamed " + name + " to fromprops", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        WaitStatus(board, s => s.Contains("fromprops", StringComparison.Ordinal));
    }

    [UiFact]
    public void Tab_and_the_arrows_walk_the_clips_of_the_arrangement()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.WaitFor("Arrangement").AsTabItem().Select();
        AutomationElement timeline = studio.Main.FindFirstDescendant(studio.By.ByClassName("TimelineView"))
            ?? throw new InvalidOperationException("no arrangement view");
        studio.Main.SetForeground();
        timeline.Focus();
        Press(VirtualKeyShort.TAB);   // the ruler is the first stop (the chosen bars), as on the web
        WaitStatus(timeline, s => s.StartsWith("ruler", StringComparison.Ordinal));
        Press(VirtualKeyShort.TAB);
        string clip = WaitStatus(timeline, s => s.StartsWith("clip ", StringComparison.Ordinal));
        Press(VirtualKeyShort.RIGHT);   // one clip per block in the starter song: nothing to the right, the clip stays
        Assert.Equal(clip, Status(timeline));
    }
}
