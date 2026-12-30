using FlaUI.Core.AutomationElements;

namespace Ample.Serendipity.UiTests;

/// <summary>The mixer through UI Automation (gap E7): the gain of a strip is a real slider that can be read and set without the mouse.</summary>
[StudioCloses]
public sealed class MixerAccessibilityUiTests
{
    [UiFact]
    public void The_gain_of_a_mixer_strip_can_be_read_and_set_through_a_range_value_pattern()
    {
        using StudioApp studio = StudioApp.Start();
        studio.WaitForTab("song.amplet");
        studio.Menu("View", "Mixer");   // a tab that is not shown has no controls in the automation tree
        studio.WaitFor("sq mix · 1 gain");   // the sliders are controls, so they are in the automation tree (a plain panel is not)
        AutomationElement gain = studio.Main.FindAllDescendants().FirstOrDefault(e => (e.Properties.Name.ValueOrDefault ?? string.Empty).EndsWith(" gain", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("no gain slider in the automation tree");
        FlaUI.Core.Patterns.IRangeValuePattern range = gain.Patterns.RangeValue.Pattern;
        Assert.Equal(-60, range.Minimum.Value);
        Assert.Equal(48, range.Maximum.Value);   // what the language allows
        range.SetValue(-6);
        Assert.Equal(-6, range.Value.Value);
    }
}
