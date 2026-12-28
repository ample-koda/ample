using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Ample.Serendipity;

/// <summary>
/// The Windows title bar in the AMPLE colours, for the windows that keep it (the themed bar of <see cref="ThemedChrome"/> covers the others): dark mode, the caption colour,
/// the text colour and the border colour through <c>DwmSetWindowAttribute</c> (Windows 11, build 22000 and later). Where Windows does not know an attribute the call
/// fails with an error code that is ignored, so older systems and other platforms simply keep the Windows bar (plan/native-studio-dialogs.md, SD4).
/// </summary>
public static class NativeTitleBar
{
    private const int UseImmersiveDarkMode = 20;
    private const int BorderColor = 34;
    private const int CaptionColor = 35;
    private const int TextColor = 36;

    private static bool registered;

    /// <summary>The caption colour of a theme as a Windows COLORREF (0x00BBGGRR), the colour the title bar starts with.</summary>
    public static int CaptionRef(string theme) => theme == StudioTheme.Dark ? Ref(0x2D, 0x2D, 0x30) : theme == StudioTheme.Metal ? Ref(0x3F, 0x3B, 0x47) : Ref(0x1A, 0x0B, 0x33);

    /// <summary>The caption text colour of a theme as a COLORREF.</summary>
    public static int TextRef(string theme) => theme == StudioTheme.Dark ? Ref(0xF1, 0xF1, 0xF1) : theme == StudioTheme.Metal ? Ref(0xF1, 0xEE, 0xF6) : Ref(0xF4, 0xE9, 0xFF);

    /// <summary>The window border colour of a theme as a COLORREF (the neon line colour in AMPLE Neon).</summary>
    public static int BorderRef(string theme) => theme == StudioTheme.Dark ? Ref(0x3F, 0x3F, 0x46) : theme == StudioTheme.Metal ? Ref(0x0A, 0x09, 0x0C) : Ref(0xB1, 0x4C, 0xFF);

    private static int Ref(int r, int g, int b) => r | (g << 8) | (b << 16);

    /// <summary>Colours the title bar of every window that gets its handle from now on (once).</summary>
    public static void Register()
    {
        if (registered) return;
        registered = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window window) Apply(window, StudioTheme.Current);
        }));
    }

    /// <summary>Colours the title bar of a window; false when this system does not do it (nothing is changed then).</summary>
    public static bool Apply(Window window, string theme)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return false;
        try
        {
            int dark = 1;
            int caption = CaptionRef(theme);
            int text = TextRef(theme);
            int border = BorderRef(theme);
            _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref dark, sizeof(int));
            bool done = DwmSetWindowAttribute(handle, CaptionColor, ref caption, sizeof(int)) == 0;
            _ = DwmSetWindowAttribute(handle, TextColor, ref text, sizeof(int));
            _ = DwmSetWindowAttribute(handle, BorderColor, ref border, sizeof(int));
            return done;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;   // no DWM: the Windows bar stays
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
