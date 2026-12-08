using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Stairway.UiTests;

/// <summary>The language help of the source editor through the real window: IntelliSense while typing, find all references and rename.</summary>
public sealed class SourceEditorAssistTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    private static AutomationElement OpenSource(StudioApp studio)
    {
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Source");
        AutomationElement editor = studio.WaitFor("Source editor");
        editor.Focus();
        return editor;
    }

    // puts the caret inside "space" of the header "reverb space {" (line 21 of the starter song) with the arrow keys
    private static void CaretOnSpace()
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.HOME);
        for (int i = 0; i < 20; i++) Keyboard.Type(VirtualKeyShort.DOWN);
        Keyboard.Type(VirtualKeyShort.END);
        for (int i = 0; i < 4; i++) Keyboard.Type(VirtualKeyShort.LEFT);
    }

    // a picture of the Studio as it is on screen (popups included), when the run asks for pictures
    private static void Picture(StudioApp studio, string name)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_SHOTS") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        FlaUI.Core.Capturing.Capture.Rectangle(studio.Main.BoundingRectangle).ToFile(Path.Combine(folder, name + ".png"));
    }

    [UiFact]
    public void Typing_a_new_word_opens_the_suggestions_and_enter_puts_in_the_choice()
    {
        using StudioApp studio = StudioApp.Start();
        OpenSource(studio);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.END);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Keyboard.Type("reve");
        AutomationElement? list = Retry.WhileNull(() => studio.FindAnywhere("Suggestions list"), Wait, Poll).Result;
        Assert.NotNull(list);
        studio.Need(Retry.WhileNull(() => list!.FindFirstDescendant(studio.By.ByName("reverb")), Wait, Poll).Result);
        Picture(studio, "intellisense-suggestions");
        Keyboard.Type(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.FindAnywhere("Suggestions list") is null, Wait, Poll).Result);
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);   // the block went into the song
    }

    [UiFact]
    public void Find_all_references_lists_every_use_and_a_rename_changes_them_all()
    {
        using StudioApp studio = StudioApp.Start();
        OpenSource(studio);
        CaretOnSpace();
        Keyboard.TypeSimultaneously(VirtualKeyShort.SHIFT, VirtualKeyShort.F12);
        AutomationElement? refs = Retry.WhileNull(() => studio.FindAnywhere("References"), Wait, Poll).Result;
        UiAssert.True(refs is not null, "status: " + studio.StatusText());
        UiAssert.True(Retry.WhileFalse(() => refs!.FindAllChildren().Length >= 2, Wait, Poll).Result);   // the header and the link to the mixer
        Picture(studio, "intellisense-references");
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Keyboard.Type(VirtualKeyShort.F2);
        AutomationElement? box = Retry.WhileNull(() => studio.FindAnywhere("New name"), Wait, Poll).Result;
        Assert.NotNull(box);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type("hall");
        Picture(studio, "intellisense-rename");
        Keyboard.Type(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Renamed space to hall", StringComparison.Ordinal), Wait, Poll).Result, studio.StatusText());
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
    }

    [UiFact]
    public void The_right_click_menu_of_the_editor_has_the_language_commands_with_their_keys()
    {
        using StudioApp studio = StudioApp.Start();
        AutomationElement editor = OpenSource(studio);
        Mouse.Click(editor.BoundingRectangle.Center(), MouseButton.Right);
        AutomationElement? item = Retry.WhileNull(() => studio.FindAnywhere("Go to Definition"), Wait, Poll).Result;
        Assert.NotNull(item);
        foreach (string name in new[] { "Find All References", "Rename…", "Quick Actions…", "Show Suggestions", "Format Document", "Copy" })
        {
            studio.Need(studio.FindAnywhere(name));
        }

        Picture(studio, "intellisense-menu");
        Keyboard.Type(VirtualKeyShort.ESCAPE);
    }

    [UiFact]
    public void Show_block_on_the_board_from_the_editor_selects_it_in_the_blocks_view()
    {
        using StudioApp studio = StudioApp.Start();
        OpenSource(studio);
        studio.Main.SetForeground();
        CaretOnSpace();
        Keyboard.TypeSimultaneously(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);   // the context menu of the editor, by its key
        AutomationElement item = Retry.WhileNull(() => studio.FindAnywhere("Show Block on the Board"), Wait, Poll).Result
            ?? throw new TimeoutException("no menu item");
        item.Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Shown on the board: space", StringComparison.Ordinal), Wait, Poll).Result, studio.StatusText());
        AutomationElement board = studio.WaitFor("Block board");
        UiAssert.True(Retry.WhileFalse(() => (board.Properties.ItemStatus.ValueOrDefault ?? string.Empty).Contains("space", StringComparison.Ordinal), Wait, Poll).Result);
    }
}
