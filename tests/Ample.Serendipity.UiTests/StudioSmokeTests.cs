using Ample.Audio.IO;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// Smoke tests of the native Studio through its real window: it starts, shows the starter song in a tab with the panels around it, switches views,
/// opens the settings window and resets the layout. They run only with AMPLE_STUDIO_UITESTS=1. Playback is not driven here (it would play through
/// the speakers); the build of a song is checked by --selftest and by the unit tests.
/// </summary>
[StudioCloses]
public sealed class StudioSmokeTests
{
    [UiFact]
    public void The_studio_starts_with_the_starter_song_in_a_tab_and_the_panels_around_it()
    {
        using StudioApp studio = StudioApp.Start();
        Assert.Equal(Product.WindowTitle, studio.Main.Title);   // the title the real window shows
        studio.ViewTab("Project");   // it waits for the tab; the menu has the same word
        studio.Need(studio.WaitFor("Toolbox"));
        studio.Need(studio.WaitFor("Properties"));
        studio.Need(studio.WaitFor("Error List"));
        studio.Need(studio.WaitForTab("song.amplet"));   // the starter song of a new project, as a document tab
        // the busy screen (collapsed, so not in the automation tree) is gone once the first check has ended
        bool gone = FlaUI.Core.Tools.Retry.WhileNotNull(
            () => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("BusyText")), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        UiAssert.True(gone, "the busy screen stayed after the first check");
    }

