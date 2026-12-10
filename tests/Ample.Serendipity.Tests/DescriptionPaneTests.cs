namespace Ample.Serendipity.Tests;

/// <summary>The description pane of the properties: it grows to its text instead of cutting the last line (owner, 2026-12-01).</summary>
public sealed class DescriptionPaneTests
{
    [Theory]
    [InlineData(30, 800, 44)]       // a short text: the smallest pane
    [InlineData(118, 800, 120)]     // four lines (the midi-clip description that was cut at 80): all of it
    [InlineData(500, 800, 320)]     // a long text: 40 % of the panel, the rest scrolls
    [InlineData(118, 100, 80)]      // a low panel still gets the old 80 px
    public void The_pane_takes_the_height_of_its_text_within_limits(double wanted, double panel, double expected) =>
        Assert.Equal(expected, PropertiesPanel.DescriptionHeight(wanted, panel));
}
