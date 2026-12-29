using System.Windows;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// Only when a UI test starts the Studio (AMPLE_STUDIO_UITEST_LAYOUT=1): lays out every window by itself every 100 ms. In a session without an active desktop WPF can hold back
/// layout and rendering, and then the panels exist in the model but have no elements for UI Automation (empty Properties, empty Project panel). A layout that is already
/// valid costs nothing.
/// </summary>
internal static class UiTestLayout
{
    internal const string Variable = "AMPLE_STUDIO_UITEST_LAYOUT";

    /// <summary>The theme a UI test asks for (only together with <see cref="Variable"/>), or null: its settings file stays away, so a first start stays one.</summary>
    internal static string? Theme => Environment.GetEnvironmentVariable(Variable) == "1" && Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_THEME") is { Length: > 0 } name ? name : null;

    /// <summary>The test hook of a slow first start: the UI thread is held this many milliseconds right after the window is shown (a cold start on a slow PC).</summary>
    internal const string HoldVariable = "AMPLE_STUDIO_UITEST_HOLD_MS";

    private static DispatcherTimer? timer;

    /// <summary>Starts the timer when the variable is set to 1.</summary>
    /// <param name="app">The application.</param>
    internal static void StartIfRequested(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (timer is not null || Environment.GetEnvironmentVariable(Variable) != "1") return;
        timer = new DispatcherTimer(DispatcherPriority.Normal, app.Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            foreach (Window window in app.Windows.OfType<Window>().ToArray())
            {
                if (window.IsLoaded) window.UpdateLayout();
            }
        };
        timer.Start();
    }

    /// <summary>
    /// Only when a UI test asks for it (AMPLE_STUDIO_UITEST_HOLD_MS=1..60000): holds the UI thread right after the window is shown, as a cold first start on a slow PC does
    /// (JIT, a virus scan of the new build). UI Automation then gets no answer from the window and gives the test a plain window element without the WPF tree.
    /// </summary>
    /// <param name="app">The application.</param>
    internal static void HoldAfterShowIfRequested(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!int.TryParse(Environment.GetEnvironmentVariable(HoldVariable), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int ms)
            || ms is < 1 or > 60000) return;
        app.Dispatcher.BeginInvoke(DispatcherPriority.Send, () => Thread.Sleep(ms));
    }
}
