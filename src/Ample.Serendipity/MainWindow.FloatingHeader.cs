using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using AvalonDock.Controls;
using AvalonDock.Layout;
using Path = System.IO.Path;

namespace Ample.Serendipity;

/// <summary>
/// The header of a song in a window of its own (a tab taken out of the main window): <see cref="FloatingHeader"/> between the title and the song, and a button
/// that puts the song back. Which header is one choice for all windows, in the settings and in the menu of the title. A window without a song gets none.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<LayoutFloatingWindowControl, FloatingHeader> floatingHeaders = [];

    /// <summary>Gives a floating window its header once its parts are made, and takes it away when it closes.</summary>
    private void WatchFloatingWindow(LayoutFloatingWindowControl window)
    {
        window.Loaded += (_, _) => PutHeader(window);
        window.Closed += (_, _) =>
        {
            if (floatingHeaders.Remove(window, out FloatingHeader? header)) header.Release();
        };
    }

    /// <summary>Gets the header of a floating window (null without one).</summary>
    internal FloatingHeader? HeaderOf(LayoutFloatingWindowControl window) => floatingHeaders.GetValueOrDefault(window);

    // the document that shows in a floating window: the chosen tab, and with panes side by side the one of the pane last worked in. The dock button and a
    // click in the header are for this one, also when it is not a song
    private static LayoutDocument? ShownTab(LayoutFloatingWindowControl window) =>
        window.Model is not LayoutDocumentFloatingWindow model ? null
            : model.Descendents().OfType<LayoutDocument>().Where(d => d.IsSelected).OrderByDescending(d => d.LastActivationTimeStamp ?? DateTime.MinValue).FirstOrDefault();

    // the song a floating window has its header for: the one that shows, else one behind another tab (the header stays while the window holds a song)
    private static LayoutDocument? FloatingTab(LayoutFloatingWindowControl window) =>
        ShownTab(window) is { Content: SongDocument } shown ? shown
            : window.Model is not LayoutDocumentFloatingWindow model ? null
            : model.Descendents().OfType<LayoutDocument>().FirstOrDefault(d => d.Content is SongDocument);

    private void PutHeader(LayoutFloatingWindowControl window)
    {
        string kind = settings.Appearance.FloatingHeader;
        bool song = FloatingTab(window) is not null;
        if (HeaderOf(window) is { } old)
        {
            if (song && old.Kind == kind) return;
            floatingHeaders.Remove(window);
            old.Release();
            (old.Parent as Panel)?.Children.Remove(old);
            TitleParts(window)?.Drop();
        }

        // the theme's window: a grid with the title in row 0, a gap in row 1 and the song in row 2
        if (!song || TitleParts(window) is not { } title || VisualTreeHelper.GetParent(title.Bar) is not Grid grid || grid.RowDefinitions.Count < 3) return;
        FloatingHeader header = new(this, kind, () => { if (ShownTab(window) is { } tab && !ReferenceEquals(Dock.ActiveContent, tab.Content)) Dock.ActiveContent = tab.Content; });
        grid.RowDefinitions[1].Height = GridLength.Auto;
        Grid.SetRow(header, 1);
        Grid.SetColumnSpan(header, Math.Max(1, grid.ColumnDefinitions.Count));
        grid.Children.Add(header);
        floatingHeaders[window] = header;
        title.Add(DockButton(window, title), kind == FloatingHeaders.Full ? header.Menus() : null);
        SyncFloatingHeaders();
    }

    private Button DockButton(LayoutFloatingWindowControl window, FloatingTitle title)
    {
        BarGlyph icon = new() { Width = 14, Height = 14, Data = Geometry.Parse("M4 4h16v16H4zM4 9h16M12 12v5M9.5 14.5l2.5 2.5 2.5-2.5") };   // a window with an arrow into it
        icon.SetResourceReference(BarGlyph.ForegroundProperty, "BarMuted");
        Button dock = new()
        {
            Style = title.ButtonStyle,
            Width = title.ButtonWidth,
            Height = title.ButtonHeight,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Dock as document",
            Content = icon,
        };
        AutomationProperties.SetName(dock, "Dock as document");
        dock.Click += (_, _) =>
        {
            if (ShownTab(window) is { } tab) tab.DockAsDocument();
        };
        return dock;
    }

    /// <summary>Makes the headers show the state of the transport, the view of their song and its name.</summary>
    private void SyncFloatingHeaders()
    {
        foreach ((LayoutFloatingWindowControl window, FloatingHeader header) in floatingHeaders)
        {
            SongDocument? song = ShownTab(window)?.Content as SongDocument;   // no view is lit while another kind of file shows
            header.Sync(song, song is null ? string.Empty : session is { } open ? open.RelativePath(song.Path) : Path.GetFileName(song.Path));
        }
    }

    /// <summary>Gives every floating window the header the settings name (after a change of the setting, or of what a window holds).</summary>
    private void ApplyFloatingHeaders()
    {
        foreach (LayoutFloatingWindowControl window in Dock.FloatingWindows.ToList())
        {
            if (window.IsLoaded) PutHeader(window);
        }
    }

    private void ChooseFloatingHeader(string kind)
    {
        settings.Appearance.FloatingHeader = kind;
        ApplyFloatingHeaders();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>Adds the headers to the menu of a tab: they show for a song in a window of its own, with a check on the one in use.</summary>
    private void AddHeaderChoices(ContextMenu menu)
    {
        Separator line = new();
        menu.Items.Add(line);
        List<MenuItem> choices = [];
        foreach ((string value, string label) in FloatingHeaders.Choices)
        {
            MenuItem item = new() { Header = label, IsCheckable = true, Tag = value };
            item.Click += (_, _) => ChooseFloatingHeader(value);
            choices.Add(item);
            menu.Items.Add(item);
        }

        menu.Opened += (_, _) =>
        {
            bool floats = ItemOfMenu(menu)?.LayoutElement is LayoutDocument { Content: SongDocument } tab && tab.FindParent<LayoutDocumentFloatingWindow>() is not null;
            line.Visibility = floats ? Visibility.Visible : Visibility.Collapsed;
            foreach (MenuItem item in choices)
            {
                item.Visibility = line.Visibility;
                item.IsChecked = (string)item.Tag == settings.Appearance.FloatingHeader;
            }
        };
    }

    /// <summary>Makes a drag on a second position display seek as a drag on the display of this window.</summary>
    internal void ConnectSeek(TransportLcd display)
    {
        display.SeekMoved += target => { if (SeekPolicy.ScrubsLive(playModeNow, built is not null && !builds.ManualBusy)) SeekTo(target); };
        display.SeekCommitted += SeekTo;
        display.SeekCancelled += start => { if (SeekPolicy.ScrubsLive(playModeNow, built is not null && !builds.ManualBusy)) SeekTo(start); };
    }

    /// <summary>Makes a second position slider seek as the slider of this window (their values are tied).</summary>
    internal void ConnectSeek(PositionSlider slider)
    {
        slider.DragBegan += PositionPressed;
        slider.DragDone += PositionReleased;
        slider.DragCancelled += PositionLetBe;
        slider.PreviewKeyDown += PositionKeyDown;
        slider.UiaSeek += PositionUiaSeek;
    }

    private static FloatingTitle? TitleParts(LayoutFloatingWindowControl window) =>
        FindNamed<Border>(window, "Header") is { Child: Grid grid } bar && FindNamed<ContentPresenter>(bar, "HeaderContent") is { } text
            ? new FloatingTitle(bar, grid, text, FindNamed<Button>(bar, "PART_PinClose")) : null;

    private static T? FindNamed<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found && found.Name == name) return found;
            if (FindNamed<T>(child, name) is { } inner) return inner;
        }

        return null;
    }

    /// <summary>The title row of a floating window, with what the header adds to it: the dock button and, for the full header, the menus.</summary>
    private sealed record FloatingTitle(Border Bar, Grid Grid, ContentPresenter Text, Button? Close)
    {
        private const string Mine = "song header";

        /// <summary>Gets the look of the buttons of the title.</summary>
        public Style? ButtonStyle => Close?.Style;

        /// <summary>Gets their width.</summary>
        public double ButtonWidth => Close is { ActualWidth: > 0 } close ? close.ActualWidth : 34;

        /// <summary>Gets their height.</summary>
        public double ButtonHeight => Close is { ActualHeight: > 0 } close ? close.ActualHeight : 26;

        /// <summary>Adds the dock button at the end of the name, and the menus before it.</summary>
        /// <param name="dock">The button.</param>
        /// <param name="menus">The menus, or null.</param>
        public void Add(Button dock, Menu? menus)
        {
            DockPanel parts = new() { Tag = Mine, LastChildFill = false };
            WindowChrome.SetIsHitTestVisibleInChrome(dock, true);
            DockPanel.SetDock(dock, System.Windows.Controls.Dock.Right);
            parts.Children.Add(dock);
            Text.Margin = new Thickness(Text.Margin.Left, Text.Margin.Top, ButtonWidth + 4, Text.Margin.Bottom);
            if (menus is not null)
            {
                WindowChrome.SetIsHitTestVisibleInChrome(menus, true);
                parts.Children.Add(menus);
                Text.HorizontalAlignment = HorizontalAlignment.Right;
                Text.VerticalAlignment = VerticalAlignment.Center;
            }

            Grid.SetColumn(parts, Grid.GetColumn(Text));
            Grid.Children.Add(parts);
        }

        /// <summary>Puts the title back as the theme made it.</summary>
        public void Drop()
        {
            foreach (DockPanel mine in Grid.Children.OfType<DockPanel>().Where(p => p.Tag as string == Mine).ToList()) Grid.Children.Remove(mine);
            Text.ClearValue(FrameworkElement.MarginProperty);
            Text.ClearValue(FrameworkElement.HorizontalAlignmentProperty);
            Text.ClearValue(FrameworkElement.VerticalAlignmentProperty);
        }
    }
}
