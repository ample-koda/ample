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
    /// <param name="plays">Whether the test plays through the sound device of the machine; it is skipped where there is none.</param>
    public RealInputUiFactAttribute(bool plays = false)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITESTS") != "1") Skip = "UI test: set AMPLE_STUDIO_UITESTS=1 (it opens the Studio window)";
        else if (!StudioApp.RealInputAllowed) Skip = "UI test with real keys or clicks: set AMPLE_STUDIO_UITESTS_REAL_INPUT=1 only on a test desktop nobody uses";
        else if (plays && !SoundDevice.IsThere) Skip = SoundDevice.Missing;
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
        RequireOwnWindow(button + " click", at);
        FlaUI.Core.Input.Mouse.Click(at, button);
        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Clicks a point of the screen some times in a row at the pace of a hand, each after the check of the window in front. What was under the mouse may go at the
    /// first click: the next one goes to what came there.</summary>
    /// <param name="at">The point.</param>
    /// <param name="clicks">The number of clicks.</param>
    /// <param name="paceMs">The time after each click.</param>
    public void Clicks(Point at, int clicks, int paceMs)
    {
        for (int i = 0; i < clicks; i++)
        {
            RequireFront("a click of a row");
            RequireOwnWindow("a click of a row", at);
            FlaUI.Core.Input.Mouse.Down(FlaUI.Core.Input.MouseButton.Left);
            FlaUI.Core.Input.Mouse.Up(FlaUI.Core.Input.MouseButton.Left);
            InputsSent++;
            Thread.Sleep(paceMs);   // test-pattern-ok: the pace of a hand; nothing in the window waits for that
        }
    }

    /// <summary>Double-clicks a point of the screen, after the check of the window in front. Two calls of
    /// <see cref="Click"/> are never one: FlaUI waits out the double-click time between them.</summary>
    /// <param name="at">The point.</param>
    public void DoubleClick(Point at)
    {
        RequireFront("a double click");
        RequireOwnWindow("a double click", at);
        FlaUI.Core.Input.Mouse.DoubleClick(at, FlaUI.Core.Input.MouseButton.Left);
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
        RequireOwnWindow("a drag", from, to);
        FlaUI.Core.Input.Mouse.Drag(from, to);
        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Drags with a button from one point to another and passes what lies between, after the check of the window in front.</summary>
    /// <param name="from">Where the button goes down.</param>
    /// <param name="to">Where it goes up.</param>
    /// <param name="button">The button.</param>
    public void Sweep(Point from, Point to, FlaUI.Core.Input.MouseButton button)
    {
        RequireFront("a sweep with the " + button + " button");
        RequireOwnWindow("a sweep with the " + button + " button", from, to);
        FlaUI.Core.Input.Mouse.Position = from;
        FlaUI.Core.Input.Mouse.Down(button);
        try
        {
            // in steps, as a hand does; what is dragged is taken on the first ones, before the rest of the way
            FlaUI.Core.Input.Mouse.MoveTo(new Point(from.X + (12 * Math.Sign(to.X - from.X)), from.Y + (12 * Math.Sign(to.Y - from.Y))));
            FlaUI.Core.Input.Wait.UntilInputIsProcessed();
            FlaUI.Core.Input.Mouse.MoveTo(to);
            FlaUI.Core.Input.Wait.UntilInputIsProcessed();
        }
        finally
        {
            FlaUI.Core.Input.Mouse.Up(button);
        }

        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Holds the left button from one point over others and does something before it goes up, after the check of the window in front.</summary>
    /// <param name="points">The points: the first is where the button goes down.</param>
    /// <param name="beforeUp">What happens at the last point, before the button goes up.</param>
    /// <param name="jump">Whether the mouse jumps from point to point, as a fast hand does.</param>
    /// <param name="paceMs">How long the mouse stays at each point: a slow hand.</param>
    public void Hold(IReadOnlyList<Point> points, Action? beforeUp = null, bool jump = false, int paceMs = 0)
    {
        ArgumentNullException.ThrowIfNull(points);
        RequireFront("a drag");
        RequireOwnWindow("a drag", points[0]);
        FlaUI.Core.Input.Mouse.Position = points[0];
        FlaUI.Core.Input.Mouse.Down(FlaUI.Core.Input.MouseButton.Left);
        try
        {
            foreach (Point point in points.Skip(1))
            {
                if (jump) FlaUI.Core.Input.Mouse.Position = point;
                else FlaUI.Core.Input.Mouse.MoveTo(point);
                FlaUI.Core.Input.Wait.UntilInputIsProcessed();
                if (paceMs > 0) Thread.Sleep(paceMs);   // test-pattern-ok: the slow hand is what is tested
            }

            beforeUp?.Invoke();
        }
        finally
        {
            FlaUI.Core.Input.Mouse.Up(FlaUI.Core.Input.MouseButton.Left);
        }

        InputsSent++;
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Holds a key down while something else happens, after the check of the window in front. The key always goes up again, also when the work fails.</summary>
    /// <param name="key">The key.</param>
    /// <param name="work">What happens meanwhile; other input in it has its own check.</param>
    public void WhileHeld(VirtualKeyShort key, Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        RequireFront("holding " + key);
        FlaUI.Core.Input.Keyboard.Press(key);
        InputsSent++;
        try
        {
            FlaUI.Core.Input.Wait.UntilInputIsProcessed();
            work();
        }
        finally
        {
            FlaUI.Core.Input.Keyboard.Release(key);
            FlaUI.Core.Input.Wait.UntilInputIsProcessed();
        }
    }

    /// <summary>
    /// Holds the key at a place of the keyboard down while something else happens, whatever letter the layout of Windows puts there (<see cref="WhileHeld"/> goes by the letter).
    /// The key always goes up again, also when the work fails.
    /// </summary>
    /// <param name="place">The name a browser gives the place (<c>KeyZ</c>: the letter of a qwerty keyboard).</param>
    /// <param name="work">What happens meanwhile; other input in it has its own check.</param>
    public void WhileHeldAt(string place, Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        ushort scan = (ushort)(TypingLayout.ScanOf(place) ?? throw new ArgumentException("no such place: " + place, nameof(place)));
        RequireFront("holding the key at " + place);
        FlaUI.Core.Input.Keyboard.PressScanCode(scan, false);
        InputsSent++;
        try
        {
            FlaUI.Core.Input.Wait.UntilInputIsProcessed();
            work();
        }
        finally
        {
            FlaUI.Core.Input.Keyboard.ReleaseScanCode(scan, false);
            FlaUI.Core.Input.Wait.UntilInputIsProcessed();
        }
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

    // the window in front says nothing about a point beside it: a click on the taskbar goes to the taskbar, also while the Studio is in front
    private void RequireOwnWindow(string what, params Point[] points)
    {
        foreach (Point at in points)
        {
            IntPtr window = WindowFromPoint(new Native.Place { X = at.X, Y = at.Y });
            if (Refusal(what, at, window == IntPtr.Zero ? 0 : OwnerOf(window), ProcessId, ClassOf(window)) is { } why) throw new InvalidOperationException(why);
        }
    }

    /// <summary>Why a click on a point is not sent, or null when the point is on a window of the Studio.</summary>
    /// <param name="what">The input.</param>
    /// <param name="at">The point.</param>
    /// <param name="owner">The process of the window at that point; 0 when there is none.</param>
    /// <param name="studio">The process of the Studio.</param>
    /// <param name="windowClass">The class of the window there (its title can be private).</param>
    internal static string? Refusal(string what, Point at, int owner, int studio, string windowClass) => owner != 0 && owner == studio
        ? null
        : $"the point {at.X},{at.Y} is not on a window of the Studio but on {(owner == 0 ? "no window" : $"a window of another program (class {windowClass})")}: {what} was not sent";

    private static string ClassOf(IntPtr window)
    {
        char[] name = new char[256];
        return window == IntPtr.Zero ? string.Empty : new string(name, 0, GetClassName(window, name, name.Length));
    }

    /// <summary>Where a window goes for real input: in the corner of the working area, and no larger than that area, so that nothing of it lies under the taskbar or off the screen.</summary>
    /// <param name="window">The window as it is.</param>
    /// <param name="work">The working area of the screen.</param>
    internal static Rectangle PlaceIn(Rectangle window, Rectangle work) => new(work.Location, new Size(Math.Min(window.Width, work.Width), Math.Min(window.Height, work.Height)));

    // Windows puts each new window a little lower than the last one, and a window of 820 does not fit on a screen of 800
    private void PlaceForInput()
    {
        const uint workArea = 0x30, noOrderNoActivate = 0x14;
        IntPtr window = Main.Properties.NativeWindowHandle.ValueOrDefault;
        if (!RealInputAllowed || window == IntPtr.Zero || IsZoomed(window)) return;
        if (!SystemParametersInfo(workArea, 0, out Native.Rect w, 0) || !GetWindowRect(window, out Native.Rect r)) return;
        Rectangle to = PlaceIn(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), Rectangle.FromLTRB(w.Left, w.Top, w.Right, w.Bottom));
        SetWindowPos(window, IntPtr.Zero, to.Left, to.Top, to.Width, to.Height, noOrderNoActivate);
    }

    /// <summary>
    /// A point of an element that a person can see: what scrolls around it (the rack, the page of the mixer, a long menu) is scrolled first when the point lies outside it. UI Automation
    /// gives the whole place of an element, also the part that is scrolled away, and a click there lands on what stands below. A point that stays out of sight is refused, in words.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="what">What stands at the point, for the message.</param>
    /// <param name="at">Gives the point as it is now: it moves with the scrolling.</param>
    public Point InSight(AutomationElement element, string what, Func<Point> at)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(at);
        int bar = (int)Math.Ceiling(18 * GetDpiForWindow(Main.Properties.NativeWindowHandle.Value) / 96.0);   // a scroll bar is no place for a click on what scrolls
        string? hidden = null;
        Retry.WhileFalse(() => (hidden = Hidden(element, what, at, bar)) is null, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(150));
        return hidden is null ? at() : throw new InvalidOperationException(hidden + Dump());
    }

    // scrolls what must scroll and says why the point is not to be seen (yet), or null
    private static string? Hidden(AutomationElement element, string what, Func<Point> at, int bar)
    {
        if (OutOfSight(what, at(), element.ClassName, element.BoundingRectangle) is { } outside) return outside;
        for (AutomationElement? around = element.Parent; around is not null; around = around.Parent)
        {
            if (around.Patterns.Scroll.PatternOrDefault is not { } scroll) continue;
            bool down = scroll.VerticallyScrollable.ValueOrDefault, sideways = scroll.HorizontallyScrollable.ValueOrDefault;
            Rectangle seen = around.BoundingRectangle;
            seen = new Rectangle(seen.Location, new Size(seen.Width - (down ? bar : 0), seen.Height - (sideways ? bar : 0)));
            Point now = at();
            if (OutOfSight(what, now, around.ClassName, seen) is not { } why) continue;
            const double leave = -1;   // UI Automation: this direction stays as it is
            double x = sideways ? ScrollTo(now.X - seen.Left, seen.Width, scroll.HorizontalScrollPercent.ValueOrDefault, scroll.HorizontalViewSize.ValueOrDefault) : leave;
            double y = down ? ScrollTo(now.Y - seen.Top, seen.Height, scroll.VerticalScrollPercent.ValueOrDefault, scroll.VerticalViewSize.ValueOrDefault) : leave;
            if (down || sideways) scroll.SetScrollPercent(x, y);
            return why;   // looked at again when it has scrolled
        }

        return null;
    }

    /// <summary>Why a click on a point is not sent although the point is on the window: it lies outside what a view shows. Null when it lies inside.</summary>
    /// <param name="what">What stands at the point.</param>
    /// <param name="at">The point.</param>
    /// <param name="view">The class of the view.</param>
    /// <param name="seen">The part of the screen where the view shows something.</param>
    internal static string? OutOfSight(string what, Point at, string view, Rectangle seen) => seen.Contains(at)
        ? null
        : $"{what} at {at.X},{at.Y} lies outside what {view} shows ({seen.Left},{seen.Top} to {seen.Right},{seen.Bottom}): no click was sent";

    /// <summary>How far to scroll, in percent, so that a point comes in the middle of what is shown, or as near to it as the ends allow.</summary>
    /// <param name="at">The point, from the begin of what is shown.</param>
    /// <param name="shown">The size of what is shown.</param>
    /// <param name="percent">How far it is scrolled now.</param>
    /// <param name="part">How much of the whole is shown, in percent.</param>
    internal static double ScrollTo(double at, double shown, double percent, double part)
    {
        double rest = shown * ((100 / part) - 1);   // what is not shown
        return rest <= 0 ? percent : Math.Clamp(percent + (100 * (at - (shown / 2)) / rest), 0, 100);
    }

    /// <summary>A point on a line of the Playlist or the Arrangement, from what the view says about its own rows: a group has a heading above its lines, and a line can be scrolled.</summary>
    /// <param name="view">The Playlist or the Arrangement.</param>
    /// <param name="block">A block of the line.</param>
    /// <param name="bar">The bar, from 1; 5.5 is the middle of bar 5.</param>
    public Point OnLine(AutomationElement view, string block, double bar)
    {
        ArgumentNullException.ThrowIfNull(view);
        string places = string.Empty;
        (double X, double Y)? at = null;
        Retry.WhileFalse(() => (at = PlaceOnLine(places = view.Properties.HelpText.ValueOrDefault ?? string.Empty, block, bar)) is not null,
            TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(150));
        (double x, double y) = at ?? throw new TimeoutException($"{view.ClassName} has no line with {block}: '{places}'" + Dump());
        double scale = GetDpiForWindow(Main.Properties.NativeWindowHandle.Value) / 96.0;
        Rectangle box = PlaceOf(view);
        return new Point(box.Left + (int)(x * scale), box.Top + (int)(y * scale));
    }

    /// <summary>The place of a bar in the middle of a line, in the units of the view; null when no line has the block.</summary>
    /// <param name="places">What <c>PlaylistView.Places</c> says.</param>
    /// <param name="block">A block of the line.</param>
    /// <param name="bar">The bar, from 1.</param>
    internal static (double X, double Y)? PlaceOnLine(string places, string block, double bar)
    {
        static double Number(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        string[][] lines = [.. places.Split('\n').Select(l => l.Split('|')).Where(l => l.Length == 4)];
        string[]? bars = lines.FirstOrDefault(l => l[0] == "bars"), row = lines.FirstOrDefault(l => l[0] == "line" && l[3].Split(',').Contains(block));
        if (bars is null || row is null) return null;
        return (Number(bars[1]) + ((bar - 1 - Number(bars[3])) * Number(bars[2])), Number(row[1]) + (Number(row[2]) / 2));
    }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Native.Place at);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, [Out] char[] name, int max);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint number, out Native.Rect rect, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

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

    /// <summary>Finds a window of a process that has a button in the taskbar: it is shown, and asks for one itself, or is no tool window and belongs to no other window.</summary>
    /// <param name="processId">The process.</param>
    /// <returns>The window, or zero.</returns>
    public static IntPtr TaskbarWindow(int processId)
    {
        const int extendedStyle = -20;
        const uint owner = 4;
        const long toolWindow = 0x80, appWindow = 0x40000;
        return TopLevelWindows(string.Empty, processId).Select(w => w.Handle).FirstOrDefault(window =>
        {
            long style = GetWindowLongPtr(window, extendedStyle).ToInt64();
            return (style & appWindow) != 0 || ((style & toolWindow) == 0 && GetWindow(window, owner) == IntPtr.Zero);
        });
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint relation);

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
        public struct Place
        {
            public int X, Y;
        }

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
