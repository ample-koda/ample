using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Stairway.UiTests;

/// <summary>The Fuse controls of the transport (W38, W63, W65), through UI Automation only: Rec needs a Fuse playback, Fuse play writes its own run in the Build log.</summary>
public sealed class FuseTransportUiTests
{
    [UiFact]
    public void Rec_without_a_fuse_playback_says_so_and_stays_off()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        AutomationElement rec = Retry.WhileNull(() => studio.Main.FindFirstDescendant(c => c.ByAutomationId("RecordButton")), TimeSpan.FromSeconds(10)).Result!;
        studio.Menu("Play", "Record");   // the button acts on a Click, which the Toggle pattern does not raise: the menu item does the same as a click
        Assert.True(Retry.WhileFalse(() => studio.StatusText().StartsWith("Start the Fuse playback first", StringComparison.Ordinal), TimeSpan.FromSeconds(5)).Result,
            studio.StatusText());
        Assert.Equal(ToggleState.Off, rec.Patterns.Toggle.Pattern.ToggleState.Value);
    }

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
        // (the header line of the run reads "<kind>: <title>, <time>", so "Fuse: Fuse play: song.amplet, ...")
        bool shown = Retry.WhileFalse(
            () => studio.Main.FindAllDescendants().Any(e => e.Properties.Name.ValueOrDefault?.StartsWith("Fuse: Fuse play: song.amplet", StringComparison.Ordinal) == true)
                || studio.StatusText().StartsWith("Fuse play needs a master block", StringComparison.Ordinal),
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMilliseconds(250)).Result;
        Assert.True(shown, studio.StatusText());
    }
}
