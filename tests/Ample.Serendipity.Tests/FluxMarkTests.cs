using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The colours of the mark of AMPLE Flux stand out against what is behind them: 3.0 for the mark (a graphic), 4.5 for the name (small text), counted from the colours
/// in the code for every theme. Review of #3672: the bright colours had 1.6 to 2.9 against white and against the blue status bar.
/// </summary>
public sealed class FluxMarkTests
{
    private static readonly Color PanelOfDark = Color.FromRgb(0x25, 0x25, 0x26);

    [Theory]
    [InlineData(StudioTheme.Dark)]
    [InlineData(StudioTheme.Neon)]
    [InlineData(StudioTheme.Metal)]
    public void The_mark_and_the_name_stand_out_against_the_panel_of_every_theme(string theme) => Stands(StudioTheme.Map(PanelOfDark, theme));

    [Theory]
    [InlineData(0xFF, 0xFF, 0xFF)]   // a light fill (Windows in a light high contrast)
    [InlineData(0xF3, 0xF3, 0xF3)]
    [InlineData(0x00, 0x00, 0x00)]
    public void A_fill_that_no_theme_has_yet_gets_the_colours_that_stand_out_against_it(byte r, byte g, byte b) => Stands(Color.FromRgb(r, g, b));

    [Fact]
    public void The_bright_colours_are_for_a_dark_fill_and_the_deep_ones_for_a_light_fill()
    {
        Assert.Equal(FluxMark.Bright, FluxMark.PairOn(PanelOfDark));
        Assert.Equal(FluxMark.Deep, FluxMark.PairOn(Colors.White));
        Assert.Equal(21, FluxMark.Ratio(Colors.Black, Colors.White), 2);
        Assert.InRange(FluxMark.Ratio(FluxMark.Bright.To, Colors.White), 2.8, 2.9);   // what was measured in the review: too little
    }

    private static void Stands(Color fill)
    {
        (Color from, Color to, Color dot) = FluxMark.PairOn(fill);
        Assert.All(new[] { from, to }, c => Assert.True(FluxMark.Ratio(c, fill) >= 4.5, $"{c} on {fill}: {FluxMark.Ratio(c, fill):0.00}"));
        Assert.True(FluxMark.Ratio(dot, fill) >= 3.0, $"the dot {dot} on {fill}: {FluxMark.Ratio(dot, fill):0.00}");
    }
}
