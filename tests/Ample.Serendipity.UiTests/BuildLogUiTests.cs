using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>The Build Log (plan/native-studio-build-log.md BL1): View > Build Log shows it, and a build writes its header, its blocks and a summary line into it.</summary>
[StudioCloses]
public sealed class BuildLogUiTests
{
    [UiFact]
    public void A_build_writes_its_blocks_and_a_summary_into_the_build_log()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Panels", "Build Log");
        studio.WaitFor("Search Build Log");
        studio.Menu("Build", "Build and play");
        AutomationElement? summary = Retry.WhileNull(
            () => studio.Main.FindAllDescendants().FirstOrDefault(e => e.Properties.Name.ValueOrDefault?.StartsWith("Built in ", StringComparison.Ordinal) == true
                && e.Properties.Name.ValueOrDefault.Contains("from the cache", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMilliseconds(250),
            ignoreException: true).Result;   // a line of the log that goes while it is read: UI Automation throws, the next look reads the new ones
        Assert.NotNull(summary);
        studio.Need(Retry.WhileNull(
            () => studio.Main.FindAllDescendants().FirstOrDefault(e => e.Properties.Name.ValueOrDefault?.StartsWith("Build and play: song.amplet", StringComparison.Ordinal) == true),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(250),
            ignoreException: true).Result);
        // the progress in the status bar is gone when no build runs
        UiAssert.True(Retry.WhileFalse(() => studio.FindAnywhere("Build progress") is not { IsOffscreen: false }, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result);
    }
}
