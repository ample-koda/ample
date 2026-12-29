using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The window with the name and the colour of a channel, a block or a line.</summary>
public sealed class NameColourWindowTests
{
    [Fact]
    public void The_colour_of_now_is_chosen_and_another_one_or_none_can_be() => WpfThread.Run(() =>
    {
        NameColourWindow window = new("Name", " bass ", "Letters.", NameColourWindow.BlockColours, "blue");
        try
        {
            Assert.Equal(new NameColour("bass", "blue"), window.Chosen);
            window.Dots.Single(d => d.Value == "red").Button.IsChecked = true;
            foreach ((System.Windows.Controls.RadioButton button, string? value) in window.Dots) if (value == "blue") button.IsChecked = false;   // no window is shown, so the group does not do it
            Assert.Equal("red", window.Chosen.Colour);
            window.Dots.Single(d => d.Value == "red").Button.IsChecked = false;
            window.Dots[^1].Button.IsChecked = true;
            Assert.Null(window.Chosen.Colour);
            Assert.Single(window.Dots, d => d.Value is null);
            Assert.Equal(25, window.Dots.Count);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_colour_that_is_none_of_the_palette_stays() => WpfThread.Run(() =>
    {
        NameColourWindow window = new("Name", "kick", "Letters.", NameColourWindow.ChannelColours, "#123456");
        try
        {
            Assert.Equal("#123456", window.Chosen.Colour);
            Assert.True(window.Custom.IsChecked);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Every_colour_of_a_channel_is_one_that_a_sequence_takes_and_reads_back()
    {
        Assert.Equal(24, NameColourWindow.ChannelColours.Select(c => c.Value).Distinct().Count());
        Assert.All(NameColourWindow.ChannelColours, c => Assert.Equal(c.Colour, NameColourWindow.Read(c.Value)));
        Assert.Null(Ample.Language.SequenceEdits.SettingProblem(NameColourWindow.ChannelColours.Select(c => ("color", (string?)c.Value))));
        Assert.Null(NameColourWindow.Read("red"));
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), NameColourWindow.Read("#123456"));
    }
}
