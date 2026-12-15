using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// A UI test that sends real keys or clicks (#2528): it needs AMPLE_STUDIO_UITESTS=1 and also AMPLE_STUDIO_UITESTS_REAL_INPUT=1, the second switch saying
/// that the desktop is a disposable test desktop (the Windows VM). A test that only uses UI Automation patterns stays a <see cref="UiFactAttribute"/>.
/// </summary>
public sealed class RealInputUiFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="RealInputUiFactAttribute"/> class.</summary>
    public RealInputUiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITESTS") != "1") Skip = "UI test: set AMPLE_STUDIO_UITESTS=1 (it opens the Studio window)";
        else if (!StudioApp.RealInputAllowed) Skip = "UI test with real keys or clicks: set AMPLE_STUDIO_UITESTS_REAL_INPUT=1 only on a test desktop nobody uses";
    }
}

/// <summary>
/// Every real key, click and picture of the UI tests goes through here (#2528; the guard is <c>InputGuardTests</c>). Before each single input the window in
/// front must belong to the Studio's own process; if it does not, nothing is sent and the test fails. A picture is taken of a window of the Studio
/// (PrintWindow: its own pixels), never of the screen.
/// </summary>
internal sealed partial class StudioApp
{
    /// <summary>Gets whether this run may send real input (AMPLE_STUDIO_UITESTS_REAL_INPUT=1, set only on a test desktop).</summary>
    public static bool RealInputAllowed => Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITESTS_REAL_INPUT") == "1";

    /// <summary>Gets how many single inputs this Studio was sent (each one after its own check of the window in front).</summary>
    public int InputsSent { get; private set; }

