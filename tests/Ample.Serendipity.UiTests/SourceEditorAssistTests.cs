using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using Xunit.Abstractions;

namespace Ample.Serendipity.UiTests;

/// <summary>The language help of the source editor through the real window: IntelliSense while typing, find all references and rename.</summary>
[StudioCloses]
public sealed class SourceEditorAssistTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    private static AutomationElement OpenSource(StudioApp studio)
    {
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Source");
        AutomationElement editor = studio.WaitFor("Source editor");
        studio.FocusForKeys(editor);
        return editor;
    }

    // puts the caret inside "space" of the header "reverb space {" (line 22 of the starter song, docs/clientside-preview/demo/advanced/sequencer.amplet; see StarterSongTests) with the arrow keys
    private static void CaretOnSpace(StudioApp studio)
    {
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.HOME);
        studio.Keys(VirtualKeyShort.DOWN, 21);
        studio.Keys(VirtualKeyShort.END);
        studio.Keys(VirtualKeyShort.LEFT, 4);
    }

    [RealInputUiFact]
    public void Typing_a_new_word_opens_the_suggestions_and_enter_puts_in_the_choice()
    {
        using StudioApp studio = StudioApp.Start();
        OpenSource(studio);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.END);
        studio.Keys(VirtualKeyShort.RETURN);
        studio.Keys(VirtualKeyShort.RETURN);
        studio.Type("reve");
        AutomationElement? list = Retry.WhileNull(() => studio.FindAnywhere("Suggestions list"), Wait, Poll).Result;
        Assert.NotNull(list);
        studio.Need(Retry.WhileNull(() => list!.FindFirstDescendant(studio.By.ByName("reverb")), Wait, Poll).Result);
        studio.Pictures("intellisense-suggestions");
        studio.Keys(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.FindAnywhere("Suggestions list") is null, Wait, Poll).Result);
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);   // the block went into the song
    }

    [RealInputUiFact]
    public void Find_all_references_lists_every_use_and_a_rename_changes_them_all()
    {
        using StudioApp studio = StudioApp.Start();
        OpenSource(studio);
        CaretOnSpace(studio);
        studio.Keys(VirtualKeyShort.SHIFT, VirtualKeyShort.F12);
        AutomationElement? refs = Retry.WhileNull(() => studio.FindAnywhere("References"), Wait, Poll).Result;
        UiAssert.True(refs is not null, "status: " + studio.StatusText());
        UiAssert.True(Retry.WhileFalse(() => refs!.FindAllChildren().Length >= 2, Wait, Poll).Result);   // the header and the link to the mixer
        studio.Pictures("intellisense-references");
        studio.Keys(VirtualKeyShort.ESCAPE);
        studio.Keys(VirtualKeyShort.F2);
        AutomationElement? box = Retry.WhileNull(() => studio.FindAnywhere("New name"), Wait, Poll).Result;
        Assert.NotNull(box);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        studio.Type("hall");
        studio.Pictures("intellisense-rename");
        studio.Keys(VirtualKeyShort.RETURN);
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Renamed space to hall", StringComparison.Ordinal), Wait, Poll).Result, studio.StatusText());
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
    }

    [RealInputUiFact]
    public void The_right_click_menu_of_the_editor_has_the_language_commands_with_their_keys()
    {
        using StudioApp studio = StudioApp.Start();
        AutomationElement editor = OpenSource(studio);
        studio.RightClickInFront(editor, "Go to definition", output.WriteLine, atCentre: true);
        // the line under the pointer decides the head of the menu: with quick actions they come first (with their keys on the section) and the item further
        // down is left out
        bool quick = studio.FindAnywhere("Quick actions") is not null;
        foreach (string name in new[] { "Find all references", "Rename…", quick ? "Quick actions" : "Quick actions…", "Insert", "Format document", "Copy" })
        {
            studio.Need(studio.FindAnywhere(name));
        }

        studio.Pictures("intellisense-menu");
        studio.Keys(VirtualKeyShort.ESCAPE);
    }

    [RealInputUiFact]
    public void Show_block_on_the_board_from_the_editor_selects_it_in_the_blocks_view()
    {
        using StudioApp studio = StudioApp.Start();
        OpenSource(studio);
        CaretOnSpace(studio);
        studio.Keys(VirtualKeyShort.SHIFT, VirtualKeyShort.F10);   // the context menu of the editor, by its key
        // this line has no notes: the board is the only place to go to, and one item is no submenu
        AutomationElement item = studio.Need(Retry.WhileNull(() => studio.FindAnywhere("Show on the board"), Wait, Poll).Result);
        item.Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Shown on the board: space", StringComparison.Ordinal), Wait, Poll).Result, studio.StatusText());
        AutomationElement board = studio.BlockBoard();
        UiAssert.True(Retry.WhileFalse(() => (board.Properties.ItemStatus.ValueOrDefault ?? string.Empty).Contains("space", StringComparison.Ordinal), Wait, Poll).Result);
    }

    // an ample 2 song whose drums name no kit (AMP1127): two autofixes, "Write kit ample-circuit" and "Write kit ample-legacy-v0.1.32"
    private const string DrumsSong = "composition \"kit\" { ample 2  tempo 100  master-seed 1 }\n\ndrums d at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n\n"
        + "master master {\n  from d.audio -> audio\n}\n";

    // Alt+Enter by keyboard only: the list opens on its first row (the autofix group), the right arrow opens the group, the down arrow goes to the
    // second autofix and Enter applies that one (not the first); the saved song has its kit line
    [RealInputUiFact]
    public void Alt_enter_by_keyboard_picks_the_second_autofix_of_the_group()
    {
        StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        string song = Path.Combine(scratch, "project", "song.amplet");
        File.WriteAllText(song, DrumsSong);
        using StudioApp studio = StudioApp.Start(scratch);
        OpenSource(studio);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.HOME);
        studio.Keys(VirtualKeyShort.DOWN);
        studio.Keys(VirtualKeyShort.DOWN);   // line 3: drums beat at 1 for 1 {
        studio.Keys(VirtualKeyShort.ALT, VirtualKeyShort.RETURN);
        AutomationElement group = Retry.WhileNull(() => studio.FindAnywhere("Auto fixes available (2)"), Wait, Poll).Result
            ?? throw new TimeoutException("no autofix group in the Alt+Enter list");
        UiAssert.True(Retry.WhileFalse(() => group.Properties.HasKeyboardFocus.ValueOrDefault, Wait, Poll).Result, "the first row has no keyboard focus; in front: " + studio.Front());
        studio.Keys(VirtualKeyShort.RIGHT);
        studio.Need(Retry.WhileNull(() => studio.FindAnywhere("Write kit ample-legacy-v0.1.32"), Wait, Poll).Result);
        studio.Pictures("alt-enter-autofix-submenu");
        studio.Keys(VirtualKeyShort.DOWN);
        studio.Keys(VirtualKeyShort.RETURN);
        studio.Need(Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), Wait, Poll).Result);
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        UiAssert.True(Retry.WhileFalse(() => StudioApp.TextOf(song).Contains("kit ample-legacy-v0.1.32", StringComparison.Ordinal), Wait, Poll).Result, StudioApp.TextOf(song));
        Assert.DoesNotContain("kit ample-circuit", StudioApp.TextOf(song), StringComparison.Ordinal);
    }
}
