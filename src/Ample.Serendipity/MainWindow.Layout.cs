using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Xml;
using AvalonDock.Core;
using AvalonDock.Layout;
using AvalonDock.Serializer.Xml;

namespace Ample.Serendipity;

/// <summary>
/// The docking panels of the window (AvalonDock, an unmodified package under the Ms-PL): showing and hiding them from the View menu,
/// keeping the layout and the window place between runs, and putting the default layout back with Reset window layout.
/// A saved layout is never trusted: it is read inside a guard, panels that float off every screen are docked again, and any failure
/// falls back to the default layout that the window had at start.
/// </summary>
public partial class MainWindow
{
    private string? defaultDockXml;   // the layout the window has from its XAML, kept for Reset and for a saved layout that does not load

    private readonly BusyGate busy = new();
    private DispatcherTimer? busyDelay;

    /// <summary>
    /// Starts work that would make the window stutter: the window greys out with the message if the work is still running after a short delay
    /// (a fast action never flashes the screen). Dispose the result when the work ended, also when it failed.
    /// </summary>
    /// <param name="message">What the person is waiting for.</param>
    /// <param name="cancel">What the Cancel button does (it is shown only when this is given).</param>
    /// <returns>The scope to dispose.</returns>
    private IDisposable BeginBusy(string message, Action? cancel = null)
    {
        IDisposable scope = busy.Begin(message, cancel);
        ShowBusyAfterDelay();
        return scope;
    }

    private void ShowBusyAfterDelay()
    {
        busy.Changed -= BusyChanged;
        busy.Changed += BusyChanged;
        if (busyDelay is not null) return;
        busyDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        busyDelay.Tick += (_, _) =>
        {
            busyDelay!.Stop();
            busyDelay = null;
            BusyChanged();
        };
        busyDelay.Start();
    }

    private void BusyCancelClick(object sender, RoutedEventArgs e) => busy.RequestCancel();

    private void BusyChanged()
    {
        if (!busy.IsBusy || busy.InOwnWindow)
        {
            busyDelay?.Stop();
            busyDelay = null;
            BusyOverlay.Visibility = Visibility.Collapsed;
            return;
        }

        BusyText.Text = busy.Message;
        BusyBar.IsIndeterminate = busy.Progress is null;
        if (busy.Progress is { } fraction) BusyBar.Value = fraction;
        BusyCancel.Visibility = busy.CanCancel ? Visibility.Visible : Visibility.Collapsed;
        if (busyDelay is null) BusyOverlay.Visibility = Visibility.Visible;   // the delay is over: show it (and keep the newest message)
    }

    /// <summary>Gets whether this run only takes a picture (--shot): it neither reads nor writes the person's layout.</summary>
    private static bool PictureRun => Environment.GetCommandLineArgs().Contains("--shot", StringComparer.Ordinal);

    /// <summary>Gives the main areas a name that a screen reader says (the drawn views are named by their documents).</summary>
    private void NameForScreenReaders()
    {
        void Name(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);
        Name(Explorer, "Solution Explorer");
        Name(Toolbox, "Toolbox");
        Name(Properties, "Properties");
        Name(ErrorList, "Error List");
        Name(Position, "Playback position");
        Name(LoopToggle, "Loop");
        Name(LiveToggle, "Live rebuild");
        Name(WaveToggle, "Waveform player");
    }

