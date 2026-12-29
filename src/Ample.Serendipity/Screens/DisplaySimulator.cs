using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Ample.Serendipity.Screens;

/// <summary>
/// View > MIDI panels > Display Simulator: the display of a device in a window, from the same frames, with or without a device. Every pixel is a whole number of pixels of the monitor.
/// It is not activated when it opens, and what it shows never activates it.
/// </summary>
public sealed class DisplaySimulator : Window
{
    private const int Sizing = 0x0214;   // WM_SIZING
    private const int Sized = 0x0232;   // WM_EXITSIZEMOVE
    private static readonly Thickness TopPadding = new(6, 3, 6, 4);

    private readonly DisplayHost host;
    private readonly DisplaySettings settings;
    private readonly Action save;
    private readonly Border frame = new() { Padding = new Thickness(6), Background = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Menu menu = new();
    private readonly HwndSourceHook hook;
    private PixelView view;
    private FramePump? pump;
    private ScreenText said;

    /// <summary>Initializes a new instance of the <see cref="DisplaySimulator"/> class.</summary>
    /// <param name="host">The displays.</param>
    /// <param name="settings">Where its choices are.</param>
    /// <param name="save">Keeps them.</param>
    public DisplaySimulator(DisplayHost host, DisplaySettings settings, Action save)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.save = save ?? throw new ArgumentNullException(nameof(save));
        hook = Hook;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = settings.SimulatorOnTop;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        menu.SetResourceReference(BackgroundProperty, "Chrome");
        menu.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetAutomationId(this, "DisplaySimulator");
        DockPanel root = new();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);
        root.Children.Add(frame);
        Content = root;
        view = Use(Wanted());
        BuildMenu();
        host.Changed += Follow;
        host.Center.Director.Changed += Tell;
        SourceInitialized += (_, _) =>
        {
            (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(hook);
            BackToPlace();
        };
        LocationChanged += (_, _) => Remember();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled) Close();   // an open menu takes Esc first
        };
        Closed += (_, _) =>
        {
            host.Changed -= Follow;
            host.Center.Director.Changed -= Tell;
            if (pump is { } running) host.Center.Remove(running);
            save();
        };
    }

    /// <summary>Gets the display it is now.</summary>
    public ScreenProfile Profile => view.Screen;

    /// <summary>Gets what shows the frames.</summary>
    public PixelView View => view;

    /// <summary>Gets the monitors, in the units of the window; a test gives its own.</summary>
    internal static Func<IReadOnlyList<(double Left, double Top, double Width, double Height)>> Monitors { get; set; } = () =>
        [(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)];

    /// <summary>Chooses the enlargement.</summary>
    /// <param name="step">2 to 10.</param>
    public void ChooseStep(int step)
    {
        view.Step = step;
        settings.SimulatorStep = view.Step;
        SizeToContent = SizeToContent.WidthAndHeight;
        save();
    }

    /// <summary>Chooses which display it is.</summary>
    /// <param name="id">A profile, or <see cref="DisplaySettings.Follow"/>.</param>
    public void ChooseProfile(string id)
    {
        settings.SimulatorProfile = id;
        save();
        Follow();
    }

    /// <summary>The picture that is shown, as a file.</summary>
    /// <returns>The bytes of a png.</returns>
    public byte[] Png()
    {
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(PixelView.Enlarge(view.Copy(), view.Step)));
        using MemoryStream file = new();
        encoder.Save(file);
        return file.ToArray();
    }

    private static MenuItem Menu(string text, Func<IEnumerable<Control>> items)
    {
        MenuItem top = new() { Header = text, Padding = TopPadding };
        void Fill()
        {
            top.Items.Clear();
            foreach (Control item in items()) top.Items.Add(item);
        }

        Fill();
        top.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, top)) Fill();   // not for the menu of the sizes inside it
        };
        return top;
    }

    private static MenuItem Choice(string text, bool chosen, Action act)
    {
        MenuItem item = new() { Header = text, IsChecked = chosen };
        item.Click += (_, _) => act();
        return item;
    }

    private ScreenProfile Wanted() => ScreenProfiles.Of(settings.SimulatorProfile, host.Center.Device);

    private PixelView Use(ScreenProfile screen)
    {
        FramePump? before = pump;
        view = new PixelView(screen) { Step = settings.SimulatorStep };
        frame.Child = view;
        said = default;   // the new view has no words yet
        Title = "Simulated display: " + screen.Name;
        pump = host.Center.Add(view);   // the new one first: the source never runs out of screens in between
        if (before is not null) host.Center.Remove(before);
        SizeToContent = SizeToContent.WidthAndHeight;
        return view;
    }

    // what a person who cannot see the picture hears: the same as text, and only when it changes
    private void Tell()
    {
        ScreenText text = host.Center.Director.Text;
        if (text == said) return;
        said = text;
        AutomationProperties.SetHelpText(view, string.Join(", ", new[] { text.Title, text.Name, text.Value }.Where(t => !string.IsNullOrEmpty(t))));
    }

    // another device, another mode or another choice
    private void Follow()
    {
        if (Wanted() is { } wanted && wanted != view.Screen) Use(wanted);
        view.ToolTip = host.Mode == DisplayMode.Text ? "Approximation: the device has letters of its own" : null;
    }

    // every menu is filled when it opens: a device that comes or goes does not close it, and its checks are never old
    /// <summary>A menu with the items it has now, for a test.</summary>
    /// <param name="header">Its header.</param>
    /// <returns>The menu.</returns>
    internal MenuItem MenuOf(string header)
    {
        MenuItem found = menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == header);
        found.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, found));
        return found;
    }

    private void BuildMenu()
    {
        foreach (MenuItem item in new[] { Menu("_Profile", Profiles), Menu("_Display", Displays), Menu("_View", Looks), Menu("_Splash", Splashes) }) menu.Items.Add(item);
    }

    private IEnumerable<Control> Profiles()
    {
        yield return Choice("Follow the device", settings.SimulatorProfile == DisplaySettings.Follow, () => ChooseProfile(DisplaySettings.Follow));
        yield return new Separator();
        foreach (ScreenProfile p in ScreenProfiles.All) yield return Choice(p.Name, settings.SimulatorProfile == p.Id, () => ChooseProfile(p.Id));
    }

    private IEnumerable<Control> Displays()
    {
        foreach (DisplayMode mode in new[] { DisplayMode.Graphics, DisplayMode.Text, DisplayMode.Mixed })
        {
            yield return Choice(mode.ToString(), host.Mode == mode, () => host.Mode = mode);
        }

        yield return new Separator();
        yield return Choice("Scroll long text", host.ScrollText, () => host.ScrollText = !host.ScrollText);
        MenuItem also = Choice("Also on the device", host.OnDevice, () => host.OnDevice = !host.OnDevice);
        also.ToolTip = "Off: the device shows its own display. Its pads, knobs and lights go on.";
        yield return also;
        yield return new Separator();
        MenuItem splash = new() { Header = "S_plash" };
        foreach (SplashLook look in SplashLooks.Choices) splash.Items.Add(SplashChoice(SplashLooks.NameOf(look), SplashLooks.IdOf(look)));
        splash.Items.Add(SplashChoice("Random", SplashLooks.Random));
        yield return splash;
        yield return Choice("Easter eggs", host.EasterEggs, () => host.EasterEggs = !host.EasterEggs);
    }

    private MenuItem SplashChoice(string text, string id) => Choice(text, host.SplashChoice == id, () => host.SplashChoice = id);

    // shows one now, without choosing it
    private IEnumerable<Control> Splashes()
    {
        yield return Choice("Show again", false, () => host.Splash());
        yield return new Separator();
        foreach (SplashLook look in SplashLooks.Choices) yield return Choice(SplashLooks.NameOf(look), false, () => host.Splash(look));
        yield return new Separator();
        foreach (SplashLook look in SplashLooks.Eggs) yield return Choice(SplashLooks.NameOf(look), false, () => host.Splash(look));
    }

    private IEnumerable<Control> Looks()
    {
        MenuItem size = new() { Header = "Si_ze" };
        for (int i = SimulatorSize.Least; i <= SimulatorSize.Most; i++)
        {
            int step = i;
            size.Items.Add(Choice(step + "x", view.Step == step, () => ChooseStep(step)));
        }

        yield return size;
        yield return Choice("Always on top", Topmost, ToggleOnTop);
        yield return Choice("Save picture…", false, SavePicture);
    }

    private void ToggleOnTop()
    {
        Topmost = settings.SimulatorOnTop = !Topmost;
        save();
    }

    private void SavePicture()
    {
        SaveFileDialog dialog = new() { FileName = "display.png", Filter = "PNG|*.png", AddExtension = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllBytes(dialog.FileName, Png());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StudioMessage.Tell(this, "Display Simulator", "The picture was not saved: " + e.Message);
        }
    }

    private void BackToPlace()
    {
        if (settings.SimulatorLeft is not { } left || settings.SimulatorTop is not { } top) return;
        if (!SimulatorSize.IsReachable(left, top, Math.Max(ActualWidth, 200), Monitors())) return;   // that monitor is gone: the middle of the Studio
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (left, top);
    }

    private void Remember()
    {
        if (!IsLoaded || WindowState != WindowState.Normal || !double.IsFinite(Left) || !double.IsFinite(Top)) return;
        (settings.SimulatorLeft, settings.SimulatorTop) = (Left, Top);   // written at the end
    }

    private IntPtr Hook(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Sized) save();   // the size and the place after a drag
        if (message != Sizing) return IntPtr.Zero;
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        Box asked = Marshal.PtrToStructure<Box>(lParam);
        int aroundWidth = (int)Math.Round((ActualWidth * dpi.DpiScaleX) - (view.Screen.Width * view.Step));
        int aroundHeight = (int)Math.Round((ActualHeight * dpi.DpiScaleY) - (view.Screen.Height * view.Step));
        (PixelBox box, int step) = SimulatorSize.Snap(new(asked.Left, asked.Top, asked.Right, asked.Bottom), (int)wParam, aroundWidth, aroundHeight, view.Screen);
        SizeToContent = SizeToContent.Manual;
        view.Step = step;
        settings.SimulatorStep = step;
        Marshal.StructureToPtr(new Box { Left = box.Left, Top = box.Top, Right = box.Right, Bottom = box.Bottom }, lParam, false);
        handled = true;
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
