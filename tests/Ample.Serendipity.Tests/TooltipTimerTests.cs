using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A tooltip that opens does not stop the timers of the Studio. WPF gives every tooltip a timer for the time it shows, by default int.MaxValue ms (24.8 days), and compares the
/// times of two timers by subtracting two ints. A timer that is a moment late is then further than an int from the tooltip's: the difference wraps, WPF takes the tooltip for the
/// first one, asks Windows to wake it in 24 days, and no timer ticks until another one starts or stops.
/// </summary>
public sealed class TooltipTimerTests
{
    [Fact]
    public void A_timer_that_is_late_when_a_tooltip_opens_still_ticks() => WpfThread.Run(() =>
    {
        Button button = new() { ToolTip = "a tip" };
        int ticks = Late(() =>
        {
            DispatcherTimer shows = new() { Interval = TimeSpan.FromMilliseconds(ToolTipService.GetShowDuration(button)) };   // as PopupControlService.ShowToolTip
            shows.Start();
            return shows.Stop;
        });
        Assert.True(ticks > 0, "the late timer never ticked");
    });

    // the test above guards the repair. In this one WPF opens the tooltip itself: without the repair it failed under Wine and passed on Windows 11 (one run, 2026-12-29)
    [Fact]
    public void A_timer_that_is_late_when_WPF_opens_a_tooltip_still_ticks() => WpfThread.Run(() =>
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        Type type = typeof(ToolTipService).Assembly.GetType("System.Windows.Controls.PopupControlService", throwOnError: true)!;
        object service = type.GetProperty("Current", any)!.GetValue(null)!;
        Button button = new() { ToolTip = "a tip" };
        new Window { Content = button, Width = 200, Height = 100, ShowActivated = false, ShowInTaskbar = false }.Show();
        WpfThread.PumpUntil(() => button.IsLoaded, 300);
        int ticks = Late(() =>
        {
            type.GetMethod("ShowToolTip", any)!.Invoke(service, [button, false]);
            object timer = type.GetProperty("CurrentToolTipTimer", any)!.GetValue(service)!;
            Assert.True(((DispatcherTimer)timer).IsEnabled);
            return () => type.GetMethod("DismissToolTips", any)!.Invoke(service, null);
        });
        Assert.True(ticks > 0, "the late timer never ticked");
    });

    // how often a timer ticks in a second that was due already when `open` ran; the second is counted by the thread pool, as a timer started here would wake the other one
    private static int Late(Func<Action> open)
    {
        int ticks = 0;
        DispatcherTimer late = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        late.Tick += (_, _) => ticks++;
        late.Start();
        long until = Environment.TickCount64 + 60;
        SpinWait.SpinUntil(() => Environment.TickCount64 > until);
        Action close = open();
        DispatcherFrame frame = new();
        Dispatcher ui = Dispatcher.CurrentDispatcher;
        using (Timer second = new(_ => ui.InvokeAsync(() => frame.Continue = false, DispatcherPriority.Send), null, 1000, Timeout.Infinite)) Dispatcher.PushFrame(frame);
        close();
        late.Stop();
        return ticks;
    }
}
