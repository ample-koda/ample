using System.Windows;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>What is grabbed beside its middle keeps that distance: a grab never changes a value by itself. No window is made.</summary>
[Collection(KnobTapeAlone.Name)]
[KnobsClean]
public sealed class GrabKeepsItsDistanceTests
{
    // Pins: a click on the head of a fader wrote the value under the pointer
    [Fact]
    public void A_fader_grabbed_beside_its_middle_stays_until_it_moves() => WpfThread.Run(() =>
    {
        FaderControl fader = new() { Position = 0.5 };
        int writes = 0;
        fader.Committed += _ => writes++;
        fader.Press(72, 124);   // the cap is at 62: 10 beside its middle
        fader.LetGo();
        Assert.Equal((0.5, 0), (fader.Position, writes));
        fader.Press(68, 124);
        fader.Drag(88, 124, false);
        Assert.Equal(0.7, fader.Position, 9);
        fader.Drag(68, 124, false);
        fader.LetGo();
        Assert.Equal((0.5, 0), (fader.Position, writes));
        fader.Press(100, 124);   // the empty track: the cap comes to the pointer
        fader.LetGo();
        Assert.Equal(1, writes);
    });

    // Pins: a handle grabbed beside its middle jumped to the pointer at the first movement
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void A_handle_of_the_envelope_there_and_back_writes_nothing(int handle) => WpfThread.Run(() =>
    {
        EnvEditor graph = new() { Width = 400, Height = 120 };
        graph.Measure(new Size(400, 120));
        graph.Arrange(new Rect(0, 0, 400, 120));
        graph.SetValues(220, 300, 80, 700);
        List<(double A, double D, double S, double R)> writes = [], heard = [];
        graph.Commit += writes.Add;
        graph.Moving += heard.Add;
        (double X, double Y)[] points = EnvShape.Points(graph.ActualWidth, graph.ActualHeight - 24, 220, 300, 80, 700);
        Point on = new(points[handle].X + 3, points[handle].Y + 20);
        graph.Press(on);
        graph.Drag(new Point(on.X + 0.001, on.Y));   // a hair: the values are those of the handle, not of the pointer
        (double A, double D, double S, double R) near = heard[^1];
        Assert.Equal((220, 300, 80, 700), (Math.Round(near.A), Math.Round(near.D), Math.Round(near.S), Math.Round(near.R)));
        graph.Drag(on);
        graph.LetGo();
        Assert.Empty(writes);
    });
}
