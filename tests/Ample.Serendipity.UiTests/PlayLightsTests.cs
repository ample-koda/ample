using System.IO;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>The play lights switch (spec parity/play-fx: "the Lights switch turns the play lights off and on"): on by default; View > Play lights turns it off and the choice is kept.</summary>
[StudioCloses]
public sealed class PlayLightsTests
{
    [UiFact]
    public void The_lights_switch_starts_on_and_its_choice_is_kept_in_the_settings()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Play lights");   // the switch is in the board's zoom bar (drawn) and in the View menu; starting on, one click turns it off
        string file = Path.Combine(studio.ScratchFolder, "settings.json");
        bool kept = Retry.WhileFalse(
            () => File.Exists(file) && System.Text.RegularExpressions.Regex.IsMatch(StudioApp.TextOf(file), "\"playLights\"\\s*:\\s*false", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result;
        UiAssert.True(kept, File.Exists(file) ? StudioApp.TextOf(file) : "no settings file");
    }
}
