namespace Ample.Serendipity.UiTests;

/// <summary>
/// A slow first start (a cold start after a build on the test VM): the UI thread is busy while the window is already shown. The test must still reach the window's
/// own tree and its song tab, not a plain window element that UI Automation gave while the Studio did not answer.
/// </summary>
[StudioCloses]
public sealed class FirstStartUiTests
{
    [UiFact]
    public void The_song_tab_shows_after_a_start_that_holds_the_ui_thread()
    {
        using StudioApp studio = StudioApp.Start(environment: new Dictionary<string, string> { ["AMPLE_STUDIO_UITEST_HOLD_MS"] = "1500" });
        studio.WaitForTab("song.amplet");
        UiAssert.True(studio.Main.Properties.FrameworkId.ValueOrDefault == "WPF", $"main window framework '{studio.Main.Properties.FrameworkId.ValueOrDefault}'");
    }
}
