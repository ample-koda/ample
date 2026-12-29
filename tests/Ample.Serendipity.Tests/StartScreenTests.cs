using System.Windows;
using Ample.Serendipity.Startup;

namespace Ample.Serendipity.Tests;

/// <summary>The window of the start stands on the screen where the main window comes.</summary>
public sealed class StartScreenTests
{
    private static readonly Size Splash = new(640, 424);
    private static readonly Rect Second = new(1920, 0, 2560, 1400);   // the work area of a screen at the right of the first

    [Theory]
    [InlineData(2000, 100)]
    [InlineData(1500, -300)]   // the main window sticks out at the left and the top
    [InlineData(4300, 1300)]   // and at the right and the bottom
    public void It_stands_in_the_middle_of_the_screen_wherever_the_main_window_is_on_it(double left, double top) =>
        Assert.Equal(new Point(1920 + 960, 488), new StartScreen(new Rect(left, top, 1200, 800)).Corner(Splash, Second));

    [Fact]
    public void Without_a_kept_place_there_is_none()
    {
        Assert.Null(StartScreen.Of(new PanelLayout()));
        Assert.Equal(
            new StartScreen(new Rect(5, 6, 1000, 700)),
            StartScreen.Of(new PanelLayout { WindowLeft = 5, WindowTop = 6, WindowWidth = 1000, WindowHeight = 700, Maximized = true }));
    }
}
