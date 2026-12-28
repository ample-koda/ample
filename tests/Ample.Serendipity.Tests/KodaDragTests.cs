using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>A drag from Koda ends when another program takes the mouse, such as the screenshot of Windows. No real mouse is used.</summary>
public sealed class KodaDragTests
{
    [Fact]
    public void The_line_goes_when_the_mouse_is_taken_during_a_look() => WpfThread.Run(() =>
    {
        KodaLayer layer = new();
        List<Point?> line = [];
        int looked = 0;
        layer.Aiming += line.Add;
        layer.Aimed += (_, _) => looked++;
        layer.DragStart(new Point(10, 10), aim: true);
        layer.DragTo(new Point(60, 40));
        Assert.Equal([new Point(60, 40)], line);

        TakeMouse(layer);
        Assert.Equal([new Point(60, 40), null], line);
        layer.DragTo(new Point(90, 90));   // the pointer goes on without a button
        Assert.Equal(2, line.Count);
        Assert.Equal(0, looked);   // Koda looks at nothing: nobody let go on a thing
    });

    [Fact]
    public void A_move_ends_where_Koda_is_when_the_mouse_is_taken() => WpfThread.Run(() =>
    {
        KodaLayer layer = new();
        int moved = 0;
        layer.Moved += (_, _) => moved++;
        layer.DragStart(new Point(10, 10), aim: false);
        TakeMouse(layer);
        Assert.Equal(0, moved);   // a press without a move
        layer.DragStart(new Point(10, 10), aim: false);
        layer.DragTo(new Point(-60, -40));
        TakeMouse(layer);
        TakeMouse(layer);
        Assert.Equal(1, moved);
    });

    private static void TakeMouse(KodaLayer layer) =>
        Face(layer)!.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });

    private static KodaView? Face(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, i);
            if ((child as KodaView ?? Face(child)) is { } face) return face;
        }

        return null;
    }
}
