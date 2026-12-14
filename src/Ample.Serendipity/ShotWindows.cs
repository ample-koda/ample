using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The windows of a picture run (--shot) never take the focus: the main window lies beside the screens with no taskbar button, and no window of the UI thread
/// is activated (also the editors, dialogs and panels a picture opens). A picture run on the owner's PC took the focus from the window the owner worked in
/// (2026-12-13).
/// </summary>
internal static class ShotWindows
{
    private const int CbtHook = 5;       // WH_CBT
    private const int CbtActivate = 5;   // HCBT_ACTIVATE

    private static readonly HookProc Refuse = (code, wParam, lParam) =>
    {
        if (code != CbtActivate) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        Interlocked.Increment(ref refused);
        return 1;   // 1: the window is not activated
    };

    private static int refused;

    /// <summary>Gets how many activations were refused (a test).</summary>
    internal static int Refused => Volatile.Read(ref refused);

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    /// <summary>Whether the arguments start a picture run.</summary>
    /// <param name="args">The arguments of the program.</param>
    /// <returns>True for --shot with a file.</returns>
    internal static bool IsShot(IReadOnlyList<string> args) => args.Count >= 2 && args[0] == "--shot";

    /// <summary>Makes the main window of a picture run quiet and puts it beside the screens (it draws the same picture there).</summary>
    /// <param name="window">The window.</param>
    internal static void OffScreen(Window window)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        Aside(window);
    }

    /// <summary>Gets whether a picture run is on (set once by the App for --shot; the tests turn it on for a moment).</summary>
    internal static bool On => Volatile.Read(ref trace) is not null;

    /// <summary>Gets or sets the place of the screens for the check of the windows (null: the real screens; a test gives its own).</summary>
    internal static Rect? ScreensForTest { get; set; }

    private static Rect Screens => ScreensForTest
        ?? new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    /// <summary>
    /// Starts the rules of a picture run for the whole process: a dialog that waits for an answer is closed with its default, and a window that is shown on a
    /// screen is put beside the screens (with <paramref name="aside"/>); both are written to the trace of the picture.
    /// </summary>
    /// <param name="picture">The PNG of the picture; the trace is written next to it.</param>
    /// <param name="aside">Whether windows go beside the screens (not when the owner watches a demo).</param>
    /// <returns>What ends it (the tests).</returns>
    internal static IDisposable Start(string picture, bool aside = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(picture);
        if (Interlocked.Exchange(ref classHandler, 1) == 0)
        {
            // SizeChanged and not Loaded: WPF raises Loaded only on windows with a handler of their own, and a window gets its size in Show, before it is seen
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(WindowSized));
        }

        putAside = aside;
        Volatile.Write(ref trace, picture + ".trace.txt");
        return new Stop();
    }

    /// <summary>Writes a step to the trace of the picture run (nothing outside one).</summary>
    /// <param name="step">The step.</param>
    internal static void Trace(string step)
    {
        if (Volatile.Read(ref trace) is not { } file) return;
        try
        {
            File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss.fff ", CultureInfo.InvariantCulture) + step + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a trace that cannot be written must not end the picture run
        }
    }

    /// <summary>Puts a window beside the screens (left of the leftmost screen).</summary>
    /// <param name="window">The window.</param>
    internal static void Aside(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Screens.Left - 4000;
        window.Top = Screens.Top;
    }

    /// <summary>Whether a part of a window lies on a screen.</summary>
    /// <param name="window">The window.</param>
    /// <returns>True when it can be seen.</returns>
    internal static bool OnAScreen(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        double width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        double height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        if (double.IsNaN(window.Left) || double.IsNaN(window.Top)) return true;
        return new Rect(window.Left, window.Top, double.IsNaN(width) ? 1 : Math.Max(1, width), double.IsNaN(height) ? 1 : Math.Max(1, height)).IntersectsWith(Screens);
    }

    // every window of a picture run, as it is shown: a dialog that waits is closed with its default answer (nobody answers it), a window on a screen goes aside
    private static void WindowSized(object sender, SizeChangedEventArgs e)
    {
        if (!On || sender is not Window window) return;   // SizeChanged is direct: a handler of the class Window hears only windows
        string name = window.GetType().Name + (string.IsNullOrEmpty(window.Title) ? string.Empty : " \"" + window.Title + "\"");
        // ShowDialog makes the thread modal only after the window is shown: asked once the window waits (no picture shows a dialog that way, they show theirs without waiting)
        if (Seen.TryAdd(window, Seen)) window.Dispatcher.BeginInvoke(() => CloseIfWaiting(window, name), DispatcherPriority.Background);
        if (putAside && OnAScreen(window))
        {
            Trace("window put beside the screens: " + name);
            Aside(window);
        }
    }

    private static void CloseIfWaiting(Window window, string name)
    {
        if (!On || !ComponentDispatcher.IsThreadModal || !window.IsVisible) return;
        // ShowDialog disables every other window of the thread: only the enabled one is the dialog that waits (never the main window behind it)
        if (new WindowInteropHelper(window).Handle is var hwnd && (hwnd == IntPtr.Zero || !IsWindowEnabled(hwnd))) return;
        Trace("dialog closed with its default (a picture run has nobody to answer): " + name);
        window.Close();
    }

    private static readonly ConditionalWeakTable<Window, object> Seen = [];
    private static string? trace;
    private static bool putAside;
    private static int classHandler;


    /// <summary>Refuses the activation of every window of the calling thread until the result is disposed (a hook of this thread only).</summary>
    /// <returns>What ends it.</returns>
    internal static IDisposable HoldActivation()
    {
        IntPtr hook = SetWindowsHookEx(CbtHook, Refuse, IntPtr.Zero, GetCurrentThreadId());
        if (hook == IntPtr.Zero) Trace("no hook against activation (SetWindowsHookEx error " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + "): windows can take the focus");
        return new Unhook(hook);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private sealed class Stop : IDisposable
    {
        public void Dispose() => Volatile.Write(ref trace, null);
    }

    private sealed class Unhook(IntPtr hook) : IDisposable
    {
        private IntPtr hook = hook;

        public void Dispose()
        {
            if (hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }
}
