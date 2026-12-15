using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Ample.Serendipity;

/// <summary>
/// The title bar of the main window, given to every other window of the Studio (dialogs, Settings, the take review, tool forms): no Windows title bar, but the icon, the title and
/// the window buttons in the theme's colours, with the neon line under it. It is given once, when a window loads, by a handler for all windows, so a new dialog gets it without code
/// of its own. Windows without a frame (pictures, drag ghosts) and the docking panels' own windows keep theirs.
/// </summary>
public static class ThemedChrome
{
    private const double Height = 32;
    private static bool registered;

    /// <summary>Gives the title bar to every window that loads from now on (once).</summary>
    public static void Register()
    {
        if (registered) return;
        registered = true;
        // the first size of a window is set in its first layout, inside Show and before it is drawn, so the Windows title bar is never seen; Loaded is the fallback
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) =>
        {
            if (sender is Window window) Dress(window);
        }));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window window) Dress(window);
        }));
    }

    /// <summary>A short label shown at the right of the title bar, next to the caption buttons (empty for none).</summary>
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.RegisterAttached(
        "Badge", typeof(string), typeof(ThemedChrome), new PropertyMetadata(string.Empty));

    /// <summary>Gets the badge text of a window.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The text.</returns>
    public static string GetBadge(DependencyObject window) => (string)window.GetValue(BadgeProperty);

    /// <summary>Sets the badge text of a window; set it before the window is shown.</summary>
    /// <param name="window">The window.</param>
    /// <param name="value">The text.</param>
    public static void SetBadge(DependencyObject window, string value) => window.SetValue(BadgeProperty, value);

    /// <summary>Whether a window gets the themed title bar.</summary>
    public static bool Wants(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window is not MainWindow && window.WindowStyle != WindowStyle.None && !window.AllowsTransparency && WindowChrome.GetWindowChrome(window) is null
            && window.GetType().Namespace?.StartsWith("AvalonDock", StringComparison.Ordinal) != true && window.Content is not null;
    }

    /// <summary>Gives a window the themed title bar (nothing when it does not want one, or has it already).</summary>
    public static void Dress(Window window)
    {
        if (!Wants(window)) return;
        bool resizable = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = Height,
            ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        object content = window.Content;
        window.Content = null;
        UIElement body = content as UIElement ?? new ContentPresenter { Content = content };

        DockPanel bar = new() { Height = Height, LastChildFill = true };
        bar.SetResourceReference(Panel.BackgroundProperty, "TitleBack");
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        WindowChrome.SetIsHitTestVisibleInChrome(buttons, true);
        DockPanel.SetDock(buttons, Dock.Right);
        if (window.ResizeMode != ResizeMode.NoResize && window.WindowStyle != WindowStyle.ToolWindow)
        {
            buttons.Children.Add(Caption("", "Minimize", "Minimize", () => SystemCommands.MinimizeWindow(window)));
        }

        if (resizable && window.WindowStyle != WindowStyle.ToolWindow)
        {
            Button maximize = Caption("", "Maximize", "Maximize", () =>
            {
                if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
                else SystemCommands.MaximizeWindow(window);
            });
            buttons.Children.Add(maximize);
        }

        Button close = Caption("", "Close window", "Close", () => window.Close(), closeStyle: true);
        buttons.Children.Add(close);
        bar.Children.Add(buttons);

        Border? badgeBox = null;
        if (GetBadge(window) is { Length: > 0 } badgeText)
        {
            // small, straight capitals (Bahnschrift is on every Windows 10 and 11); capitals have no descenders, so nothing can be clipped
            TextBlock label = new()
            {
                Text = badgeText.ToUpperInvariant(),
                FontFamily = new FontFamily("Bahnschrift SemiBold SemiCondensed, Segoe UI Semibold"),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0, 1, 0, 1),
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            Border badge = new()
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = label,
                IsHitTestVisible = false,
            };
            badge.SetResourceReference(Border.BorderBrushProperty, "Accent");
            badgeBox = badge;
        }

        Image icon = new() { Width = 16, Height = 16, Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        icon.Source = window.Icon ?? AppIcon();
        DockPanel.SetDock(icon, Dock.Left);
        bar.Children.Add(icon);
        TextBlock title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Window.Title)) { Source = window });
        // a window with a badge never gets wider for its title: the title ends in an ellipsis when there is too little room
        // (the badge is cut off at the right edge when even the title has no room left)
        if (badgeBox is not null)
        {
            Grid cell = new();
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(badgeBox, 1);
            cell.Children.Add(title);
            cell.Children.Add(badgeBox);
            bar.Children.Add(new ShrinkCell { Child = cell, ClipToBounds = true });
        }
        else
        {
            bar.Children.Add(title);
        }

        Border line = new() { Height = StudioTheme.TitleLineHeight, Effect = StudioTheme.TitleGlow(), IsHitTestVisible = false };
        line.SetResourceReference(Border.BackgroundProperty, "TitleLine");

        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(line, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(line);
        root.Children.Add(body);
        Border frame = new() { BorderThickness = new Thickness(1), Child = root, Tag = "themed-chrome" };
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        window.Content = frame;
        // a maximized window without a Windows frame reaches past the screen by the resize border: the frame takes it back in
        window.StateChanged += (_, _) =>
        {
            Thickness border = SystemParameters.WindowResizeBorderThickness;
            frame.BorderThickness = window.WindowState == WindowState.Maximized ? new Thickness(border.Left + 2, border.Top + 2, border.Right + 2, border.Bottom + 2) : new Thickness(1);
        };
    }

    private static ImageSource? AppIcon()
    {
        try
        {
            return new BitmapImage(new Uri("pack://application:,,,/ample.ico"));
        }
        catch (Exception e) when (e is System.IO.IOException or UriFormatException or NotSupportedException or InvalidOperationException)
        {
            return null;   // no application (a test): no icon
        }
    }

    private static Button Caption(string glyph, string name, string tip, Action click, bool closeStyle = false)
    {
        Button button = new() { ToolTip = tip, Width = 40, Height = Height };
        button.SetResourceReference(FrameworkElement.StyleProperty, closeStyle ? "CaptionCloseButton" : "CaptionButton");
        TextBlock text = new() { Text = glyph, FontSize = 10 };
        text.SetResourceReference(FrameworkElement.StyleProperty, "ToolIcon");
        button.Content = text;
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }
}
