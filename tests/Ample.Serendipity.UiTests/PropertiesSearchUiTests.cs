using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The Properties search finds the options of the sections (#1828) in the real window, with UI Automation patterns only (no mouse, no keys): a band that is not
/// written opens while the search finds one of its options, the search stays when another block is chosen and shows that block's options, and clearing it leaves
/// the closed band closed. Behind the experimental switch (AMPLE_EXPERIMENTAL=sections).
/// </summary>
[StudioCloses]
public sealed class PropertiesSearchUiTests
{
    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\npeq eq2 {\n  band3_hz 900 Hz\n  band3_gain 3 dB\n"
        + "  band 1 { slope 24 }\n  band 8 { hz 1000 Hz }\n}\n\npeq eq3 {\n  band 2 { hz 500 Hz }\n}\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [UiFact]
    public void The_search_finds_section_options_follows_the_chosen_block_and_leaves_closed_bands_closed()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch, new Dictionary<string, string> { ["AMPLE_EXPERIMENTAL"] = "sections" });
        studio.WaitForTab("song.amplet");
        studio.ChooseBlock("eq2");
        AutomationElement Band7() => studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Section band7 (not written)")), Wait, Poll).Result);
        UiAssert.True(Band7().Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value == ExpandCollapseState.Collapsed, "band 7 starts closed");

        TextBox search = studio.WaitFor("Search Properties").AsTextBox();
        search.Patterns.Value.Pattern.SetValue("hz");
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("hz of band7")), Wait, Poll).Result);
        UiAssert.True(Band7().Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value == ExpandCollapseState.Expanded, "band 7 is open while the search finds its hz");
        UiAssert.True(studio.Main.FindFirstDescendant(studio.By.ByName("slope of band1 24")) is null, "an option that does not match is hidden");
        UiAssert.True(studio.Main.FindFirstDescendant(studio.By.ByName("Section band8 (not written)")) is null, "eq2 writes band 8");

        studio.ChooseBlock("eq3");   // the search stays and shows the options of the chosen block
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("hz of band2")), Wait, Poll).Result);
        // "hz of band8" is in both blocks (the search opens every band it matches, also one eq3 does not write); eq2 writes band 8, eq3 does not
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Section band8 (not written)")), Wait, Poll).Result);

        studio.ChooseBlock("eq2");
        search.Patterns.Value.Pattern.SetValue(string.Empty);
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("slope of band1 24")), Wait, Poll).Result);
        UiAssert.True(Band7().Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value == ExpandCollapseState.Collapsed, "band 7 is closed again after the search");
    }
}
