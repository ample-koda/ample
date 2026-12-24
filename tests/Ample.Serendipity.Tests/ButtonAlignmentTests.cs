using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>A button puts its content where HorizontalContentAlignment says: the style of the Studio centred it always, so every list of buttons that asked for left was centred.</summary>
public sealed class ButtonAlignmentTests
{
    [Theory]
    [InlineData(null, 135)]
    [InlineData(HorizontalAlignment.Left, 11)]
    public void The_content_of_a_button_stands_where_it_asks(HorizontalAlignment? asked, double expected) => WpfThread.Run(() =>
    {
        Border content = new() { Width = 30, Height = 10 };
        Button button = new() { Content = content };
        if (asked is { } to) button.HorizontalContentAlignment = to;
        button.Measure(new Size(300, 40));
        button.Arrange(new Rect(0, 0, 300, 40));
        button.UpdateLayout();
        Assert.Equal(expected, content.TranslatePoint(new Point(0, 0), button).X, 1.0);
    });
}