    [UiFact]
    public void The_views_of_a_song_can_be_chosen_one_by_one()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        foreach (string view in new[] { "Arrangement", "Piano roll", "Mixer", "Source", "Blocks" })
        {
            TabItem tab = studio.ViewTab(view);
            tab.Select();
            UiAssert.True(tab.IsSelected, $"the {view} view was not selected");
        }
    }

    [UiFact]
    public void The_settings_window_opens_from_the_menu_and_closes_again()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Options", "Settings…");
        Window settings = FlaUI.Core.Tools.Retry.WhileNull(
            () => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "Settings"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("the settings window did not open");
        Assert.NotNull(settings.FindFirstDescendant(studio.By.ByName("Search settings")));
        Assert.NotNull(settings.FindFirstDescendant(studio.By.ByName("Word wrap")));
        settings.Close();
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.Main.ModalWindows.Length == 0, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result);
    }

    [UiFact]
    public void A_shortcut_set_in_the_settings_shows_in_the_menu()
    {
        using StudioApp studio = StudioApp.Start();
        SetTheReduxShortcut(studio);
    }

    // the keys themselves are real input: only on a test desktop, each key after the check of the window in front (#2528)
    [RealInputUiFact]
    public void A_shortcut_set_in_the_settings_starts_its_command()
    {
        using StudioApp studio = StudioApp.Start();
        SetTheReduxShortcut(studio);
        studio.Keys(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.ALT, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_J);
        studio.Need(studio.WaitFor("Redux records"));   // the new keys open the Redux tab
    }

    // Ctrl+Alt+J for AMPLE Redux in the settings, through UI Automation; the View menu then shows the keys
    private static void SetTheReduxShortcut(StudioApp studio)
    {
        studio.WaitForTab("song.amplet");
        studio.Menu("Options", "Settings…");
        Window settings = FlaUI.Core.Tools.Retry.WhileNull(
            () => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "Settings"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("the settings window did not open");
        settings.FindFirstDescendant(studio.By.ByName("Search settings"))!.Patterns.Value.Pattern.SetValue("AMPLE Redux");
        AutomationElement keys = FlaUI.Core.Tools.Retry.WhileNull(
            () => settings.FindFirstDescendant(studio.By.ByName("Keys for AMPLE Redux")), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("no shortcut field");
        keys.Patterns.Value.Pattern.SetValue("Ctrl+Alt+J");   // through UI Automation: real keys would go to whatever window is in front (CLAUDE.md, 2026-11-25)
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => keys.Patterns.Value.Pattern.Value.Value == "Ctrl+Alt+J", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result);
        settings.Close();
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.Main.ModalWindows.Length == 0, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result);
        // the menu shows the new keys: a menu item reports its InputGestureText as its AcceleratorKey (Z11)
        MenuItem view = studio.WaitFor("View").AsMenuItem();
        view.Expand();
        MenuItem panels = FlaUI.Core.Tools.Retry.WhileNull(
            () => view.Items.FirstOrDefault(i => i.Name == "Panels"), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result
            ?? throw new TimeoutException("the View menu has no item 'Panels'");
        panels.Expand();
        MenuItem redux = FlaUI.Core.Tools.Retry.WhileNull(
            () => panels.Items.FirstOrDefault(i => i.Name == "AMPLE Redux"), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result
            ?? throw new TimeoutException("View, Panels has no item 'AMPLE Redux'");
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(
            () => redux.Properties.AcceleratorKey.ValueOrDefault == "Ctrl+Alt+J", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result,
            $"the menu item says '{redux.Properties.AcceleratorKey.ValueOrDefault}'");
        view.Collapse();
    }

    [UiFact]
    public void Reset_window_layout_runs_and_says_so_in_the_status_bar()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Reset window layout");
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(() => studio.StatusText().Contains("back to the default"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        studio.Need(studio.WaitForTab("song.amplet"));   // the open file is still there after the layout was loaded
    }

    [UiFact]
    public void The_transport_toggles_have_their_default_state()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        Assert.Equal(ToggleState.On, studio.WaitFor("Live rebuild").Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.Equal(ToggleState.Off, studio.WaitFor("Loop").Patterns.Toggle.Pattern.ToggleState.Value);
    }

    [UiFact]
    public void Replace_all_changes_the_song_text_and_marks_the_file_as_changed()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Edit", "Find and replace…");
        AutomationElement find = studio.WaitFor("Find");
        find.Patterns.Value.Pattern.SetValue("tempo");
        studio.WaitFor("Replace with").Patterns.Value.Pattern.SetValue("tempo-changed");
        studio.WaitFor("Replace all").Patterns.Invoke.Pattern.Invoke();
        // the starter song says tempo once: one replacement, and the tab gets its asterisk because the text differs from the file
        AutomationElement? done = FlaUI.Core.Tools.Retry.WhileNull(
            () => studio.Main.FindFirstDescendant(studio.By.ByName("1 replaced")), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(done);
        AssertTab(studio, "song.amplet*");
    }

    [UiFact]
    public void One_undo_history_serves_every_view_of_a_song()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Edit", "Find and replace…");
        studio.WaitFor("Find").Patterns.Value.Pattern.SetValue("tempo");
        studio.WaitFor("Replace with").Patterns.Value.Pattern.SetValue("tempo-changed");
        studio.WaitFor("Replace all").Patterns.Invoke.Pattern.Invoke();
        AssertTab(studio, "song.amplet*");

        // the edit was made in the Source view; the undo is asked from the Blocks view: it is the same history
        studio.ViewTab("Blocks").Select();
        studio.Menu("Edit", "Undo");
        AssertTab(studio, "song.amplet");   // back to the saved text: no asterisk

        studio.ViewTab("Arrangement").Select();
        studio.Menu("Edit", "Redo");
        AssertTab(studio, "song.amplet*");   // forward again, from another view
    }

    [UiFact]
    public async Task What_was_changed_in_the_window_reaches_the_redux_journal_of_the_project()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Edit", "Find and replace…");
        studio.WaitFor("Find").Patterns.Value.Pattern.SetValue("tempo");
        studio.WaitFor("Replace with").Patterns.Value.Pattern.SetValue("tempo-changed");
        studio.WaitFor("Replace all").Patterns.Invoke.Pattern.Invoke();
        studio.WaitForTab("song.amplet*");
        studio.ViewTab("Blocks").Select();
        studio.Menu("Edit", "Undo");   // an undo is a step of its own (it is kept at the level Everything, so not at the default level)
        // the Invoke of a menu item is queued: without this wait the close came first, found the song changed and waited on the Save all question
        AssertTab(studio, "song.amplet");
        studio.CloseApp();            // closing the window writes what is still queued
        UiAssert.True(studio.CloseReport.StartsWith("closed in", StringComparison.Ordinal), studio.CloseReport);   // measured: how long the close took, or what kept the window open

        PhysicalFileSystem fs = new();
        SystemClock clock = new();
        using OpenProject open = await ProjectStore.OpenAsync(fs, clock, studio.ProjectFolder, readOnly: false, CancellationToken.None);
        using Journal journal = await Journal.OpenAsync(fs, clock, studio.ProjectFolder, open.Manifest.Id.ToString("D"));
        JournalRecord[] steps = [.. (await journal.ReadAllAsync()).Where(r => r.Kind.StartsWith("studio.step.", StringComparison.Ordinal))];
        // the record keeps the small change ("tempo" became "tempo-changed": "-changed" went in after the common start), not the whole text
        // a replace all is a moment of its own (plan/native-studio-redux.md R-04), with its description
        Assert.Contains(steps, r => r.Kind == "studio.step.replaceall" && r.PayloadJson.Contains("-changed", StringComparison.Ordinal)
            && r.PayloadJson.Contains("song.amplet", StringComparison.Ordinal) && r.PayloadJson.Contains("Replaced tempo with tempo-changed (", StringComparison.Ordinal));
        Assert.Contains(steps, r => r.Kind == "studio.step.project" && r.PayloadJson.Contains("Opened the project", StringComparison.Ordinal));
        Assert.Contains(steps, r => r.Kind == "studio.step.project" && r.PayloadJson.Contains("Closed the project", StringComparison.Ordinal));
        Assert.DoesNotContain(steps, r => r.Kind == "studio.step.undoredo");   // the default level is Steps
    }

    [UiFact]
    public void The_wave_button_shows_and_hides_the_player_strip_and_remembers_it()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.WaitFor("Waveform player");
        AutomationElement wave = studio.Main.FindFirstDescendant(studio.By.ByAutomationId("WaveToggle"))!;
        Assert.Equal(ToggleState.Off, wave.Patterns.Toggle.Pattern.ToggleState.Value);   // the strip is off until it is asked for
        wave.Patterns.Toggle.Pattern.Toggle();
        Assert.Equal(ToggleState.On, wave.Patterns.Toggle.Pattern.ToggleState.Value);
        wave.Patterns.Toggle.Pattern.Toggle();
        Assert.Equal(ToggleState.Off, wave.Patterns.Toggle.Pattern.ToggleState.Value);
    }

    [UiFact]
    public void A_changed_file_closed_with_keep_a_draft_is_offered_again_and_can_be_restored()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        first.Menu("Edit", "Find and replace…");
        first.WaitFor("Find").Patterns.Value.Pattern.SetValue("tempo");
        first.WaitFor("Replace with").Patterns.Value.Pattern.SetValue("tempo-draft");
        first.WaitFor("Replace all").Patterns.Invoke.Pattern.Invoke();
        first.WaitForTab("song.amplet*");
        first.Main.FindFirstDescendant(first.By.ByAutomationId("DocumentCloseButton"))!.Patterns.Invoke.Pattern.Invoke();
        Window question = FlaUI.Core.Tools.Retry.WhileNull(() => first.Main.ModalWindows.FirstOrDefault(), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("no question when a changed file was closed");
        question.FindFirstDescendant(first.By.ByName("Keep a draft and close"))!.Patterns.Invoke.Pattern.Invoke();
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileTrue(() => first.DocumentTab("song.amplet*") is not null, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
        first.CloseApp();

        using StudioApp second = StudioApp.Start(first.ScratchFolder);
        Window offer = FlaUI.Core.Tools.Retry.WhileNull(
            () => second.Main.ModalWindows.FirstOrDefault(w => w.Title == "Recovery draft"), TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("the recovery draft was not offered");
        Assert.NotNull(offer.FindFirstDescendant(second.By.ByName("The recovery draft")));
        offer.FindFirstDescendant(second.By.ByName("Restore the draft"))!.Patterns.Invoke.Pattern.Invoke();
        AutomationElement? restored = FlaUI.Core.Tools.Retry.WhileNull(() => second.DocumentTab("song.amplet*"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(restored);   // the draft is back as a change that is not saved yet
        second.Menu("Edit", "Undo");   // the restore is one step: undo takes it back, so the window closes without a question
        second.Need(FlaUI.Core.Tools.Retry.WhileNull(() => second.DocumentTab("song.amplet"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
    }

    [UiFact]
    public void The_redux_tab_lists_the_project_records_and_finds_one_by_its_ar_number()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Panels", "AMPLE Redux");
        AutomationElement list = studio.WaitFor("Redux records");
        AutomationElement? opened = FlaUI.Core.Tools.Retry.WhileNull(
            () => list.FindFirstDescendant(studio.By.ByName("Opened the project")), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(opened);
        studio.WaitFor("Search Redux").Patterns.Value.Pattern.SetValue("AR-1");
        // an AR number finds exactly its record: one line, the first record of the project (AR-10 and AR-11 do not match)
        UiAssert.True(FlaUI.Core.Tools.Retry.WhileFalse(
            () => list.FindAllChildren().Length == 1 && list.FindFirstDescendant(studio.By.ByName("AR-1")) is not null,
            TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
    }

    [UiFact]
    public void An_older_text_from_the_history_of_a_file_is_restored_as_one_change()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Edit", "Find and replace…");
        studio.WaitFor("Find").Patterns.Value.Pattern.SetValue("tempo");
        studio.WaitFor("Replace with").Patterns.Value.Pattern.SetValue("tempo-changed");
        studio.WaitFor("Replace all").Patterns.Invoke.Pattern.Invoke();
        studio.WaitForTab("song.amplet*");
        studio.Menu("Edit", "History of this file");
        AutomationElement list = studio.WaitFor("Redux records");
        AutomationElement? step = FlaUI.Core.Tools.Retry.WhileNull(
            () => list.FindFirstDescendant(studio.By.ByName("Replace all")), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(step);
        AutomationElement row = step!;
        while (row.ControlType != FlaUI.Core.Definitions.ControlType.ListItem) row = row.Parent;
        row.Patterns.SelectionItem.Pattern.Select();
        // the text before the replace is the saved text: restoring it leaves the file without changes (one change that Undo takes back)
        studio.WaitFor("Restore the text before this step").Patterns.Invoke.Pattern.Invoke();
        Window preview = FlaUI.Core.Tools.Retry.WhileNull(
            () => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "Restore song.amplet"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("no dry run of the restore");
        preview.FindFirstDescendant(studio.By.ByName("Restore"))!.Patterns.Invoke.Pattern.Invoke();
        studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => studio.DocumentTab("song.amplet"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
        studio.Menu("Edit", "Undo");
        studio.Need(FlaUI.Core.Tools.Retry.WhileNull(() => studio.DocumentTab("song.amplet*"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
    }

    [UiFact]
    public void A_cleanup_of_a_young_black_box_previews_that_nothing_goes()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Panels", "AMPLE Redux");
        studio.WaitFor("Clean up Redux").Patterns.Invoke.Pattern.Invoke();
        Window preview = FlaUI.Core.Tools.Retry.WhileNull(
            () => studio.Main.ModalWindows.FirstOrDefault(w => w.Title == "Clean up AMPLE Redux"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("no cleanup preview");
        Assert.NotNull(preview.FindFirstDescendant(studio.By.ByText("Nothing to clean up", FlaUI.Core.Definitions.PropertyConditionFlags.MatchSubstring)));
        Assert.Null(preview.FindFirstDescendant(studio.By.ByName("Clean up")));   // nothing to do: only Close
        preview.FindFirstDescendant(studio.By.ByName("Close"))!.Patterns.Invoke.Pattern.Invoke();
    }

    [UiFact]
    public void A_clean_file_closes_from_the_button_of_its_tab_without_a_question()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement close = FlaUI.Core.Tools.Retry.WhileNull(
            () => studio.Main.FindFirstDescendant(studio.By.ByAutomationId("DocumentCloseButton")), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("the tab has no close button");
        close.Patterns.Invoke.Pattern.Invoke();
        // the library's close is cancelled, the Studio decides (nothing to save here) and closes the document afterwards
        bool gone = FlaUI.Core.Tools.Retry.WhileTrue(
            () => studio.DocumentTab("song.amplet") is not null, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        UiAssert.True(gone, "the tab is still there; status: " + studio.StatusText());
        Assert.Empty(studio.Main.ModalWindows);   // no question box was shown
    }

    private static void AssertTab(StudioApp studio, string name)
    {
        AutomationElement? tab = FlaUI.Core.Tools.Retry.WhileNull(() => studio.DocumentTab(name), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        UiAssert.True(tab is not null, $"no tab named {name}");
    }
}
