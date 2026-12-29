using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Ample.Serendipity.Startup;

/// <summary>Where the main window will stand: the window of the start opens on that screen, not on the one with the mouse.</summary>
/// <param name="Main">The place of the main window that was kept.</param>
internal sealed record StartScreen(Rect Main)
{
    /// <summary>The place that was kept, or null for a window without one: it opens where Windows puts it.</summary>
    /// <param name="layout">The layout, after <see cref="PanelLayout.Normalize"/>.</param>
    /// <returns>The place.</returns>
    internal static StartScreen? Of(PanelLayout layout) =>
        layout is { WindowLeft: { } left, WindowTop: { } top, WindowWidth: { } width, WindowHeight: { } height }
            ? new StartScreen(new Rect(left, top, width, height))
            : null;

    /// <summary>The corner of the window of the start: in the middle of the screen of the main window.</summary>
    /// <param name="size">The size of the window of the start.</param>
    /// <param name="screen">The work area of the screen of the main window; empty when it is not known yet.</param>
    /// <returns>The corner.</returns>
    internal Point Corner(Size size, Rect screen)
    {
        Rect around = screen.IsEmpty ? Main : screen;
        return new Point(around.Left + (around.Width - size.Width) / 2, around.Top + (around.Height - size.Height) / 2);
    }

    /// <summary>Puts a window there, before it is shown.</summary>
    /// <param name="window">The window of the start.</param>
    internal void Put(Window window)
    {
        Size size = new(window.Width, window.Height);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        (window.Left, window.Top) = (Corner(size, Rect.Empty).X, Corner(size, Rect.Empty).Y);
        window.SourceInitialized += (_, _) =>
        {
            Point corner = Corner(size, ScreenOfMain(window));
            (window.Left, window.Top) = (corner.X, corner.Y);
        };
    }

    // the work area of the screen that holds the middle of the main window, in the units of the window
    private Rect ScreenOfMain(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target }) return Rect.Empty;
        Point middle = target.TransformToDevice.Transform(new Point(Main.Left + Main.Width / 2, Main.Top + Main.Height / 2));
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        IntPtr monitor = MonitorFromPoint(new PixelPoint { X = (int)middle.X, Y = (int)middle.Y }, 2);   // the nearest one
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return Rect.Empty;
        return new Rect(
            target.TransformFromDevice.Transform(new Point(info.Work.Left, info.Work.Top)),
            target.TransformFromDevice.Transform(new Point(info.Work.Right, info.Work.Bottom)));
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(PixelPoint point, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public PixelRect Monitor;
        public PixelRect Work;
        public uint Flags;
    }
}
