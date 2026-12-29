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
    private string layoutNow = Workflow.Ample;   // the layout whose panels the window shows: ample or nectar (the behaviour "layout")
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
        Name(Explorer, "Project panel");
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
            if (StudioMaterials.On) StudioPanels();
            // a picture run starts from the default layout; AMPLE_STUDIO_SHOT_HIDE=explorer,toolbox,properties,errors hides panels for a picture of that
            foreach (string id in (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_HIDE") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)) Panel(id)?.Hide();
            // AMPLE_STUDIO_SHOT_WIDTH=900: a window that many units wide (a picture of the bar when it folds)
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LABELS") == "1") settings.Appearance.ShowLabels = true;   // a picture with Show labels on
            if (double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_WIDTH"), System.Globalization.CultureInfo.InvariantCulture, out double shotWidth)) Width = shotWidth;
            if (double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_HEIGHT"), System.Globalization.CultureInfo.InvariantCulture, out double shotHeight)) Height = shotHeight;   // and that high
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

        if (layout.Maximized) FillItsScreen(this);
        layoutNow = StudioBehaviour.Of("layout");
        SongDocument.Lanes = layout.Lanes;
        SongDocument.LanesChanged += LanesMoved;
        Closed += (_, _) => SongDocument.LanesChanged -= LanesMoved;
        if (layout.DockOf(DockName) is { } xml) RestoreDock(xml);
        else if (layoutNow == Workflow.Nectar || StudioMaterials.On) RestoreDefaultPanels();
        if (StudioMaterials.On) AssistantUnderTheSong(layout);
        // the monitor opens every device: with MIDI in off that waits until the person opens it, or another program would lose its keyboard at our start
        if (!settings.Midi.On) Panel("midi-monitor")?.Hide();
    }

    /// <summary>Follows the behaviour "layout": keeps the panels of the layout that goes and shows those of the one that comes. The open files stay.</summary>
    private void ApplyWorkflowLayout()
    {
        string next = StudioBehaviour.Of("layout");
        if (next == layoutNow || PictureRun || defaultDockXml is null) return;
        if (SerializeDock() is { Length: <= PanelLayout.MaxDockXml } xml) settings.Layout.KeepDock(DockName, xml);
        layoutNow = next;
        if (settings.Layout.DockOf(DockName) is { } kept) RestoreDock(kept);
        else RestoreDefaultPanels();
        ShowProblemCount(problemCount);
    }

    // the default panels of the layout that holds: those of the XAML, and in Nectar only the files, in front, and the toolbox beside the song
    private void RestoreDefaultPanels()
    {
        if (defaultDockXml is null) return;
        RestoreDock(defaultDockXml);
        if (StudioMaterials.On)
        {
            StudioPanels();
            return;
        }

        if (layoutNow != Workflow.Nectar) return;
        foreach (string id in PanelLayout.ClosedInNectar) Panel(id)?.Hide();
        if (Panel("explorer") is { } files) files.IsSelected = true;
    }

    // AMPLE Metal keeps its panels apart: its default is another one
    private string DockName => StudioMaterials.On ? PanelLayout.OfMetal : layoutNow;

    private void LanesMoved(SongDocument from)
    {
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>().Where(s => !ReferenceEquals(s, from))) song.ShowLanes();
        FollowMixerPanel();
    }

    private (int Errors, int Warnings) problemCount;

    /// <summary>Says in the status bar how many problems the song has while the Error List is closed; a click opens the list.</summary>
    /// <param name="count">The errors and the warnings.</param>
    private void ShowProblemCount((int Errors, int Warnings) count)
    {
        problemCount = count;
        bool say = (layoutNow == Workflow.Nectar || StudioMaterials.On) && count is not (0, 0) && (Panel("errors") is not { IsVisible: true } list || list.IsAutoHidden);
        ProblemsButton.Visibility = say ? Visibility.Visible : Visibility.Collapsed;
        ProblemsText.Text = (count.Errors, count.Warnings) switch
        {
            (0, 1) => "1 warning",
            (0, int w) => w + " warnings",
            (1, _) => "1 error",
            (int e, _) => e + " errors",
        };
    }

    private void CountProblems(IReadOnlyList<Ample.Language.Diagnostic>? found) => ShowProblemCount((
        found?.Count(d => d.Severity == Ample.Language.Severity.Error) ?? 0, found?.Count(d => d.Severity == Ample.Language.Severity.Warning) ?? 0));

    private void ProblemsClick(object sender, RoutedEventArgs e)
    {
        ShowPanel("errors");
        ShowProblemCount(problemCount);
    }

    internal string? SerializeDock()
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
        "sounds" => SoundsView,
        "toolbox" => Toolbox,
        "errors" => ErrorList,
        "buildlog" => BuildLogView,
        "songlog" => SongLogView,
        "assistant" => AssistantView,
        "templates" => TemplatesView,
        "outline" => OutlineView,
        "source-control" => SourceControlView,
        "properties" => Properties,
        _ => PanelView(id),   // a panel that is made when it is opened first (MainWindow.MidiPanels.cs)
    };

    /// <summary>Loads a layout; a layout that does not load gives the default one, and the default one is the last resort.</summary>
    internal bool RestoreDock(string xml)
    {
        LeaveLookOnly();   // its tab is in no layout
        // the files that are open now are not in a saved or default layout: they are put back afterwards
        List<IStudioDocument> open = [.. OpenDocuments()];
        IStudioDocument? active = activeDocument;
        try
        {
            LoadDock(xml);
            AddLaterPanels();   // a layout saved before a panel existed gets it as a tab (PanelLayout.LaterPanels)
            DockFloatsOffScreen();
            ReattachDocuments(open, active);
            Dispatcher.BeginInvoke(SyncPanels);   // the window can still be in its constructor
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
            Dispatcher.BeginInvoke(SyncPanels);   // the window can still be in its constructor
            return false;
        }
    }

    private void LoadDock(string xml)
    {
        XmlLayoutSerializer serializer = new(Dock);
        serializer.LayoutSerializationCallback += (_, e) =>
        {
            object? content = ContentOf(e.Model.ContentId);
            if (content is null)
            {
                e.UnresolvedContentHandling = UnresolvedContentHandling.Remove;
                return;
            }

            if (e.Model is LayoutAnchorable panel)
            {
                panel.Title = PanelLayout.TitleOf(panel.ContentId, panel.Title);   // a layout saved as "Solution Explorer" opens as "Project", in the same place
                HoldPanel(panel);
            }

            e.Content = content;
        };
        using StringReader reader = new(xml);
        serializer.Deserialize(reader);
        if (Panel("explorer") is { } project) project.Title = PanelLayout.TitleOf(project.ContentId, project.Title);   // whatever the file held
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
    internal LayoutAnchorable? Panel(string id) => Dock.Layout.Descendents().OfType<LayoutAnchorable>().FirstOrDefault(a => a.ContentId == id);

    /// <summary>Shows a panel (also a hidden or closed one) and makes it the selected tab of its pane.</summary>
    private void ShowPanel(string id)
    {
        LayoutAnchorable? panel = Panel(id) ?? AddPanel(id);
        if (panel is null)
        {
            ResetLayoutClick(this, new RoutedEventArgs());   // the panel is gone from this layout: the default layout has it
            panel = Panel(id);
        }

        if (panel is null) return;
        panel.Show();
        if (panel.IsAutoHidden) panel.ToggleAutoHide();   // asked for by its name: it opens in its place, not for a moment
        panel.IsSelected = true;
        panel.IsActive = true;
    }

    /// <summary>
    /// Lets a window fill the screen it stands on. A window that is made as filling the screen goes to the first screen, whatever its place: it is made at its place first and fills the screen
    /// from there.
    /// </summary>
    /// <param name="window">The window, not shown yet.</param>
    internal static void FillItsScreen(Window window)
    {
        if (new System.Windows.Interop.WindowInteropHelper(window).Handle != IntPtr.Zero) window.WindowState = WindowState.Maximized;
        else window.SourceInitialized += (_, _) => window.WindowState = WindowState.Maximized;
    }

    /// <summary>Writes what the window looks like now into the settings and saves them (not for a picture run).</summary>
    private void SaveLayout()
    {
        if (PictureRun) return;
        PanelLayout layout = settings.Layout;
        if (SerializeDock() is { Length: <= PanelLayout.MaxDockXml } xml) layout.KeepDock(DockName, xml);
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
        WaveformsItem.IsChecked = settings.Appearance.BlockWaveforms;
        FillWaveStyles();
        SimulatorItem.IsChecked = displays?.SimulatorOpen == true;
        ShowLabelsItem.IsChecked = settings.Appearance.ShowLabels;
        PlayWaveItem.IsChecked = WaveToggle.IsChecked == true;
        foreach (System.Windows.Controls.MenuItem item in ItemsUnder(ViewMenu))
        {
            if (item.Tag is string tag && tag.StartsWith("panel:", StringComparison.Ordinal)) item.IsChecked = Panel(tag[6..])?.IsVisible == true;
        }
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
            // the panel it names, or a panel that belongs beside the same one when the person closed that (a closed panel is in no pane)
            IEnumerable<string> beside = PanelLayout.LaterPanels.Where(p => p.NextTo == later.NextTo).Select(p => p.Id).Prepend(later.NextTo);
            if (beside.Select(Panel).FirstOrDefault(p => p is { Parent: LayoutAnchorablePane }) is { Parent: LayoutAnchorablePane pane } neighbour)
            {
                LayoutAnchorable selected = pane.Children.OfType<LayoutAnchorable>().FirstOrDefault(a => a.IsSelected) ?? neighbour;
                pane.Children.Insert(later.Directly ? pane.Children.IndexOf(neighbour) + 1 : pane.Children.Count, added);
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
        "sounds" => SoundsItem,
        "source-control" => SourceControlPanelItem,
        _ => null,
    };

    private void TogglePanel(string id, bool show)
    {
        if (show) ShowPanel(id);
        else Panel(id)?.Hide();
    }

    private void ResetLayoutClick(object sender, RoutedEventArgs e)
    {
        settings.Layout.ResetPanels(DockName);
        SongDocument.Lanes = settings.Layout.Lanes;
        RestoreDefaultPanels();
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.ShowLanes();
        Status.Text = "The window layout is back to the default (documents and the project are untouched).";
    }
}
