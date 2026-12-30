using System.Windows;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The play position is taken anywhere on its line and follows the pointer until it is let go. The slider's own press moved the value once and left the mouse
/// free: nothing followed the pointer, and the playback put the line back (2026-12-29).
/// </summary>
public sealed class PositionSliderTests
{
    private static void With(Action<PositionSlider, List<string>> test) => WpfThread.Run(() =>
    {
        PositionSlider line = new() { Minimum = 0, Maximum = 200, Width = 400, Height = 11, Value = 25 };
        line.SetResourceReference(FrameworkElement.StyleProperty, "BarPositionSlider");
        line.Measure(new Size(400, 11));
        line.Arrange(new Rect(0, 0, 400, 11));
        List<string> said = [];
        line.DragBegan += () => said.Add(FormattableString.Invariant($"began at {line.Value:0}"));
        line.DragDone += seconds => said.Add(FormattableString.Invariant($"done at {seconds:0}"));
        line.DragCancelled += () => said.Add("cancelled");
        test(line, said);
    });

    [Fact]
    public void The_place_follows_the_pointer_from_the_press_to_the_release() => With((line, said) =>
    {
        line.Press(300);
        Assert.Equal(150, line.Value);
        line.MoveTo(100);
        Assert.Equal(50, line.Value);
        line.MoveTo(-80);   // past the ends it stays on the line
        Assert.Equal(0, line.Value);
        line.MoveTo(900);
        Assert.Equal(200, line.Value);
        line.MoveTo(40);
        line.LetGo();
        Assert.Equal(["began at 25", "done at 20"], said);
        line.MoveTo(300);   // the pointer passes by without a press
        line.LetGo();
        Assert.Equal(20, line.Value);
        Assert.Equal(2, said.Count);
    });

    [Fact]
    public void A_drag_that_loses_the_mouse_does_not_jump() => With((line, said) =>
    {
        line.Press(300);
        line.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.LostMouseCaptureEvent });
        line.LetGo();
        Assert.Equal(["began at 25", "cancelled"], said);
        Assert.False(line.Dragging);
    });

    [Fact]
    public void A_press_reaches_the_drag_and_not_the_slider_below() => With((line, said) =>
    {
        MouseButtonEventArgs press = new(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
        line.RaiseEvent(press);
        Assert.True(press.Handled);
        Assert.True(line.Dragging);
        line.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
        Assert.False(line.Dragging);
        Assert.Equal(2, said.Count);
        Assert.StartsWith("done", said[1], StringComparison.Ordinal);
    });
}
