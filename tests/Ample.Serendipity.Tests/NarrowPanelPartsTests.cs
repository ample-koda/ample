using System.Windows;
using System.Windows.Controls;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The parts of the mapping list keep their words and buttons in a narrow panel. No window is made.</summary>
public sealed class NarrowPanelPartsTests
{
    // Pins: at 480 the button "Remove mapping" was cut off, at 360 it was gone
    [Theory]
    [InlineData(480)]
    [InlineData(360)]
    public void A_long_name_leaves_the_button_of_a_head_in_the_panel(double width) => WpfThread.Run(() =>
    {
        SectionHead head = new("Knob 1 of the first port: cutoff of lead (lead has sections and does not read cutoff)");
        Button remove = new() { Content = "Remove mapping" };
        head.Add(remove);
        head.Measure(new Size(width, double.PositiveInfinity));
        head.Arrange(new Rect(head.DesiredSize));
        head.UpdateLayout();
        Rect at = remove.TransformToAncestor(head).TransformBounds(new Rect(remove.RenderSize));
        Assert.True(at.Width >= remove.DesiredSize.Width - 0.5 && at.Right <= width + 0.5, $"the button is at {at.Left}..{at.Right} of {width}");
    });

    // Pins: "Momentary" was cut off in a narrow panel
    [Theory]
    [InlineData(600, 1)]
    [InlineData(120, 3)]
    public void A_choice_that_does_not_fit_stands_one_under_the_other(double width, int rows) => WpfThread.Run(() =>
    {
        SegmentedChoice choice = new("Works as", [new("Button", "a"), new("Toggle", "b"), new("Momentary", "c")], 0);
        choice.Measure(new Size(width, double.PositiveInfinity));
        Assert.Equal(rows, choice.Rows);
    });

    // Pins: on two lines the g of the first touched the É of the second. The room of a line does not depend on the font
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_lines_of_a_name_do_not_touch(bool head) => WpfThread.Run(() =>
    {
        const string odd = "Agjpqy ÉÅ 1 (CC 21): cutoff of Agjpqy ÉÅ";
        InlineMessage message = new();
        message.Show(MessageKind.Info, odd);
        FrameworkElement part = head ? new SectionHead(odd) : message;
        part.Measure(new Size(200, double.PositiveInfinity));
        TextBlock words = Texts(part).Single(t => t.Text == odd);
        double letters = words.FontSize;
        int lines = (int)Math.Round(words.DesiredSize.Height / words.LineHeight);
        Assert.True(lines >= 2, $"{words.DesiredSize.Height} high");
        Assert.True(words.DesiredSize.Height - words.Margin.Top - words.Margin.Bottom >= (lines * letters * 1.4) - 0.5, $"{lines} lines in {words.DesiredSize.Height}");
        Assert.Equal(LineStackingStrategy.MaxHeight, words.LineStackingStrategy);

        static IEnumerable<TextBlock> Texts(DependencyObject of) => LogicalTreeHelper.GetChildren(of).OfType<DependencyObject>()
            .SelectMany(c => c is TextBlock t ? [t] : Texts(c));
    });

    [Fact]
    public void The_column_that_takes_the_room_is_never_narrower_than_its_least()
    {
        Assert.Equal(190, DataTable.StretchWidth(500, 560, 190));
        Assert.Equal(1000 - 560 - SystemParameters.VerticalScrollBarWidth - 8, DataTable.StretchWidth(1000, 560, 190));
    }
}
