using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The letters of the computer keyboard play notes in the whole window (issue 57), with real keys: over the Playlist they play, in the code and in a search box they
/// are text, and a note ends when the window loses the keyboard. What is held is read from the item status of the window; no sound is listened to.
/// </summary>
[StudioCloses]
public sealed class TypingKeysUiTests
{
    private const string Song = "composition \"typing\" { ample 4  tempo 120  master-seed 3 }\n\n"
        + "midi-clip tune at 1 for 1 {\n  notes \"1:0:1:60:96\"\n}\n\n"
        + "synth lead {\n  from tune.notes -> notes\n}\n\nmaster master {\n  from lead.audio -> audio\n}\n";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    // the song in a project of its own with the letters switched on; the first Studio is kept until the end, because it removes the scratch folder when it goes
    private static void InSong(Action<StudioApp> work)
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        first.CloseApp();
        File.WriteAllText(Path.Combine(first.ScratchFolder, "project", "song.amplet"), Song);
        first.ChooseOwn("typing.layout", "two-rows");   // Z plays in the layout with two rows only
        using StudioApp studio = StudioApp.Start(first.ScratchFolder);
        studio.WaitForTab("song.amplet");
        studio.Menu("Play", "Play notes with the computer keyboard");
        work(studio);
    }

    private static string Held(StudioApp studio) => studio.Main.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

    private static void WaitForHeld(StudioApp studio, string expected)
    {
        bool found = Retry.WhileFalse(() => Held(studio) == expected, Patience, Poll).Result;
        UiAssert.True(found, $"expected \"{expected}\", the window says \"{Held(studio)}\"");
    }

    private static void FocusPlaylist(StudioApp studio)
    {
        studio.ViewTab("Playlist").Select();
        studio.FocusForKeys(studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PlaylistView")), Patience, Poll).Result));
    }

    [RealInputUiFact]
    public void Z_plays_while_the_playlist_has_the_focus_and_ends_when_it_is_let_go() => InSong(studio =>
    {
        FocusPlaylist(studio);
        studio.WhileHeldAt("KeyZ", () => WaitForHeld(studio, "Playing C3"));   // the place decides, not the letter: W on an azerty keyboard
        WaitForHeld(studio, string.Empty);
        studio.WhileHeldAt("KeyZ", () => studio.WhileHeldAt("KeyC", () => WaitForHeld(studio, "Playing C3, E3")));
        WaitForHeld(studio, string.Empty);
    });

    // KEY_Z is a press of the key itself; StudioApp.Type sends the character without a key, which would prove nothing here
    [RealInputUiFact]
    public void Z_is_a_letter_in_the_search_box_and_in_the_code() => InSong(studio =>
    {
        AutomationElement search = studio.WaitFor("Search Project");
        studio.FocusForKeys(search);
        studio.WhileHeld(VirtualKeyShort.KEY_Z, () =>
        {
            UiAssert.True(Retry.WhileFalse(() => search.Patterns.Value.Pattern.Value.Value == "z", Patience, Poll).Result, search.Patterns.Value.Pattern.Value.Value);
            Assert.Equal(string.Empty, Held(studio));
        });

        studio.Menu("View", "Source");
        studio.FocusForKeys(studio.WaitFor("Source editor"));
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.END);
        studio.WhileHeld(VirtualKeyShort.KEY_Z, () => Assert.Equal(string.Empty, Held(studio)));
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        string file = Path.Combine(studio.ProjectFolder, "song.amplet"), last = string.Empty;
        bool typed = Retry.WhileFalse(() => (last = StudioApp.TextOf(file)).TrimEnd().EndsWith('z'), Patience, Poll, ignoreException: true).Result;
        UiAssert.True(typed, last);
    });

    // the tip beside the list is a window of its own without an owner: a request to close that looks for "the" window of the process finds the tip
    [RealInputUiFact]
    public void The_Studio_closes_while_the_suggestions_and_their_tip_are_open() => InSong(studio =>
    {
        studio.Menu("View", "Source");
        studio.FocusForKeys(studio.WaitFor("Source editor"));
        studio.Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.END);
        studio.Keys(VirtualKeyShort.KEY_Z);
        studio.WaitFor("Suggestions list");
        int process = studio.Main.Properties.ProcessId.Value;
        bool tip = Retry.WhileFalse(() => studio.Automation.GetDesktop().FindAllChildren(studio.By.ByProcessId(process)).Length > 1, Patience, Poll).Result;
        UiAssert.True(tip, "no tip beside the suggestions");
        studio.CloseApp();
        Assert.StartsWith("closed in ", studio.CloseReport, StringComparison.Ordinal);
    });

    [RealInputUiFact]
    public void A_note_ends_when_the_window_loses_the_keyboard() => InSong(studio =>
    {
        FocusPlaylist(studio);
        studio.WhileHeldAt("KeyZ", () =>
        {
            WaitForHeld(studio, "Playing C3");
            studio.Menu("File", "New song…");   // a window of the Studio itself comes in front, with Z still down
            Window ask = studio.Need(Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "New song"), Patience, Poll).Result);
            WaitForHeld(studio, string.Empty);
            ask.Close();
        });
    });

    // B is a note in the layout with two rows, and the letter that is underlined in Blocks
    [RealInputUiFact]
    public void A_letter_in_an_open_menu_chooses_its_line_and_plays_nothing() => InSong(studio =>
    {
        FocusPlaylist(studio);
        studio.Keys(VirtualKeyShort.ALT, VirtualKeyShort.KEY_V);
        studio.Need(Retry.WhileNull(() => studio.FindMenuItem("Fit board"), Patience, Poll).Result);   // the menu is open
        studio.WhileHeld(VirtualKeyShort.KEY_B, () => Assert.Equal(string.Empty, Held(studio)));
        bool chosen = Retry.WhileFalse(() => studio.ViewTab("Blocks").IsSelected, Patience, Poll).Result;
        UiAssert.True(chosen, "the menu did not go to the blocks");
        FocusPlaylist(studio);
        studio.WhileHeldAt("KeyB", () => WaitForHeld(studio, "Playing G3"));   // and with the menu closed the same key is a note again
        WaitForHeld(studio, string.Empty);
    });

    [RealInputUiFact]
    public void A_letter_in_a_combo_box_chooses_a_line_and_plays_nothing() => InSong(studio =>
    {
        studio.ChooseBlock("lead");
        ComboBox[] boxes = Retry.WhileEmpty(() => studio.Main.FindAllDescendants(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ComboBox)), Patience, Poll).Result!
            .Select(b => b.AsComboBox()).Where(b => !b.IsEditable).ToArray();
        foreach (ComboBox box in boxes)
        {
            string now = box.SelectedItem?.Text ?? string.Empty;
            string? other = box.Items.Select(i => i.Text).FirstOrDefault(t => t.Length > 0 && "zxcvbnmqwertyuiop".Contains(char.ToLowerInvariant(t[0]))
                && (now.Length == 0 || char.ToLowerInvariant(t[0]) != char.ToLowerInvariant(now[0])));
            box.Collapse();
            if (other is null) continue;
            studio.FocusForKeys(box);
            studio.WhileHeld(Enum.Parse<VirtualKeyShort>("KEY_" + char.ToUpperInvariant(other[0])), () => Assert.Equal(string.Empty, Held(studio)));
            bool chosen = Retry.WhileFalse(() => box.SelectedItem?.Text is { Length: > 0 } text && char.ToLowerInvariant(text[0]) == char.ToLowerInvariant(other[0]), Patience, Poll).Result;
            UiAssert.True(chosen, $"typing the first letter of \"{other}\" left \"{box.SelectedItem?.Text}\"");
            return;
        }

        Assert.Fail("no box in Properties has a line that begins with a letter of the piano: choose another block for this test");
    });

    [RealInputUiFact]
    public void A_letter_in_a_dialog_plays_nothing() => InSong(studio =>
    {
        FocusPlaylist(studio);
        studio.Menu("File", "New song…");
        Window ask = studio.Need(Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "New song"), Patience, Poll).Result);
        AutomationElement button = studio.Need(ask.FindFirstDescendant(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.Button)
            .And(studio.By.ByName("Cancel"))));
        studio.FocusForKeys(button);   // not in the field for the name: there a letter is text anyway
        studio.WhileHeld(VirtualKeyShort.KEY_Z, () => Assert.Equal(string.Empty, Held(studio)));
        ask.Close();
    });
}
