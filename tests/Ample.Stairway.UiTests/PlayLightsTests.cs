using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Stairway.UiTests;

/// <summary>The Lights switch of the toolbar (spec parity/play-fx: "the Lights switch turns the play lights off and on"): it starts on and the choice is kept.</summary>
public sealed class PlayLightsTests
{
    [UiFact]
    public void The_lights_switch_starts_on_and_its_choice_is_kept_in_the_settings()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement lights = studio.WaitFor("Play lights");
        Assert.Equal(FlaUI.Core.Definitions.ToggleState.On, lights.Patterns.Toggle.Pattern.ToggleState.Value);
        lights.Patterns.Toggle.Pattern.Toggle();
        string file = Path.Combine(studio.ScratchFolder, "settings.json");
        bool kept = Retry.WhileFalse(
            () => File.Exists(file) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), "\"playLights\"\\s*:\\s*false", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result;
        UiAssert.True(kept, File.Exists(file) ? File.ReadAllText(file) : "no settings file");
    }
}
