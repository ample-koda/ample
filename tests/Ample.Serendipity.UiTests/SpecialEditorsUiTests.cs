using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The windows of the special editors of group I (plan/native-studio-gaps.md I10, I11): View > Templates and beats lists the built-in beats and View > Samples and
/// packs opens its tabs. Only UI Automation patterns, no real key or click.
/// </summary>
[StudioCloses]
public sealed class SpecialEditorsUiTests
{
    [UiFact]
    public void The_templates_panel_lists_the_beats_of_the_catalogue()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        // the panel is docked at the start, behind Project: the item takes it away and brings it back in front
        studio.Menu("View", "Panels", "Templates");
        studio.Menu("View", "Panels", "Templates");
        // the item shows the docked Templates panel (a card opens its form in a window): its list holds the cards of the beats of the catalogue and the templates
        AutomationElement list = studio.WaitFor("Templates list");
        UiAssert.True(Retry.WhileFalse(() => list.FindAllChildren().Length > 0, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
    }

    [UiFact]
    public void The_sample_window_opens_with_its_two_tabs()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Tools", "Choose a sample…");
        AutomationElement? window = Retry.WhileNull(() => studio.FindAnywhere("Choose a sample"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(window);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Sample sets of the project")));
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Packs")));
        window.AsWindow().Close();
    }
}
