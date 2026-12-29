using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Ample.Serendipity.Plugins;

/// <summary>
/// The Studio's own frame (title bar, border, close) around the window of a plugin of another maker. The plugin runs in a glue process; the glue makes
/// its window as a child of the area of this window, and tells the size it needs.
/// </summary>
public sealed class PluginHostWindow : Window
{
    private readonly PluginArea area;
    private readonly TaskCompletionSource<IntPtr> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Makes the frame; it is shown at once so the area has a window handle.</summary>
    /// <param name="title">The title.</param>
    /// <param name="owner">The window it belongs to, or null.</param>
    /// <param name="kind">What it is, for the badge (for example "CLAP 64").</param>
    /// <param name="footer">Where the plugin belongs (project and song), shown in a strip under the plugin window, or empty.</param>
    public PluginHostWindow(string title, Window? owner, string kind, string footer)
    {
        Title = title;
        area = new PluginArea("Opening " + title.Split(" · ")[0] + "…");
        ThemedChrome.SetBadge(this, "Glued into AMPLE · " + kind);
        Owner = owner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        area.Width = 400;
        area.Height = 300;
        area.HandleMade += handle => ready.TrySetResult(handle);
        if (footer.Length == 0)
        {
            Content = area;
            return;
        }

        TextBlock strip = new() { Text = footer, FontSize = 11, Margin = new Thickness(8, 3, 8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
        strip.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel panel = new() { LastChildFill = true };
        ShrinkCell cell = new() { Child = strip };
        DockPanel.SetDock(cell, Dock.Bottom);
        panel.Children.Add(cell);
        panel.Children.Add(area);
        Content = panel;
    }

    /// <summary>Shows the frame and gives the handle of the area the plugin window goes in.</summary>
    /// <returns>The handle.</returns>
    public Task<IntPtr> ShowAndGetHandleAsync()
    {
        Show();
        return ready.Task;
    }

    /// <summary>Gives the area the size the plugin window needs.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    public void SetPluginSize(int width, int height)
    {
        area.Opened();
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        area.Width = Math.Max(1, width / dpi.DpiScaleX);
        area.Height = Math.Max(1, height / dpi.DpiScaleY);
    }

    // the window the plugin window goes in. Windows draws an empty one in a light grey: this one is dark, and says what it waits for until the plugin gave its size
    private sealed class PluginArea(string waiting) : HwndHost
    {
        private const int WmPaint = 0x000F, WmEraseBackground = 0x0014, WmPrintClient = 0x0318;
        private const int Back = 0x00141014, Ink = 0x00A8A0A8;   // blue, green, red
        private bool opened;

        public event Action<IntPtr>? HandleMade;

        public void Opened()
        {
            if (opened) return;
            opened = true;
            if (Handle != IntPtr.Zero) InvalidateRect(Handle, IntPtr.Zero, true);
        }

        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case WmEraseBackground:
                    handled = true;   // the paint fills it
                    return 1;
                case WmPaint:
                    IntPtr screen = BeginPaint(hwnd, out PaintStruct paint);
                    Draw(hwnd, screen);
                    EndPaint(hwnd, ref paint);
                    handled = true;
                    return IntPtr.Zero;
                case WmPrintClient:
                    Draw(hwnd, wParam);
                    handled = true;
                    return IntPtr.Zero;
                default:
                    return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
            }
        }

        private void Draw(IntPtr hwnd, IntPtr to)
        {
            GetClientRect(hwnd, out Bounds all);
            IntPtr brush = CreateSolidBrush(Back);
            FillRect(to, ref all, brush);
            DeleteObject(brush);
            if (opened) return;
            IntPtr font = CreateFont(-(int)Math.Round(14 * VisualTreeHelper.GetDpi(this).DpiScaleY), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
            IntPtr before = SelectObject(to, font);
            SetBkMode(to, 1);
            SetTextColor(to, Ink);
            DrawText(to, waiting, waiting.Length, ref all, 0x1 | 0x4 | 0x20 | 0x800 | 0x8000);   // in the middle, one line, no & marks, an ellipsis when it is too long
            SelectObject(to, before);
            DeleteObject(font);
        }

        protected override HandleRef BuildWindowCore(HandleRef hwndParent)
        {
            IntPtr child = CreateWindowEx(0, "STATIC", string.Empty, 0x40000000 | 0x10000000 | 0x02000000, 0, 0, 1, 1, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            HandleMade?.Invoke(child);
            return new HandleRef(this, child);
        }

        protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);

        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(
            uint exStyle, string className, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr hwnd, IntPtr part, bool erase);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hwnd, out Bounds bounds);

        [DllImport("user32.dll")]
        private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintStruct paint);

        [DllImport("user32.dll")]
        private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct paint);

        [DllImport("user32.dll")]
        private static extern int FillRect(IntPtr dc, ref Bounds bounds, IntPtr brush);

        [DllImport("user32.dll", EntryPoint = "DrawTextW", CharSet = CharSet.Unicode)]
        private static extern int DrawText(IntPtr dc, string text, int length, ref Bounds bounds, uint format);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateSolidBrush(int colour);

        [DllImport("gdi32.dll", EntryPoint = "CreateFontW", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFont(
            int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strike,
            uint charSet, uint precision, uint clip, uint quality, uint pitch, string face);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr what);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr what);

        [DllImport("gdi32.dll")]
        private static extern int SetBkMode(IntPtr dc, int mode);

        [DllImport("gdi32.dll")]
        private static extern int SetTextColor(IntPtr dc, int colour);

        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintStruct
        {
            public IntPtr Dc;
            public int Erase;
            public Bounds Part;
            public int Restore, Update;
            public long Reserved1, Reserved2, Reserved3, Reserved4;
        }
    }
}
