using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The sample check of the open songs: it runs in the background when the person goes to a song for the first time; the blocking window comes up when it takes
/// more than three seconds, or when Play is pressed before it is done. Opening the project reads no song. A status bar icon says when the person chose to
/// check less.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan SampleGrace = TimeSpan.FromSeconds(3);

    private SampleCheckRun? sampleCheck;
    private SampleCheckWindow? sampleWindow;
    private Button? sampleIcon;
    private DispatcherTimer? sampleIconTimer;

    // restoring tabs makes and activates each of them in turn; only the tab the person ends up on counts
    private bool restoringTabs;

    // a project opens: nothing is read yet
    private void NewSampleCheck(StudioSession opened)
    {
        sampleCheck?.Dispose();
        sampleCheck = PictureRun ? null : new SampleCheckRun(opened, SampleCheckStore.Choice(opened.ProjectRoot));   // a picture run touches no local files
        ShowSampleIcon();
    }

    // called when a tab is activated, not when it is made
    private void CheckActiveSongSamples()
    {
        if (restoringTabs || sampleCheck is not { } run || ActiveDocument is not SongDocument song || !run.Open(song.Path, song.Text)) return;
        WatchSampleIcon();
        _ = AskIfSlowAsync(run);
    }

    private async Task AskIfSlowAsync(SampleCheckRun run)
    {
        await Task.Delay(SampleGrace);
        // songs in jam mode only never show the window
        while (!run.IsDone && !run.Needed && ReferenceEquals(run, sampleCheck)) await Task.Delay(200);
        if (ReferenceEquals(run, sampleCheck) && run.Choice == SampleChoice.Wait && !run.IsDone && !windowClosed) AskAboutSamples();
    }

    /// <summary>Before a song plays through the segment engine: false when it may not play (the project was closed).</summary>
    private bool SampleGate() =>
        sampleCheck is not { } run || run.IsDone || run.Choice != SampleChoice.Wait || PictureRun || (sampleWindow is null && AskAboutSamples());

    private bool AskAboutSamples()
    {
        if (sampleCheck is not { } run || session is not { } current || sampleWindow is not null) return false;
        SampleCheckWindow window = sampleWindow = new SampleCheckWindow(() => (run.Done, run.Total, run.IsDone)) { Owner = this };
        try
        {
            window.ShowDialog();
        }
        finally
        {
            sampleWindow = null;
        }

        switch (window.Result)
        {
            case SampleAnswer.SizeAndDate:
                SampleCheckStore.Remember(current.ProjectRoot, SampleChoice.SizeAndDate);
                run.Choose(SampleChoice.SizeAndDate);
                WatchSampleIcon();
                return true;
            case SampleAnswer.CloseProject:
                _ = CloseProjectAsync();
                return false;
            default:
                return true;
        }
    }

    // the project settings were saved: an open song may now play through the segment engine, or another choice was made
    private void SampleSettingsChanged(StudioSession current)
    {
        if (sampleCheck is not { } run) return;
        run.Reload(SampleCheckStore.Choice(current.ProjectRoot));
        WatchSampleIcon();
        _ = AskIfSlowAsync(run);
    }

    private void WatchSampleIcon()
    {
        if (sampleIcon is null)
        {
            sampleIcon = SampleCheckIcon.Button(() =>
            {
                sampleCheck?.CheckNow();
                WatchSampleIcon();
            });
            SampleCheckBox.Child = sampleIcon;
            sampleIconTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            sampleIconTimer.Tick += (_, _) => ShowSampleIcon();
        }

        sampleIconTimer!.Start();
        ShowSampleIcon();
    }

    private void ShowSampleIcon()
    {
        if (sampleIcon is null) return;
        SampleCheckRun? run = sampleCheck;
        bool shown = run is { Needed: true, CheckedNow: false } && run.Choice != SampleChoice.Wait;
        sampleIcon.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (shown) SampleCheckIcon.Show(sampleIcon, run!.IsDone || run.Total <= 0 ? null : (run.Done, run.Total));
        if (run is null || run.IsDone) sampleIconTimer?.Stop();
    }

    /// <summary>Closes the open project: its files, its playback and builds. The window then waits for another project.</summary>
    private async Task CloseProjectAsync()
    {
        if (session is not { } closing) return;
        if (!await SettleEditsAsync([.. OpenDocuments()]) || !await SettleFilesAsync() || !ReferenceEquals(session, closing)) return;
        if (!AskAboutUnsaved(out bool save)) return;
        if (save && !await SaveAllAsync()) return;
        if (!ReferenceEquals(session, closing)) return;
        projectOpens.Next();
        fileOpens.Next();
        sampleCheck?.Dispose();
        sampleCheck = null;
        ShowSampleIcon();
        StopDebugging();
        builds.CancelAll();
        StopAudio();
        CloseAllDocuments();
        closedDocuments.Clear();
        playingSong = null;
        freeRegion = null;
        masterPeaks = null;
        playingWaves = null;
        WaveStrip.Show(null, 120, 4);
        WaveStrip.Caption = null;
        lastSong = null;
        built?.Dispose();
        built = null;
        builtText = string.Empty;
        CloseRedux();
        sampleWatcher?.Dispose();
        sampleWatcher = null;
        DisconnectServer();
        if (AssistantView.Backend is IAsyncDisposable old) _ = old.DisposeAsync().AsTask();
        if (KodaHelper.Backend is IAsyncDisposable oldKoda) _ = oldKoda.DisposeAsync().AsTask();
        AssistantView.Conversations = null;
        AssistantView.Backend = null;
        KodaHelper.Backend = null;
        AssistantView.ProjectRoot = null;
        KodaHelper.ProjectRoot = null;
        EditorButtons.ApplyApp(Ample.Storage.Projects.ProjectLooks.Default);
        closing.RecordProject("Closed the project");
        MidiLive.LiveInstruments.Shared.EndBuilds(closing);
        closing.Dispose();
        MemoryMayBeFreed();
        session = null;
        Explorer.Show(string.Empty);
        (ProjectChipText.Text, ProjectChip.ToolTip) = ("No project", null);
        ShowActive();
        Status.Text = "The project is closed. Open a project from the File menu.";
    }
}

