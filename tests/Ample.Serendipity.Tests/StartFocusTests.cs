using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Ample.Serendipity.Startup;

namespace Ample.Serendipity.Tests;

/// <summary>The main window has the keyboard after the window of the start, with real windows on the screen.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class StartFocusTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]   // the splash never came in front: the main window still asks
    [InlineData(false, true, false)]   // the person went to another program
    public void The_main_window_asks_for_the_keyboard_unless_the_person_left_the_splash(bool ours, bool splashHadIt, bool asks) =>
        Assert.Equal(asks, StartStage.TakesKeyboard(ours, splashHadIt));

    [Fact]
    public void A_person_who_chose_a_project_in_the_splash_gets_the_main_window_in_front_whatever_has_the_front_then() =>
        Assert.True(StartStage.TakesKeyboard(ours: false, splashHadIt: true, chose: true));

    [VisibleWindowsFact]
    public void The_main_window_has_the_keyboard_after_the_splash() => Check(maximised: false);

    [VisibleWindowsFact]
    public void A_main_window_that_fills_the_screen_has_the_keyboard_after_the_splash() => Check(maximised: true);

    [VisibleWindowsFact]
    public void A_window_that_fills_its_screen_and_the_splash_come_on_the_screen_where_it_stood() => WpfThread.Run(() =>
    {
        // a screen beside the first: without one this says nothing
        double left = SystemParameters.VirtualScreenLeft < 0 ? SystemParameters.VirtualScreenLeft + 100 : SystemParameters.PrimaryScreenWidth + 100;
        Assert.True(SystemParameters.VirtualScreenWidth > SystemParameters.PrimaryScreenWidth + 400, "this machine has one screen");
        Rect kept = new(left, SystemParameters.VirtualScreenTop + 400, 700, 500);
        Window main = new() { WindowStartupLocation = WindowStartupLocation.Manual, Left = kept.Left, Top = kept.Top, Width = kept.Width, Height = kept.Height, ShowActivated = false };
        Window splash = new() { Width = 640, Height = 424, ShowActivated = false };
        MainWindow.FillItsScreen(main);
        new StartScreen(kept).Put(splash);
        try
        {
            main.Show();
            splash.Show();
            WpfThread.PumpUntil(() => true, 300);
            Assert.Equal(WindowState.Maximized, main.WindowState);
            Point corner = main.PointToScreen(default), opposite = main.PointToScreen(new Point(main.ActualWidth, main.ActualHeight)), middle = splash.PointToScreen(new Point(320, 212));
            Assert.True(new Rect(corner, opposite).Contains(middle), $"the window fills {corner} to {opposite}, the middle of the splash is {middle}");
            Assert.NotInRange(middle.X, 0, SystemParameters.PrimaryScreenWidth);
        }
        finally
        {
            splash.Close();
            main.Close();
        }
    });

    private static void Check(bool maximised) => WpfThread.Run(() =>
    {
        List<string> seen = [];
        StartOptions options = new(StartColours.Of(StudioTheme.Dark), StartLook.Letters, LoadLook.Blocks, Still: false);
        using StartStage stage = new(options);
        WpfThread.PumpUntil(() => Foreground() != "another program", 0, 10_000, "the splash is in front");
        seen.Add("splash: " + Foreground());
        Window main = new() { Left = 100, Top = 100, Width = 500, Height = 300, Title = "main of a test" };
        if (maximised) main.WindowState = WindowState.Maximized;
        try
        {
            stage.Hide(main);
            main.Show();
            WpfThread.PumpUntil(() => true, 700);
            seen.Add("main behind the curtain: " + Foreground());
            stage.Finish();
            WpfThread.PumpUntil(() => stage.Show.Gone.IsCompleted, 1500, 10_000, "the splash is gone");
            seen.Add("after: " + Foreground());
            Assert.True(main.IsActive && GetForegroundWindow() == new WindowInteropHelper(main).Handle, string.Join("; ", seen));
            Assert.True(main.IsKeyboardFocusWithin || System.Windows.Input.Keyboard.FocusedElement is not null, "no keyboard; " + string.Join("; ", seen));
        }
        finally
        {
            main.Close();
        }
    });

    private static string Foreground()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero) return "no window";
        _ = GetWindowThreadProcessId(window, out uint process);
        return process == Environment.ProcessId ? "a window of ours" : "another program";
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
