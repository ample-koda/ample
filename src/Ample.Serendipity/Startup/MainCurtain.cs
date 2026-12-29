using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Ample.Serendipity.Startup;

/// <summary>
/// Keeps the main window out of sight while it is made and filled: Windows draws it (cloaked), so the first moment it is seen it is whole. Its size, its place and whether it fills
/// the screen are not touched. <see cref="Open"/> works from every thread, twice is fine, and it does not need the thread of the window to be free.
/// </summary>
internal sealed class MainCurtain
{
    private const int Cloak = 13, Cloaked = 14;
    private readonly Window main;
    private readonly Lock gate = new();
    private IntPtr handle;
    private bool open;
    private IDisposable? quiet;

    private MainCurtain(Window main) => this.main = main;

    /// <summary>Gets a value indicating whether the window may be seen.</summary>
    internal bool IsOpen
    {
        get
        {
            lock (gate) return open;
        }
    }

    /// <summary>Draws the curtain before a window. It has to be done before the window is shown, on its thread.</summary>
    /// <param name="main">The window.</param>
    /// <returns>The curtain.</returns>
    internal static MainCurtain Before(Window main)
    {
        MainCurtain curtain = new(main);
        main.SourceInitialized += (_, _) => curtain.Draw();   // it has its handle and was never on the screen
        main.Closed += (_, _) => curtain.Open(activate: false);
        curtain.Quiet(true);
        return curtain;
    }

    /// <summary>Whether Windows hides a window that calls itself visible.</summary>
    /// <param name="window">The window.</param>
    /// <returns>True when it is cloaked.</returns>
    internal static bool Hides(Window window) =>
        DwmGetWindowAttribute(new WindowInteropHelper(window).Handle, Cloaked, out int why, sizeof(int)) == 0 && why != 0;

    /// <summary>Refuses to give the keyboard to a window of this thread, or allows it again: the main window would take it from the window of the start.</summary>
    /// <param name="on">Whether it is refused.</param>
    internal void Quiet(bool on)
    {
        quiet?.Dispose();
        quiet = on && !IsOpen ? ShotWindows.HoldActivation() : null;
    }

    /// <summary>Shows the window.</summary>
    /// <param name="activate">Whether it takes the keyboard.</param>
    /// <returns>True the first time.</returns>
    internal bool Open(bool activate)
    {
        lock (gate)
        {
            if (open) return false;
            open = true;
            Set(false);
        }

        if (main.CheckAccess()) Opened(activate);
        else main.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => Opened(activate));
        return true;
    }

    private void Draw()
    {
        lock (gate)
        {
            handle = new WindowInteropHelper(main).Handle;
            if (!open) Set(true);
        }
    }

    private void Opened(bool activate)
    {
        Quiet(false);
        if (handle == IntPtr.Zero || !IsWindow(handle)) return;
        Taskbar(handle);
        if (!activate) return;
        // Activate alone is refused while another program has the front; a window that is topmost for a moment gets it
        bool was = main.Topmost;
        main.Topmost = true;
        main.Activate();
        main.Topmost = was;
    }

    private void Set(bool on)
    {
        if (handle == IntPtr.Zero) return;
        int value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, Cloak, ref value, sizeof(int));   // a Windows that does not know it shows the window a little early
    }

    // Windows gives a window its button when it comes into sight; this asks for it once more, which changes nothing when it is there
    private static void Taskbar(IntPtr window)
    {
        try
        {
            if (Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090")) is not { } known || Activator.CreateInstance(known) is not ITaskbarList bar) return;
            bar.HrInit();
            bar.AddTab(window);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotImplementedException)
        {
            // no taskbar
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr window);

    [ComImport]
    [Guid("56FDF342-FD6D-11d0-958A-006097C9A090")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList
    {
        void HrInit();

        void AddTab(IntPtr window);
    }
}
