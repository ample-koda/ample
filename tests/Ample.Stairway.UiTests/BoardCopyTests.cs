using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Stairway.UiTests;

/// <summary>Duplicate and delete-and-disconnect of blocks on the board with the keys (copy and paste are left out: they would use the clipboard of the person).</summary>
public sealed class BoardCopyTests
{
    private static string Status(AutomationElement view) => view.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

    [UiFact]
    public void Ctrl_d_duplicates_the_chosen_block_and_ctrl_delete_removes_the_copy_again()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.WaitFor("Block board");
        studio.Main.SetForeground();   // the keys go to the window in front
        board.Focus();
        Keyboard.Type(VirtualKeyShort.TAB);
        UiAssert.True(Retry.WhileFalse(() => Status(board).StartsWith("block ", StringComparison.Ordinal), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result);
        string name = Status(board)["block ".Length..].Split(' ')[0];
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_D);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Duplicated " + name + "-copy", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        // the copy is chosen once the board shows it
        UiAssert.True(Retry.WhileFalse(() => Status(board).Contains(name + "-copy", StringComparison.Ordinal), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result,
            Status(board));
        board.Focus();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.DELETE);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Deleted " + name + "-copy", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
    }
}