    /// <summary>Applies the layout of the settings file: the window bounds (on a screen that exists) and the panels.</summary>
    private void ApplyStoredLayout()
    {
        defaultDockXml = SerializeDock();
        if (PictureRun)
        {
            // a picture run starts from the default layout; AMPLE_STUDIO_SHOT_HIDE=explorer,toolbox,properties,errors hides panels for a picture of that
            foreach (string id in (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_HIDE") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)) Panel(id)?.Hide();
            // AMPLE_STUDIO_SHOT_WIDTH=900: a window that many units wide (a picture of the bar when it folds)
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LABELS") == "1") settings.Appearance.ShowLabels = true;   // a picture with Show labels on
            if (double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_WIDTH"), System.Globalization.CultureInfo.InvariantCulture, out double shotWidth)) Width = shotWidth;
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_DOCKROUNDTRIP") == "1" && defaultDockXml is not null) RestoreDock(defaultDockXml);
            return;
        }

        PanelLayout layout = settings.Layout;
        layout.Normalize(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (layout is { WindowLeft: { } left, WindowTop: { } top, WindowWidth: { } width, WindowHeight: { } height })
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }

        if (layout.Maximized) WindowState = WindowState.Maximized;
        if (layout.DockXml is { } xml) RestoreDock(xml);
    }

    private string? SerializeDock()
    {
        try
        {
            using StringWriter writer = new(System.Globalization.CultureInfo.InvariantCulture);
            new XmlLayoutSerializer(Dock).Serialize(writer);
            return writer.ToString();
        }
        catch (Exception ex) when (ex is InvalidOperationException or XmlException or IOException)
        {
            return null;   // the layout is not kept this time; the saved one stays
        }
    }

    /// <summary>The content that belongs to a panel id (null for an id this window does not know: such a panel is dropped from a saved layout).</summary>
    private object? ContentOf(string? id) => id switch
    {
        "explorer" => Explorer,
        "toolbox" => Toolbox,
        "errors" => ErrorList,
        "buildlog" => BuildLogView,
        "songlog" => SongLogView,
        "assistant" => AssistantView,
        "templates" => TemplatesView,
        "outline" => OutlineView,
        "properties" => Properties,
        _ => null,
    };

    /// <summary>Loads a layout; a layout that does not load gives the default one, and the default one is the last resort.</summary>
    private bool RestoreDock(string xml)
    {
        // the files that are open now are not in a saved or default layout: they are put back afterwards
        List<IStudioDocument> open = [.. OpenDocuments()];
        IStudioDocument? active = activeDocument;
        try
        {
            LoadDock(xml);
            AddLaterPanels();   // a layout saved before a panel existed gets it as a tab (PanelLayout.LaterPanels)
            DockFloatsOffScreen();
            ReattachDocuments(open, active);
            return true;
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException or ArgumentException or InvalidCastException or NullReferenceException or IOException)
        {
            // a saved layout is untrusted UI state; whatever is wrong with it, the window starts with its default layout
            string log = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(StudioSettings.DefaultPath)!, "errors.log");
            File.AppendAllText(log, $"{DateTime.Now:s} layout not restored: {ex.GetType().Name}{Environment.NewLine}");
            if (defaultDockXml is not null && !ReferenceEquals(xml, defaultDockXml))
            {
                try { LoadDock(defaultDockXml); }
                catch (Exception again) when (again is XmlException or InvalidOperationException or ArgumentException or InvalidCastException or NullReferenceException)
                {
                    return false;
                }
            }

            ReattachDocuments(open, active);
            return false;
        }
    }

    private void LoadDock(string xml)
    {
        XmlLayoutSerializer serializer = new(Dock);
        serializer.LayoutSerializationCallback += (_, e) =>
        {
            object? content = ContentOf(e.Model.ContentId);
            if (content is null) e.UnresolvedContentHandling = UnresolvedContentHandling.Remove;
            else e.Content = content;
        };
        using StringReader reader = new(xml);
        serializer.Deserialize(reader);
    }

    /// <summary>Docks again a panel that floats at a place on no screen (a monitor that is not there any more).</summary>
    private void DockFloatsOffScreen()
    {
        foreach (LayoutAnchorable panel in Dock.Layout.Descendents().OfType<LayoutAnchorable>().Where(a => a.IsFloating).ToList())
        {
            if (PanelLayout.IsReachable(panel.FloatingLeft, panel.FloatingTop, panel.FloatingWidth, panel.FloatingHeight,
                SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)) continue;
            try { panel.Dock(); }
            catch (InvalidOperationException) { panel.Hide(); }
        }
    }

    /// <summary>Finds a panel of the current layout by its id (the layout can have been replaced by a saved one).</summary>
    private LayoutAnchorable? Panel(string id) => Dock.Layout.Descendents().OfType<LayoutAnchorable>().FirstOrDefault(a => a.ContentId == id);

    /// <summary>Shows a panel (also a hidden or closed one) and makes it the selected tab of its pane.</summary>
    private void ShowPanel(string id)
    {
        LayoutAnchorable? panel = Panel(id);
        if (panel is null)
        {
            ResetLayoutClick(this, new RoutedEventArgs());   // the panel is gone from this layout: the default layout has it
            panel = Panel(id);
        }

        if (panel is null) return;
        panel.Show();
        panel.IsSelected = true;
        panel.IsActive = true;
    }

    /// <summary>Writes what the window looks like now into the settings and saves them (not for a picture run).</summary>
    private void SaveLayout()
    {
        if (PictureRun) return;
        PanelLayout layout = settings.Layout;
        if (SerializeDock() is { Length: <= PanelLayout.MaxDockXml } xml) layout.DockXml = xml;
        layout.Maximized = WindowState == WindowState.Maximized;
        Rect bounds = layout.Maximized ? RestoreBounds : new Rect(Left, Top, Width, Height);
        if (WindowState != WindowState.Minimized && !bounds.IsEmpty)
        {
            layout.WindowLeft = bounds.Left;
            layout.WindowTop = bounds.Top;
            layout.WindowWidth = bounds.Width;
            layout.WindowHeight = bounds.Height;
        }

        _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void ViewMenuOpened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != ViewMenu) return;
        ShowRightItem.IsChecked = Panel("properties")?.IsVisible == true;
        ShowBottomItem.IsChecked = Panel("errors")?.IsVisible == true;
        PlayLightsItem.IsChecked = settings.Appearance.PlayLights;
    }

    private void TogglePropertiesClick(object sender, RoutedEventArgs e) => TogglePanel("properties", ShowRightItem.IsChecked);

    private void ToggleErrorListClick(object sender, RoutedEventArgs e) => TogglePanel("errors", ShowBottomItem.IsChecked);

    private void ViewBuildLogClick(object sender, RoutedEventArgs e) => ShowBuildLog();

    private void ViewSongLogClick(object sender, RoutedEventArgs e)
    {
        AddLaterPanels();
        ShowPanel("songlog");
    }

    private void ViewAssistantClick(object sender, RoutedEventArgs e)
    {
        AddLaterPanels();
        ShowPanel("assistant");
    }

    /// <summary>Shows the Build Log; a saved layout from before it existed gets it next to the Error List, without resetting the layout.</summary>
    private void ShowBuildLog()
    {
        AddLaterPanels();
        ShowPanel("buildlog");
    }

    /// <summary>
    /// Adds the panels that came to the Studio after a layout was saved (<see cref="PanelLayout.LaterPanels"/>) as tabs next to the panel each names, as Output sits next
    /// to the Error List in Visual Studio; the tab that was selected there stays selected. A panel the person closed is in the layout (hidden) and stays closed.
    /// A new panel after a release: add its row to <see cref="PanelLayout.LaterPanels"/>, its content to <see cref="ContentOf"/> and its tab to the default layout.
    /// </summary>
    private void AddLaterPanels()
    {
        List<string> present = [.. Dock.Layout.Descendents().OfType<LayoutAnchorable>().Select(a => a.ContentId).Where(id => id is not null)!];
        foreach (LaterPanel later in PanelLayout.Missing(present))
        {
            if (ContentOf(later.Id) is not FrameworkElement view) continue;
            if (DefaultPanelOf(later.Id) is { } old) old.Content = null;   // the panel of the default layout lets go of the view before a new tab takes it
            LayoutAnchorable added = new() { ContentId = later.Id, Title = later.Title, CanClose = true, Content = view };
            if (Panel(later.NextTo) is { Parent: LayoutAnchorablePane pane } neighbour)
            {
                LayoutAnchorable selected = pane.Children.OfType<LayoutAnchorable>().FirstOrDefault(a => a.IsSelected) ?? neighbour;
                pane.Children.Add(added);
                selected.IsSelected = true;
            }
            else
            {
                added.AddToLayout(Dock, AnchorableShowStrategy.Bottom);
            }
        }
    }

    // the panel object of the default layout (in the XAML) that holds a view, so a new tab can take the view over
    private LayoutAnchorable? DefaultPanelOf(string id) => id switch
    {
        "buildlog" => BuildLogItem,
        "songlog" => SongLogItem,
        "assistant" => AssistantItem,
        "templates" => TemplatesItem,
        "outline" => OutlineItem,
        _ => null,
    };

    private void TogglePanel(string id, bool show)
    {
        if (show) ShowPanel(id);
        else Panel(id)?.Hide();
    }

    private void ResetLayoutClick(object sender, RoutedEventArgs e)
    {
        settings.Layout.ResetPanels();
        if (defaultDockXml is not null) RestoreDock(defaultDockXml);
        Status.Text = "The window layout is back to the default (documents and the project are untouched).";
    }
}