    /// <summary>Presses one key, or several together (the first ones held: Ctrl, Shift, Alt), after the check of the window in front.</summary>
    /// <param name="keys">The key, or the held keys and then the key.</param>
    public void Keys(params VirtualKeyShort[] keys)
    {
        ArgumentOutOfRangeException.ThrowIfZero(keys.Length);
        RequireFront(string.Join("+", keys));
        if (keys.Length == 1) FlaUI.Core.Input.Keyboard.Type(keys[0]);
        else FlaUI.Core.Input.Keyboard.TypeSimultaneously(keys);
        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Presses one key a number of times, with the check of the window in front before every press.</summary>
    /// <param name="key">The key.</param>
    /// <param name="times">How often.</param>
    public void Keys(VirtualKeyShort key, int times)
    {
        for (int i = 0; i < times; i++) Keys(key);
    }

    /// <summary>Types a text, one character at a time, with the check of the window in front before every character.</summary>
    /// <param name="text">The text.</param>
    public void Type(string text)
    {
        foreach (char c in text)
        {
            RequireFront("'" + c + "'");
            FlaUI.Core.Input.Keyboard.Type(c);
            InputsSent++;
        }

        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Clicks a point of the screen with a button, after the check of the window in front.</summary>
    /// <param name="at">The point.</param>
    /// <param name="button">The button.</param>
    public void Click(Point at, FlaUI.Core.Input.MouseButton button)
    {
        RequireFront(button + " click");
        FlaUI.Core.Input.Mouse.Click(at, button);
        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Moves the mouse to a point of the screen, after the check of the window in front (a hover: a cursor or a tip).</summary>
    /// <param name="at">The point.</param>
    public void MoveTo(Point at)
    {
        RequireFront("a move");
        FlaUI.Core.Input.Mouse.MoveTo(at);
        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Drags with the left button from one point to another, after the check of the window in front.</summary>
    /// <param name="from">Where the drag starts.</param>
    /// <param name="to">Where it ends.</param>
    public void Drag(Point from, Point to)
    {
        RequireFront("a drag");
        FlaUI.Core.Input.Mouse.Drag(from, to);
        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Gives an element the keyboard focus through UI Automation (no key is sent) and checks the window in front, ready for keys.</summary>
    /// <param name="element">The element.</param>
    public void FocusForKeys(AutomationElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.Focus();
        RequireFront("the focus of " + element.Name);
    }

    // the check right before each input: only real input on a test desktop, and only to the Studio's own window
    private void RequireFront(string what)
    {
        if (!RealInputAllowed)
        {
            throw new InvalidOperationException($"no real input without AMPLE_STUDIO_UITESTS_REAL_INPUT=1 (the test needs RealInputUiFact): {what} was not sent");
        }

        // already in front (a popup of the Studio counts: it is a window of the same process) is left alone, so an open list or menu stays open
        if (!IsInFront() && !BringToFront()) throw new InvalidOperationException($"the Studio is not the window in front: {what} was not sent");
    }

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr device, uint flags);

    /// <summary>
    /// Saves a picture of one window of the Studio (its own pixels through PrintWindow, whatever lies in front of it) as name.png in the folder of
    /// AMPLE_STUDIO_UITEST_SHOTS; nothing when the run asks for no pictures. A window of another process is refused.
    /// </summary>
    /// <param name="window">A window of the Studio.</param>
    /// <param name="name">The file name without .png.</param>
    public void Picture(AutomationElement window, string name)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_SHOTS") is not { Length: > 0 } folder) return;
        if (window.Properties.ProcessId.ValueOrDefault != app.ProcessId) throw new InvalidOperationException($"'{window.Name}' is not a window of the Studio: no picture");
        WindowPicture(window.Properties.NativeWindowHandle.Value, window.BoundingRectangle, folder, name);
    }

    /// <summary>
    /// Saves a picture of every top-level window of the Studio (the main window and its open popups, lists and menus, each through PrintWindow) as
    /// name-0.png, name-1.png and so on; nothing when the run asks for no pictures. The screen is never copied: other windows on it stay out.
    /// </summary>
    /// <param name="name">The first part of the file names.</param>
    public void Pictures(string name)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_SHOTS") is not { Length: > 0 }) return;
        int n = 0;
        foreach (AutomationElement window in Automation.GetDesktop().FindAllChildren(By.ByProcessId(app.ProcessId)))
        {
            Picture(window, $"{name}-{n++}");
        }
    }

    /// <summary>Lists the top-level windows of the desktop (title, class, process, place) for a failure message.</summary>
    /// <returns>One line per window.</returns>
    public static string DesktopWindows() => string.Join("; ", TopLevelWindows(string.Empty, 0).Select(w => $"'{w.Title}' {w.Bounds}"));

    /// <summary>
    /// Saves a picture of each top-level window whose title starts with the given text (the window of a plugin itself) as name-0.png and so on, through PrintWindow;
    /// nothing when the run asks for no pictures. Gives how many windows there were.
    /// </summary>
    /// <param name="name">The first part of the file names.</param>
    /// <param name="title">The start of the window title.</param>
    /// <returns>The number of windows.</returns>
    public int GluePictures(string name, string title)
    {
        // the window of a plugin is made by its glue program and owned by the Studio window: found by its title among all windows
        int n = 0;
        foreach ((IntPtr handle, Rectangle bounds, _) in TopLevelWindows(title, ProcessId))
        {
            if (bounds.Width < 40 || bounds.Height < 40) continue;
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_SHOTS") is { Length: > 0 } folder)
            {
                WindowPicture(handle, bounds, folder, $"{name}-{n}", withChildren: true);
            }

            n++;
        }

        return n;
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    /// <summary>Asks the windows of this process whose title starts so to close (a close message, no input).</summary>
    /// <param name="title">The start of the window title.</param>
    public void CloseWindows(string title)
    {
        foreach ((IntPtr handle, _, _) in TopLevelWindows(title, ProcessId)) PostMessage(handle, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE
    }

    /// <summary>Waits until the window with this title has another size than when it was first seen (the plugin made its window and the frame follows).</summary>
    /// <param name="title">The start of the window title.</param>
    /// <param name="limit">How long to wait.</param>
    public void WaitForSizeChange(string title, TimeSpan limit)
    {
        Rectangle? first = null;
        System.Drawing.Size last = default;
        DateTime steady = DateTime.UtcNow;
        Retry.WhileFalse(
            () =>
            {
                foreach ((_, Rectangle bounds, _) in TopLevelWindows(title, ProcessId))
                {
                    first ??= bounds;
                    if (bounds.Size == first.Value.Size) continue;
                    // changed: now wait until it keeps its size for two seconds
                    if (bounds.Size != last) { last = bounds.Size; steady = DateTime.UtcNow; }
                    else if (DateTime.UtcNow - steady > TimeSpan.FromSeconds(2)) return true;
                }

                return false;
            },
            limit,
            TimeSpan.FromMilliseconds(300));
    }

    /// <summary>Tells whether a window of the Studio's process has a title that starts so (the window of a plugin).</summary>
    /// <param name="title">The start of the window title.</param>
    /// <returns>True when there is one.</returns>
    public bool HasWindow(string title) => TopLevelWindows(title, ProcessId).Count > 0;

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr state);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, char[] text, int max);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Native.Rect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    private static List<(IntPtr Handle, Rectangle Bounds, string Title)> TopLevelWindows(string titleStart, int processId)
    {
        List<(IntPtr, Rectangle, string)> found = [];
        // this process may be DPI unaware: its window rectangles are then smaller than the pixels PrintWindow draws, so ask in physical pixels
        IntPtr before = SetThreadDpiAwarenessContext(-4);
        try
        {
            Enumerate(titleStart, processId, found);
        }
        finally
        {
            if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before);
        }

        return found;
    }

    private static void Enumerate(string titleStart, int processId, List<(IntPtr, Rectangle, string)> found)
    {
        EnumWindows((window, _) =>
        {
            char[] text = new char[256];
            int length = GetWindowText(window, text, text.Length);
            bool mine = processId == 0 || OwnerOf(window) == processId;
            if (IsWindowVisible(window) && mine && new string(text, 0, length).StartsWith(titleStart, StringComparison.Ordinal)
                && GetWindowRect(window, out Native.Rect r))
            {
                found.Add((window, Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), new string(text, 0, length)));
            }

            return true;
        }, IntPtr.Zero);
    }

