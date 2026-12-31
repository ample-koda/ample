using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// While the Studio waits for an answer it has a button in the taskbar. Most dialogs leave that to the main window (<c>ShowInTaskbar = false</c>), which is right as long as that window is seen.
/// A question that opens before it is seen (the first start) had no button at all, and behind another window it looked as if the program had not started. One rule for every dialog: a window
/// that waits while the main window is not seen gets a button of its own, stands in the middle of the screen and comes to the front. Only for the windows of the thread of the main window: the
/// window of the start has a thread of its own, is no question, and may not ask anything of the main window.
/// </summary>
internal static class StartQuestions
{
    private static readonly ConditionalWeakTable<Window, object> Seen = [];
    private static volatile Rule? rule;
    private static int classHandler;

    /// <summary>Starts the rule for every window of this thread, the one of the main window (once by the App; a test for a moment).</summary>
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

        rule = new Rule(mainSeen, Dispatcher.CurrentDispatcher);
        return new Stop();
    }

    /// <summary>Whether Windows shows a window: its own <c>IsVisible</c> is true from the first moment of Show, also while nothing is on the screen yet.</summary>
    /// <param name="window">The window.</param>
    /// <returns>True when it is shown, also when it is minimized: it has its button then.</returns>
    internal static bool IsSeen(Window window) => new WindowInteropHelper(window).Handle is var handle && handle != IntPtr.Zero && IsWindowVisible(handle);

    private static void Sized(object sender, SizeChangedEventArgs e)
    {
        if (sender is Window window) Look(window);
    }

    /// <summary>A window got its first size: it is looked at once it waits. On the thread of that window, which need not be the one of the rule.</summary>
    /// <param name="window">The window.</param>
    internal static void Look(Window window)
    {
        if (rule is not { } now || window.Dispatcher != now.Thread || !Seen.TryAdd(window, Seen)) return;
        // ShowDialog makes the thread modal only after the window is shown, so it is asked once the window waits
        window.Dispatcher.BeginInvoke(() => Bring(window), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// For the question that comes the moment the window of the start is gone: the main window is seen by then, but the program lost the front with the start window, so the
    /// question would open behind another program without a button. It gets a button, the middle of the screen and the front.
    /// </summary>
    /// <param name="window">The question; call it when the window is shown (ContentRendered).</param>
    internal static void BringToFront(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!window.IsVisible) return;
        Place(window);
        // Windows gives the front to a window that is topmost for a moment; Activate alone is refused when another program has it
        window.Topmost = true;
        window.Activate();
        window.Topmost = false;
    }

    private static void Bring(Window window)
    {
        if (rule is not { } now || now.MainSeen() || !ComponentDispatcher.IsThreadModal || !window.IsVisible) return;
        // ShowDialog disables every other window of the thread: only the enabled one waits
        if (!IsWindowEnabled(new WindowInteropHelper(window).Handle)) return;
        Place(window);
        window.Activate();
    }

    private static void Place(Window window)
    {
        window.ShowInTaskbar = true;
        Rect area = SystemParameters.WorkArea;
        window.Left = area.Left + Math.Max(0, (area.Width - window.ActualWidth) / 2);
        window.Top = area.Top + Math.Max(0, (area.Height - window.ActualHeight) / 2);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);

    private sealed record Rule(Func<bool> MainSeen, Dispatcher Thread);

    private sealed class Stop : IDisposable
    {
        public void Dispose() => rule = null;
    }
}
