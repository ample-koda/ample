using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The Song Log (O2, Z10): its tab is in the default layout, View > Song Log shows it with its session switches and the CLI output button, and a switch says
/// in the status bar that it is for this session only. UI Automation patterns only (no real key or click).
/// </summary>
[StudioCloses]
public sealed class SongLogUiTests
{
    [UiFact]
    public void The_song_log_tab_is_in_the_default_layout_and_opens_from_the_view_menu_with_its_switches()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement? tab = Retry.WhileNull(
            // a docking tab item is named after its layout class; its text ("Song Log") is a child of it, as for the document tabs (StudioApp.DocumentTab)
            () => studio.Main.FindAllDescendants(studio.By.ByName("Song Log")).FirstOrDefault(e => e.Parent?.ControlType == ControlType.TabItem),
            TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(tab);   // the default layout has the tab next to the Error List and the Build Log
        studio.Menu("View", "Panels", "Song Log");
        AutomationElement panel = Retry.WhileNull(
            () => studio.Main.FindAllDescendants(studio.By.ByName("Song Log")).FirstOrDefault(e => e.ControlType != ControlType.TabItem && e.ControlType != ControlType.MenuItem && !e.IsOffscreen),
            TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException("View > Song Log did not show the panel");
        // in the window (a named UserControl is not in the UI Automation tree), and the combo box, not its label of the same name
        studio.Need(studio.Main.FindFirstDescendant(studio.By.ByName("Log level").And(studio.By.ByControlType(ControlType.ComboBox))));
        studio.Need(studio.Main.FindFirstDescendant(studio.By.ByName("CLI output")));
        ComboBox assertions = studio.Main.FindFirstDescendant(studio.By.ByName("Assertions").And(studio.By.ByControlType(ControlType.ComboBox)))?.AsComboBox()
            ?? throw new InvalidOperationException("no Assertions switch");
        assertions.Select("on");   // ExpandCollapse and SelectionItem patterns
        UiAssert.True(Retry.WhileFalse(() => studio.StatusText().Contains("Assertions: on, for this session only", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, studio.StatusText());
        AssertNoAsterisk(studio);   // the song is not changed by a session switch
    }

    private static void AssertNoAsterisk(StudioApp studio) => Assert.Null(studio.DocumentTab("song.amplet*"));
}
