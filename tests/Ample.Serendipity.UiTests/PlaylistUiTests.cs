using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The Playlist of a song through UI Automation only (plan/native-studio-gaps.md L1): the tab is chosen with its selection pattern, the drawn view is found by its peer,
/// and what it shows is read from its item status. No key or mouse input is sent.
/// </summary>
public sealed class PlaylistUiTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(150);

    [UiFact]
    public void The_playlist_tab_shows_the_lines_of_the_song_through_its_peer()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.WaitFor("Playlist").AsTabItem().Select();   // the selection pattern, not a click
        AutomationElement view = Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByClassName("PlaylistView")), Patience, Poll).Result
            ?? throw new InvalidOperationException("no Playlist view in the automation tree");
        Assert.Equal("Playlist", view.Properties.Name.ValueOrDefault);
        UiAssert.True(view.Properties.IsKeyboardFocusable.ValueOrDefault);
        string status = Retry.WhileNull(
            () => view.Properties.ItemStatus.ValueOrDefault is { } s && s.EndsWith(" lines", StringComparison.Ordinal) ? s : null, Patience, Poll).Result
            ?? throw new TimeoutException("the view did not say its lines: \"" + view.Properties.ItemStatus.ValueOrDefault + "\"");
        int lines = int.Parse(status.Split(' ')[^2], System.Globalization.CultureInfo.InvariantCulture);
        UiAssert.True(lines >= 1, status);   // the starter song plays into its mix: at least one line
    }

    [UiFact]
    public void The_setting_hides_the_playlist_tab()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();   // the settings are written on closing

        string file = System.IO.Path.Combine(scratch, "settings.json");
        System.Text.Json.Nodes.JsonObject settings = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(file))!.AsObject();
        string appearanceKey = settings.Select(p => p.Key).First(k => k.Equals("Appearance", StringComparison.OrdinalIgnoreCase));
        System.Text.Json.Nodes.JsonObject appearance = settings[appearanceKey]!.AsObject();
        string tabKey = appearance.Select(p => p.Key).FirstOrDefault(k => k.Equals("PlaylistTab", StringComparison.OrdinalIgnoreCase)) ?? "playlistTab";
        appearance[tabKey] = false;
        System.IO.File.WriteAllText(file, settings.ToJsonString());

        using StudioApp second = StudioApp.Start(scratch);
        second.WaitForTab("song.amplet");
        second.WaitFor("Mixer");   // the view tabs are there
        bool hidden = Retry.WhileFalse(
            () => !second.Main.FindAllDescendants(second.By.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem))
                .Any(e => e.Properties.Name.ValueOrDefault == "Playlist" && !e.Properties.IsOffscreen.ValueOrDefault),
            Patience,
            Poll).Result;
        UiAssert.True(hidden, "the Playlist tab still shows");
    }
}
