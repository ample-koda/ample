using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>AMPLE Metal, the default theme, through its real window: its own arrangement has the panels, the views and the mixer, and a song plays in it.</summary>
[StudioCloses]
public sealed class MetalThemeUiTests
{
    private static StudioApp Start() => StudioApp.Start(environment: new Dictionary<string, string> { ["AMPLE_STUDIO_UITEST_THEME"] = "metal" });

    [UiFact]
    public void The_views_can_be_chosen_and_the_mixer_stays_under_them()
    {
        using StudioApp studio = Start();
        studio.WaitForTab("song.amplet");
        studio.Need(studio.WaitFor("Search blocks and commands"));
        foreach (string view in new[] { "Blocks", "Source", "Arrangement", "Piano roll", "Lanes" })
        {
            TabItem tab = studio.ViewTab(view);
            tab.Select();
            UiAssert.True(tab.IsSelected, $"the {view} view was not selected");
            studio.Need(studio.WaitFor("sq mix · 1 gain"));   // the strips of the mixer, in the panel under the view
        }

        AutomationElement gain = studio.WaitFor("sq mix · 1 gain")!;
        gain.Patterns.RangeValue.Pattern.SetValue(-6);
        Assert.Equal(-6, gain.Patterns.RangeValue.Pattern.Value.Value);
    }

    [UiFact(plays: true)]
    public void A_song_plays_and_stops()
    {
        using StudioApp studio = Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Build", "Build and play");
        AutomationElement play = Retry.WhileNull(() => studio.Main.FindFirstDescendant(c => c.ByAutomationId("PlayButton")), TimeSpan.FromSeconds(10)).Result!;
        bool playing = Retry.WhileFalse(() => play.Properties.Name.ValueOrDefault == "Pause", TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(200)).Result;   // the button pauses while a song plays
        UiAssert.True(playing, studio.StatusText());
        Assert.Equal(FlaUI.Core.Definitions.ToggleState.On, play.Patterns.Toggle.Pattern.ToggleState.Value);
        studio.Menu("Play", "Stop");
        UiAssert.True(Retry.WhileFalse(() => play.Patterns.Toggle.Pattern.ToggleState.Value == FlaUI.Core.Definitions.ToggleState.Off, TimeSpan.FromSeconds(20)).Result, studio.StatusText());
    }
}
