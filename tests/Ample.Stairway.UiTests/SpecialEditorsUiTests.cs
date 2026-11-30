using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Stairway.UiTests;

/// <summary>
/// The windows of the special editors of group I (plan/native-studio-gaps.md I10, I11): View > Templates and beats lists the built-in beats and View > Samples and
/// packs opens its tabs. Only UI Automation patterns, no real key or click.
/// </summary>
public sealed class SpecialEditorsUiTests
{
    [UiFact]
    public void Templates_and_beats_lists_the_beats_of_the_catalogue()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Templates and beats…");
        AutomationElement? window = Retry.WhileNull(() => studio.FindAnywhere("Templates and beats"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(window);
        AutomationElement? beats = Retry.WhileNull(() => window.FindFirstDescendant(studio.By.ByName("Beats").And(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.List))),
            TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(beats);
        Assert.True(Retry.WhileFalse(() => beats.FindAllChildren().Length > 0, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result);
        window.AsWindow().Close();
    }

    [UiFact]
    public void Samples_and_packs_opens_with_its_two_tabs()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Samples and packs…");
        AutomationElement? window = Retry.WhileNull(() => studio.FindAnywhere("Samples and packs"), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(window);
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Sample sets of the project")));
        Assert.NotNull(window.FindFirstDescendant(studio.By.ByName("Packs")));
        window.AsWindow().Close();
    }
}
