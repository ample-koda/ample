using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>I6.1: the fade editor opens from the "Fade ..." button of the Properties panel of a block that has a fadeable parameter.</summary>
[StudioCloses]
public sealed class FadeFromPropertiesUiTests
{
    [UiFact]
    public void The_fade_button_of_the_properties_panel_opens_the_fade_editor()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.BlockBoard();
        Button? fade = null;
        foreach (string name in board.FindAllChildren(studio.By.ByControlType(ControlType.ListItem)).Select(c => c.Name).ToList())
        {
            studio.ChooseBlock(name);
            fade = Retry.WhileNull(() => studio.Main.FindAllDescendants(studio.By.ByControlType(ControlType.Button)).FirstOrDefault(b => b.Name.StartsWith("Fade ", StringComparison.Ordinal)),
                TimeSpan.FromSeconds(1)).Result?.AsButton();
            if (fade is not null) break;
        }

        Assert.NotNull(fade);
        fade!.Invoke();
        AutomationElement? opened = Retry.WhileNull(() => studio.Main.ModalWindows.FirstOrDefault(w => w.Title.StartsWith("Fade ", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(10)).Result;
        Assert.NotNull(opened);
    }
}
