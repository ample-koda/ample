using System.IO;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>The shell around the open files (H2-H4, U1, U2) in the real window, only through UI Automation patterns (no real keys or mouse).</summary>
[StudioCloses]
public sealed class ShellUiTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10), Step = TimeSpan.FromMilliseconds(200);

    [UiFact]
    public void A_closed_tab_comes_back_from_the_file_menu()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("File", "Close");
        UiAssert.True(Retry.WhileFalse(() => studio.DocumentTab("song.amplet") is null, Wait, Step).Result, "the tab did not close");
        studio.Menu("File", "Reopen closed tab");
        studio.WaitForTab("song.amplet");
    }

    [UiFact]
    public void The_open_files_list_shows_the_open_song()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("File", "Open files…");
        AutomationElement list = Pick(studio, "Find an open file", "Open files", out AutomationElement box);
        Assert.NotNull(Row(studio, list, "song.amplet (song.amplet)"));
        box.Patterns.Value.Pattern.SetValue("zzzz");
        UiAssert.True(Retry.WhileFalse(() => list.FindAllChildren().Length == 0, Wait, Step).Result);
    }

    [UiFact]
    public void The_command_palette_finds_menu_commands_with_their_keys()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Command palette…");
        AutomationElement list = Pick(studio, "Type a command", "Commands", out AutomationElement box);
        box.Patterns.Value.Pattern.SetValue("save all");
        Assert.NotNull(Row(studio, list, "File > Save all (Ctrl+Shift+S)"));
        box.Patterns.Value.Pattern.SetValue("go to definition");
        Assert.NotNull(Row(studio, list, "Keys > Go to definition (F12)"));   // a command of the key map without a menu item
    }

    [UiFact]
    public void The_shortcut_overview_lists_and_searches_the_keys()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Options", "Keyboard shortcuts…");
        AutomationElement window = Retry.WhileNull(() => studio.FindAnywhere("Keyboard shortcuts"), Wait, Step).Result
            ?? throw new TimeoutException("the shortcut overview did not open");
        AutomationElement search = Retry.WhileNull(
            () => window.FindFirstDescendant(studio.By.ByName("Search the shortcuts").And(studio.By.ByControlType(ControlType.Edit))), Wait, Step).Result
            ?? throw new TimeoutException("no search box");
        studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Command palette (every command, searchable)")), Wait, Step).Result);
        search.Patterns.Value.Pattern.SetValue("piano ctrl+q");
        studio.Need(Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Piano roll: quantize the selection (or all notes)")), Wait, Step).Result);
        UiAssert.True(Retry.WhileFalse(() => window.FindFirstDescendant(studio.By.ByName("Save")) is null, Wait, Step).Result, "the search did not filter");
    }

    [UiFact]
    public void The_last_project_comes_back_with_its_tabs_at_the_next_start()
    {
        Dictionary<string, string> reopen = new() { ["AMPLE_STUDIO_REOPEN"] = "1" };   // the UI tests do not reopen tabs without this hook
        using StudioApp first = StudioApp.Start(environment: reopen);
        first.WaitForTab("song.amplet");
        File.WriteAllText(Path.Combine(first.ProjectFolder, "notes.md"), "# notes\n");
        first.CloseApp();   // the window remembers the project and its one tab
        string scratch = first.ScratchFolder;
        string settingsFile = Path.Combine(scratch, "settings.json");
        JsonObject settings = JsonNode.Parse(StudioApp.TextOf(settingsFile))!.AsObject();
        JsonObject documents = settings.First(p => p.Key.Equals("Documents", StringComparison.OrdinalIgnoreCase)).Value!.AsObject();
        JsonArray tabs = documents.First(p => p.Key.Equals("LastTabs", StringComparison.OrdinalIgnoreCase)).Value!.AsArray();
        Assert.Contains(tabs, t => t!["Path"]!.GetValue<string>() == "song.amplet");

        // a second tab, the active one, as if it had been open too: both come back and the notes are in front
        documents["ReopenLast"] = true;   // a first start has it off: a new person chooses a project
        foreach (JsonNode? tab in tabs) tab!["Active"] = false;
        tabs.Add(new JsonObject { ["Path"] = "notes.md", ["Caret"] = 3, ["Active"] = true });
        tabs.Add(new JsonObject { ["Path"] = "../outside.md", ["Active"] = false });   // text from the file: never opened
        File.WriteAllText(settingsFile, settings.ToJsonString());
        using StudioApp second = StudioApp.Start(scratch, reopen);
        second.WaitForTab("notes.md");
        second.WaitForTab("song.amplet");
        Assert.Null(second.DocumentTab("outside.md"));
    }

    private static AutomationElement Pick(StudioApp studio, string boxName, string listName, out AutomationElement box)
    {
        box = Retry.WhileNull(() => studio.FindAnywhere(boxName), Wait, Step).Result ?? throw new TimeoutException($"'{boxName}' did not open");
        return Retry.WhileNull(() => studio.FindAnywhere(listName), Wait, Step).Result ?? throw new TimeoutException($"no list '{listName}'");
    }

    private static AutomationElement? Row(StudioApp studio, AutomationElement list, string name) =>
        Retry.WhileNull(() => list.FindFirstDescendant(studio.By.ByName(name).And(studio.By.ByControlType(ControlType.ListItem))), Wait, Step).Result;
}