    private static int OwnerOf(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out uint id);
        return (int)id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Native
    {
        public struct Rect
        {
            public int Left, Top, Right, Bottom;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr state);

    // a window of another process inside the frame is not always drawn by a PrintWindow of the frame: each child is asked for its own pixels
    private static void DrawChildren(IntPtr handle, Rectangle bounds, Bitmap bitmap)
    {
        IntPtr before = SetThreadDpiAwarenessContext(-4);
        try
        {
            List<IntPtr> children = [];
            EnumChildWindows(handle, (child, _) => { children.Add(child); return true; }, IntPtr.Zero);
            foreach (IntPtr child in children)
            {
                if (!IsWindowVisible(child) || !GetWindowRect(child, out Native.Rect r)) continue;
                Rectangle place = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (place.Width < 2 || place.Height < 2) continue;
                using Bitmap part = new(place.Width, place.Height);
                using (Graphics partGraphics = Graphics.FromImage(part))
                {
                    IntPtr device = partGraphics.GetHdc();
                    try
                    {
                        _ = PrintWindow(child, device, 2);
                    }
                    finally
                    {
                        partGraphics.ReleaseHdc(device);
                    }
                }

                using Graphics target = Graphics.FromImage(bitmap);
                target.DrawImageUnscaled(part, place.X - bounds.X, place.Y - bounds.Y);
            }
        }
        finally
        {
            if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before);
        }
    }

    private static void WindowPicture(IntPtr handle, Rectangle bounds, string folder, string name, bool withChildren = false)
    {
        Directory.CreateDirectory(folder);
        using Bitmap bitmap = new(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height));
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            IntPtr device = graphics.GetHdc();
            try
            {
                _ = PrintWindow(handle, device, 2);   // PW_RENDERFULLCONTENT
            }
            finally
            {
                graphics.ReleaseHdc(device);
            }
        }

        if (withChildren) DrawChildren(handle, bounds, bitmap);
        bitmap.Save(Path.Combine(folder, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }
}
