using System.Runtime.InteropServices;

namespace Ample.Plugins.Glue;

/// <summary>The few calls of the operating system that the glue needs (windows and loading).</summary>
internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    internal const uint WsOverlappedWindow = 0x00CF0000;
    internal const uint WsVisible = 0x10000000;

    /// <summary>Makes the process aware of the DPI of each monitor, like the Studio whose window holds the plugin window: sizes are pixels on both sides.</summary>
    internal static void BeDpiAware()
    {
        if (OperatingSystem.IsWindows()) SetProcessDpiAwarenessContext(-4);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessDpiAwarenessContext(IntPtr context);

    internal const uint WsChild = 0x40000000;

    /// <summary>The window does not draw over the window of the plugin that lies in it.</summary>
    internal const uint WsClipChildren = 0x02000000;


    // a plugin window has a title bar to move and close it, but no frame to drag and no maximize button: its size is the plugin's
    internal const uint WsPluginFrame = 0x00CA0000;
    internal const uint PmRemove = 1;
    internal const uint QsAllInput = 0x04FF;

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PeekMessage(out Msg msg, IntPtr hwnd, uint min, uint max, uint remove);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TranslateMessage(ref Msg msg);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    internal static partial IntPtr DispatchMessage(ref Msg msg);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr CreateWindowEx(
        uint exStyle, string className, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out Rect rect);

    /// <summary>Writes a line to trace.log next to the program when a file trace.on is there (for finding out why a window has a size); else nothing.</summary>
    /// <param name="line">The text.</param>
    internal static void Trace(string line)
    {
        // the Studio starts the glue with a small environment, so the switch is a file next to the program: trace.on
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "trace.on"))) return;
        string path = Path.Combine(AppContext.BaseDirectory, "trace.log");
        try
        {
            File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + " " + line + Environment.NewLine);
        }
        catch (IOException)
        {
            // a trace must never stop the glue
        }
    }

    internal static (int Width, int Height) RectSize(IntPtr hwnd) => hwnd != 0 && GetWindowRect(hwnd, out Rect r) ? (r.Right - r.Left, r.Bottom - r.Top) : (0, 0);

    /// <summary>Gets the size in pixels of the first child window of a window (the window a plugin made in its frame), or 0 by 0.</summary>
    internal static (int Width, int Height) FirstChildSize(IntPtr parent)
    {
        IntPtr child = FindWindowEx(parent, 0, null, null);
        if (child == 0 || !GetWindowRect(child, out Rect r)) return (0, 0);
        return (Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top));
    }

    /// <summary>Gives a child window the size (kept in place, not activated).</summary>
    internal static void ResizeChild(IntPtr hwnd, int width, int height) => SetWindowPos(hwnd, 0, 0, 0, width, height, 0x0002 | 0x0004 | 0x0010);

    /// <summary>Gives a plugin window the outer size that holds a client area of the given size (kept in place, not activated).</summary>
    internal static void FitClient(IntPtr hwnd, int clientWidth, int clientHeight)
    {
        Rect frame = new() { Left = 0, Top = 0, Right = clientWidth, Bottom = clientHeight };
        AdjustWindowRect(ref frame, WsPluginFrame, false);
        SetWindowPos(hwnd, 0, 0, 0, frame.Right - frame.Left, frame.Bottom - frame.Top, 0x0002 | 0x0004 | 0x0010);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AdjustWindowRect(ref Rect rect, uint style, [MarshalAs(UnmanagedType.Bool)] bool menu);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(IntPtr hwnd, int command);

    [LibraryImport("user32.dll", EntryPoint = "MsgWaitForMultipleObjectsEx")]
    internal static partial uint MsgWait(uint count, IntPtr handles, uint milliseconds, uint mask, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "SetDllDirectoryW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetDllDirectory(string? folder);

    /// <summary>Gets a function of a loaded library, or zero.</summary>
    internal static IntPtr Export(IntPtr library, string name) => NativeLibrary.TryGetExport(library, name, out IntPtr p) ? p : IntPtr.Zero;

    /// <summary>Loads a library, with the folder of the file first for the files it needs next to it.</summary>
    internal static IntPtr Load(string path)
    {
        if (OperatingSystem.IsWindows()) SetDllDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        return NativeLibrary.Load(path);
    }
}
