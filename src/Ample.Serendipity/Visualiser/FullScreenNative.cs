using System.Runtime.InteropServices;

namespace Ample.Serendipity;

/// <summary>The few window system calls of the true full screen: the monitors with their full rectangles, the window rectangle, and the placing in physical pixels.</summary>
internal static class FullScreenNative
{
    /// <summary>The message that says a window was moved, sized or restacked.</summary>
    internal const int WmWindowPosChanged = 0x0047;

    /// <summary>The message that says the dpi of the window changed (it was moved to a monitor with another scale).</summary>
    internal const int WmDpiChanged = 0x02E0;

    private const uint SwpNoActivate = 0x0010, SwpFrameChanged = 0x0020, SwpShowWindow = 0x0040;

    private delegate bool MonitorEnum(nint monitor, nint dc, nint rect, nint data);

    /// <summary>The full rectangles (rcMonitor, taskbar included) of every monitor, and their dpi.</summary>
    /// <returns>The monitors in pixels with the dpi of each.</returns>
    internal static List<(PxRect Rect, double Dpi)> Monitors()
    {
        List<(PxRect, double)> list = [];
        _ = EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info)) list.Add((new PxRect(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom), DpiOf(monitor)));
            return true;
        }, 0);
        return list;
    }

    /// <summary>The window rectangle on the screen.</summary>
    /// <param name="hwnd">The window.</param>
    /// <returns>The rectangle in pixels.</returns>
    internal static PxRect WindowRect(nint hwnd) => GetWindowRect(hwnd, out Rect r) ? new PxRect(r.Left, r.Top, r.Right, r.Bottom) : default;

    /// <summary>The size of the client area (what is inside the border and the title).</summary>
    /// <param name="hwnd">The window.</param>
    /// <returns>The width and height in pixels.</returns>
    internal static (int Width, int Height) ClientSize(nint hwnd) => GetClientRect(hwnd, out Rect r) ? (r.Right - r.Left, r.Bottom - r.Top) : (0, 0);

    /// <summary>Puts the window exactly on a rectangle of the screen, in physical pixels, without taking the focus.</summary>
    /// <param name="hwnd">The window.</param>
    /// <param name="r">The rectangle.</param>
    internal static void Place(nint hwnd, PxRect r) => SetWindowPos(hwnd, 0, r.Left, r.Top, r.Width, r.Height, SwpNoActivate | SwpFrameChanged | SwpShowWindow);

    private static double DpiOf(nint monitor) => GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 && x > 0 ? x : 96;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnum callback, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }
}
