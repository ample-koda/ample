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
    private readonly PluginArea area = new();
    private readonly TaskCompletionSource<IntPtr> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Makes the frame; it is shown at once so the area has a window handle.</summary>
    /// <param name="title">The title.</param>
    /// <param name="owner">The window it belongs to, or null.</param>
    /// <param name="kind">What it is, for the badge (for example "CLAP 64").</param>
    /// <param name="footer">Where the plugin belongs (project and song), shown in a strip under the plugin window, or empty.</param>
    public PluginHostWindow(string title, Window? owner, string kind, string footer)
    {
        Title = title;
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
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        area.Width = Math.Max(1, width / dpi.DpiScaleX);
        area.Height = Math.Max(1, height / dpi.DpiScaleY);
    }

    private sealed class PluginArea : HwndHost
    {
        public event Action<IntPtr>? HandleMade;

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
    }
}