/// <summary>The status bar icon of a sample check that checks less: hover says why, a click or a tap opens the same words with "Check now".</summary>
internal static class SampleCheckIcon
{
    internal const string About = "Samples are checked by size and date only. A sample replaced by one with the same size and date is not noticed.";

    internal static Button Button(Action checkNow)
    {
        System.Windows.Shapes.Path path = new()
        {
            Data = Geometry.Parse("M8,1.5 L15,14.5 L1,14.5 Z M8,6 L8,10 M8,12.2 L8,12.3"),
            Stroke = Brushes.White,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        Canvas canvas = new() { Width = 16, Height = 16 };
        canvas.Children.Add(path);
        FrameworkElementFactory back = new(typeof(Border));
        back.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        back.SetValue(Border.PaddingProperty, new Thickness(3, 1, 3, 1));
        back.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        Button button = new()
        {
            Template = new ControlTemplate(typeof(Button)) { VisualTree = back },
            Content = new Viewbox { Width = 14, Height = 14, Child = canvas },
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        Popup popup = new() { PlacementTarget = button, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true };
        popup.Child = Card(() =>
        {
            popup.IsOpen = false;
            checkNow();
        });
        MenuToggle.Of(popup);
        button.Tag = popup;
        button.Click += (_, _) =>
        {
            if (button.ToolTip is ToolTip tip) tip.IsOpen = false;
            popup.IsOpen = true;
        };
        button.Unloaded += (_, _) => popup.IsOpen = false;
        AutomationProperties.SetName(button, "Sample check");
        return button;
    }

    internal static void Show(Button button, (int Done, int Total)? progress)
    {
        string text = About;
        if (progress is { } at) text += string.Create(CultureInfo.InvariantCulture, $" Checking samples, {at.Done} of {at.Total}.");
        if (AutomationProperties.GetHelpText(button) == text) return;
        AutomationProperties.SetHelpText(button, text);
        button.ToolTip = new ToolTip { Content = Words(text) };
        ((TextBlock)((StackPanel)((Border)((Popup)button.Tag).Child).Child).Children[0]).Text = text;
    }

    // what a click or a tap opens, in the theme's colours
    internal static Border Card(Action checkNow)
    {
        StackPanel inside = new();
        TextBlock words = Words(string.Empty);
        words.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        inside.Children.Add(words);
        Button now = new() { Content = "Check now", Padding = new Thickness(12, 3, 12, 4), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        now.Click += (_, _) => checkNow();
        inside.Children.Add(now);
        Border card = new() { Child = inside, Padding = new Thickness(10, 8, 10, 8), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "TipBack");
        card.SetResourceReference(Border.BorderBrushProperty, "TipLine");
        return card;
    }

    private static TextBlock Words(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, LineHeight = 18, Padding = new Thickness(0, 0, 0, 2) };
}
