namespace Ample.Serendipity.Tests;

/// <summary>The tint of a block: the web's names and colours, a quoted or unknown value, and the dot that toggles.</summary>
public sealed class BlockTintsTests
{
    [Fact]
    public void The_names_are_the_ones_of_the_web_and_the_language()
    {
        Assert.Equal(Ample.Language.Parser.TintNames, BlockTints.All.Select(t => t.Name));
        Assert.Equal(24, BlockTints.All.Select(t => t.Colour).Distinct().Count());
        Assert.Equal("Light coral", BlockTints.LabelOf("lightcoral"));
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x66, 0x33, 0x99), BlockTints.ColourOf("rebeccapurple"));   // a name of HTML that WPF does not know
        foreach ((string name, System.Windows.Media.Color colour) in BlockTints.All.Skip(8).Where(t => t.Name != "rebeccapurple"))
            Assert.Equal((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(name), colour);
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x4C, 0x9B, 0xFF), BlockTints.ColourOf("blue"));
    }

    [Theory]
    [InlineData("blue", "blue")]
    [InlineData("\"teal\"", "teal")]
    [InlineData("  red ", "red")]
    [InlineData("royalblue", "royalblue")]
    [InlineData("royal blue", "")]
    [InlineData("magenta", "")]
    [InlineData(null, "")]
    public void A_written_value_gives_its_name(string? value, string name)
    {
        Assert.Equal(name, BlockTints.NameOf(value));
        Assert.Equal(name.Length > 0, BlockTints.ColourOf(value).HasValue);
    }

    [Fact]
    public void A_click_on_the_tint_in_use_takes_it_away_and_another_dot_sets_it()
    {
        Assert.Null(BlockTints.Toggle("blue", "blue"));
        Assert.Null(BlockTints.Toggle("\"blue\"", "blue"));
        Assert.Equal("red", BlockTints.Toggle("blue", "red"));
        Assert.Equal("red", BlockTints.Toggle(string.Empty, "red"));
    }
}
