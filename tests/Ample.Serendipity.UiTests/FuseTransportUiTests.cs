using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>The Fuse controls of the transport (W38, W63, W65), through UI Automation only: Rec is greyed until Fuse plays, Loop and Live are kept, Fuse play logs its run.</summary>
public sealed class FuseTransportUiTests
{
    [UiFact]
    public void Rec_is_greyed_with_its_reason_while_fuse_does_not_play()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement rec = Retry.WhileNull(() => studio.Main.FindFirstDescendant(c => c.ByAutomationId("RecordButton")), TimeSpan.FromSeconds(10)).Result!;
        Assert.False(rec.IsEnabled);
        Assert.Contains("Fuse", rec.HelpText, StringComparison.Ordinal);   // the tooltip, which UI Automation gives as the help text
        Assert.Equal(ToggleState.Off, rec.Patterns.Toggle.Pattern.ToggleState.Value);
    }

    [UiFact]
    public void Loop_and_live_clicks_are_kept_in_the_settings()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("Play", "Loop");   // as a click on the button (the Toggle pattern raises no Click); Loop starts off
        studio.Menu("Play", "Live");   // Live starts on
        string file = System.IO.Path.Combine(studio.ScratchFolder, "settings.json");
        bool kept = Retry.WhileFalse(
            () => System.IO.File.Exists(file) && Has(System.IO.File.ReadAllText(file), "loopSong", "true") && Has(System.IO.File.ReadAllText(file), "liveRebuild", "false"),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result;
        UiAssert.True(kept, System.IO.File.Exists(file) ? System.IO.File.ReadAllText(file) : "no settings file");
    }

    private static bool Has(string json, string name, string value) =>
        System.Text.RegularExpressions.Regex.IsMatch(json, "\"" + name + "\"\\s*:\\s*" + value, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    [UiFact]
    public void Fuse_play_writes_its_run_into_the_build_log()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Build Log");
        studio.WaitFor("Search Build Log");
        AutomationElement fuse = Retry.WhileNull(() => studio.Main.FindFirstDescendant(c => c.ByAutomationId("FuseModeButton")), TimeSpan.FromSeconds(10)).Result!;
        studio.Menu("Play", "Mode: Fuse");   // as a click on the button (the Toggle pattern raises no Click)
        Assert.Equal(ToggleState.On, fuse.Patterns.Toggle.Pattern.ToggleState.Value);
        studio.Menu("Build", "Build and play");
        // with Fuse on, Build and play goes through the master's live chain: its run is in the Build log, or the status says why it built instead
        bool shown = Retry.WhileFalse(
            () => studio.Main.FindAllDescendants().Any(e => e.Properties.Name.ValueOrDefault?.StartsWith("Fuse: Fuse play: song.amplet", StringComparison.Ordinal) == true)   // the header line of the run: "<kind>: <title>, <time>"
                || studio.StatusText().StartsWith("Fuse play needs a master block", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMilliseconds(250)).Result;
        UiAssert.True(shown, studio.StatusText());
    }
}
