using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>A colour of one's own: the picker, its place in the window with the name, and what the song keeps.</summary>
public sealed class ColourPickerTests
{
    [Fact]
    public void A_colour_goes_through_the_hue_and_back()
    {
        foreach ((_, Color colour) in BlockTints.All)
        {
            (double h, double s, double v) = ColourPicker.ToHsv(colour);
            Assert.Equal(colour, ColourPicker.FromHsv(h, s, v));
        }

        Assert.Equal(Color.FromRgb(255, 0, 0), ColourPicker.FromHsv(360, 1, 1));
        Assert.Equal(Color.FromRgb(0, 0, 0), ColourPicker.FromHsv(200, 1, 0));
    }

    [Fact]
    public void A_code_that_is_none_is_refused_with_a_reason_and_the_colour_stays() => WpfThread.Run(() =>
    {
        ColourPicker picker = new() { Colour = Color.FromRgb(0xFF, 0x88, 0x00) };
        Assert.Equal("#ff8800", picker.Code.Text);
        picker.Code.Text = "#ff88";
        Assert.NotNull(picker.Problem);
        Assert.Equal(Color.FromRgb(0xFF, 0x88, 0x00), picker.Colour);
        picker.Code.Text = "123456";
        Assert.Null(picker.Problem);
        Assert.Equal("#123456", BlockTints.Hex(picker.Colour));
    });

    [Fact]
    public void The_custom_dot_opens_the_picker_with_the_colour_of_now_and_gives_its_colour() => WpfThread.Run(() =>
    {
        NameColourWindow window = new("Name", "kick", "Letters.", NameColourWindow.BlockColours, "blue");
        try
        {
            Assert.Equal(System.Windows.Visibility.Collapsed, window.Picker.Visibility);
            window.Custom.IsChecked = true;
            Assert.Equal(System.Windows.Visibility.Visible, window.Picker.Visibility);
            Assert.Equal(BlockTints.ColourOf("blue"), window.Picker.Colour);
            window.Picker.Code.Text = "#ff8800";
            Assert.Equal("#ff8800", window.Chosen.Colour);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_colour_of_ones_own_is_written_in_quotes_and_read_back()
    {
        Assert.Equal("\"#ff8800\"", BlockTints.Written("#ff8800"));
        Assert.Equal("blue", BlockTints.Written("blue"));
        Assert.Equal("#ff8800", BlockTints.NameOf("\"#FF8800\""));
        Assert.Equal(Color.FromRgb(0xFF, 0x88, 0x00), BlockTints.ColourOf("\"#ff8800\""));
        Assert.Equal("#ff8800", BlockTints.NameOf("\"#ff8800\"   # warm"));
        Assert.Equal("#ff8800", BlockTints.NameOf("#ff8800   # warm"));
        Assert.Equal("blue", BlockTints.NameOf("blue   # cold"));
        Assert.Equal(string.Empty, BlockTints.NameOf("\"#ff88zz\""));
        Assert.Equal("#FF8800", BlockTints.LabelOf("#ff8800"));
    }
}
