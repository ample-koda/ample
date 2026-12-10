using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The title bar of the Studio, as in Visual Studio: the Windows title bar is gone (WindowChrome), the menu row is the title bar, and the window buttons are drawn by the Studio.
/// The maximize button answers the hit test of Windows as a maximize button, so Windows 11 shows its snap layouts over it, as it does for Visual Studio.
/// </summary>
public partial class MainWindow
{
    private const int WmNcHitTest = 0x0084, WmNcMouseLeave = 0x02A2, WmNcLButtonDown = 0x00A1, WmNcLButtonUp = 0x00A2, HtMaxButton = 9;
    private bool maximizePressed;

    private void MinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void MaximizeClick(object sender, RoutedEventArgs e) => ToggleMaximized();

    private void CloseWindowClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void ToggleMaximized()
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    // the corner grip asks Windows for a resize from the bottom right (SC_SIZE + WMSZ_BOTTOMRIGHT), as the frame's own corner does
    private void ResizeGripDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (WindowState != WindowState.Normal || new WindowInteropHelper(this).Handle == IntPtr.Zero) return;
        e.Handled = true;
        PostMessage(new WindowInteropHelper(this).Handle, 0x0112, (IntPtr)(0xF000 + 8), IntPtr.Zero);
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    // a maximized window without a Windows frame reaches past the screen by the resize border: the frame takes it back in, and the maximize button shows "restore"
    private void WindowStateChanged(object? sender, EventArgs e)
    {
        bool maximized = WindowState == WindowState.Maximized;
        Thickness border = SystemParameters.WindowResizeBorderThickness;
        WindowFrame.BorderThickness = maximized ? new Thickness(border.Left + 2, border.Top + 2, border.Right + 2, border.Bottom + 2) : new Thickness(1);
        WindowFrame.BorderBrush = maximized ? Brushes.Transparent : (Brush)FindResource("Line");
        ResizeGripMark.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        MaximizeGlyph.Text = maximized ? "" : "";
        MaximizeButton.ToolTip = maximized ? "Restore Down" : "Maximize";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    /// <inheritdoc/>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source) source.AddHook(TitleBarHook);
        WindowStateChanged(this, EventArgs.Empty);
    }

    // the maximize button is a maximize button for Windows (snap layouts on Windows 11); its hover and its click are handled here because Windows sends them to the frame
    private IntPtr TitleBarHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmNcHitTest:
                if (OverMaximize(lParam))
                {
                    MaximizeButton.Tag = "hot";
                    handled = true;
                    return HtMaxButton;
                }

                MaximizeButton.Tag = null;
                maximizePressed = false;
                break;
            case WmNcMouseLeave:
                MaximizeButton.Tag = null;
                maximizePressed = false;
                break;
            case WmNcLButtonDown when wParam == HtMaxButton:
                maximizePressed = true;
                handled = true;
                break;
            case WmNcLButtonUp when wParam == HtMaxButton:
                if (maximizePressed) ToggleMaximized();
                maximizePressed = false;
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    private bool OverMaximize(IntPtr lParam)
    {
        if (!MaximizeButton.IsVisible) return false;
        long value = lParam.ToInt64();
        Point screen = new((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF));
        Point inside = MaximizeButton.PointFromScreen(screen);
        return inside.X >= 0 && inside.Y >= 0 && inside.X < MaximizeButton.ActualWidth && inside.Y < MaximizeButton.ActualHeight;
    }
}
