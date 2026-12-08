using System.Windows;
using System.Windows.Threading;

namespace Ample.Stairway;

/// <summary>
/// Only when a UI test starts the Studio (AMPLE_STUDIO_UITEST_LAYOUT=1): lays out every window by itself every 100 ms. In a session without an active desktop WPF can hold back
/// layout and rendering, and then the panels exist in the model but have no elements for UI Automation (empty Properties, empty Solution Explorer). A layout that is already
/// valid costs nothing.
/// </summary>
internal static class UiTestLayout
{
    internal const string Variable = "AMPLE_STUDIO_UITEST_LAYOUT";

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
}
