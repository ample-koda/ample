using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>An error of a control that is drawn is one message, and the wheel beside the keys is drawn at every size of its panel.</summary>
public sealed class ErrorNoticeTests
{
    [Fact]
    public void An_error_that_comes_again_while_its_message_is_open_opens_no_second_one()
    {
        long now = 0;
        ErrorNotice notice = new(() => now);
        List<string> shown = [];
        void Open(string words)
        {
            shown.Add(words);
            if (shown.Count > 5) return;
            Assert.False(notice.Show(words, Open));   // the control is drawn again behind the message
            Assert.False(notice.Show("another", Open));
        }

        Assert.True(notice.Show("too small", Open));
        Assert.Equal(["too small"], shown);
        now = ErrorNotice.AgainMs - 1;
        Assert.False(notice.Show("too small", Open));
        Assert.True(notice.Show("another", shown.Add));
        now = ErrorNotice.AgainMs;
        Assert.True(notice.Show("too small", shown.Add));
        Assert.Equal(["too small", "another", "too small"], shown);
    }

    [Theory]
    [InlineData(22, 0)]
    [InlineData(22, 1)]
    [InlineData(22, 9.5)]
    [InlineData(3, 40)]
    [InlineData(22, 200)]
    public void The_wheel_is_drawn_at_any_size(double width, double height) => WpfThread.Run(() =>
    {
        foreach (double value in new[] { -1.0, 0, 1 })
        {
            BendWheel wheel = new() { Width = width, Height = height, Margin = new Thickness(0) };
            wheel.Show(value);
            wheel.Measure(new Size(width, height));
            wheel.Arrange(new Rect(0, 0, width, height));
            wheel.UpdateLayout();
            RenderTargetBitmap drawn = new(30, 210, 96, 96, PixelFormats.Pbgra32);
            drawn.Render(wheel);
        }
    });
}
