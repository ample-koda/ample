using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// While the Studio waits for an answer it has a button in the taskbar. Most dialogs leave that to the main window (<c>ShowInTaskbar = false</c>), which is right as long as that window is seen.
/// A question that opens before it is seen (the first start) had no button at all, and behind another window it looked as if the program had not started. One rule for every dialog: a window
/// that waits while the main window is not seen gets a button of its own, stands in the middle of the screen and comes to the front.
/// </summary>
internal static class StartQuestions
{
    private static readonly ConditionalWeakTable<Window, object> Seen = [];
    private static Func<bool>? mainIsSeen;
    private static int classHandler;

    /// <summary>Starts the rule for every window of the process (once by the App; a test for a moment).</summary>
    /// <param name="mainSeen">Whether the main window can be seen now.</param>
    /// <returns>What ends it.</returns>
    internal static IDisposable Watch(Func<bool> mainSeen)
    {
        ArgumentNullException.ThrowIfNull(mainSeen);
        if (Interlocked.Exchange(ref classHandler, 1) == 0)
        {
            // SizeChanged and not Loaded, as in ShotWindows: WPF raises Loaded only on windows with a handler of their own
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(Sized));
        }

        mainIsSeen = mainSeen;
        return new Stop();
    }

    /// <summary>Whether Windows shows a window: its own <c>IsVisible</c> is true from the first moment of Show, also while nothing is on the screen yet.</summary>
    /// <param name="window">The window.</param>
    /// <returns>True when it is shown, also when it is minimized: it has its button then.</returns>
    internal static bool IsSeen(Window window) => new WindowInteropHelper(window).Handle is var handle && handle != IntPtr.Zero && IsWindowVisible(handle);

    private static void Sized(object sender, SizeChangedEventArgs e)
    {
        if (mainIsSeen is null || sender is not Window window || !Seen.TryAdd(window, Seen)) return;
        // ShowDialog makes the thread modal only after the window is shown, so it is asked once the window waits
        window.Dispatcher.BeginInvoke(() => Bring(window), DispatcherPriority.Loaded);
    }

    private static void Bring(Window window)
    {
        if (mainIsSeen is not { } seen || seen() || !ComponentDispatcher.IsThreadModal || !window.IsVisible) return;
        // ShowDialog disables every other window of the thread: only the enabled one waits
        if (!IsWindowEnabled(new WindowInteropHelper(window).Handle)) return;
        window.ShowInTaskbar = true;
        Rect area = SystemParameters.WorkArea;
        window.Left = area.Left + Math.Max(0, (area.Width - window.ActualWidth) / 2);
        window.Top = area.Top + Math.Max(0, (area.Height - window.ActualHeight) / 2);
        window.Activate();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);

    private sealed class Stop : IDisposable
    {
        public void Dispose() => mainIsSeen = null;
    }
}
