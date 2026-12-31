using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The preview window of a sound file of the project (J4, the twin of web/app/filepreview.js): the waveform, Play and Stop, a click in the waveform plays from there,
/// Repeat, the path (a click copies it) and a chip to drag the file onto the board like a file of the project tree. It does not block the Studio and stays open until it
/// is closed, so one sound can be tried and put in several places. One window per file; one sound at a time over all of them. It plays on the shared output.
/// </summary>
public sealed class FilePreviewWindow : Window
{
    private static readonly Dictionary<string, FilePreviewWindow> OpenWindows = new(StringComparer.OrdinalIgnoreCase);
    private static FilePreviewWindow? sounding;

    private readonly PreviewSource source;
    private readonly TakePlayer player;
    private readonly PreviewWave wave = new();
    private readonly Button play = new() { Padding = new Thickness(14, 3, 14, 3), MinWidth = 82 };
    private readonly TextBlock time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), FontFamily = new FontFamily("Consolas") };
    private readonly CheckBox repeat = new() { Content = "Repeat", VerticalAlignment = VerticalAlignment.Center };
    private readonly Controls.PathTextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Action? beforePlay;
    private readonly CancellationTokenSource reading = new();
    private readonly RadioButton onlyJoin = new() { Content = "Only the join", Margin = new Thickness(0, 0, 10, 0), IsChecked = false };
    private readonly RadioButton withAround = new() { Content = "With the sound around it", Margin = new Thickness(0, 0, 14, 0) };
    private readonly TextBlock joinText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private Func<NAudio.Wave.WaveStream> openNow;
    private int join;

    private FilePreviewWindow(PreviewSource source, Action? beforePlay)
    {
        this.source = source;
        this.beforePlay = beforePlay;
        openNow = source.Open;
        player = new TakePlayer("preview " + source.Title);
        string name = source.Title;
        // path-ok: the name of the file only
        Title = (source.FilePath is null ? "Listen: " : "Preview: ") + name;
        repeat.IsChecked = source.Repeat;
        status.Text = source.Note;
        Width = 520;
        Height = 236;
        MinWidth = 360;
        MinHeight = 200;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, "Preview of " + name);

        wave.Height = 96;
        wave.ToolTip = "Click to play from there";
        wave.SeekRequested += part => PlayFrom(part);
        System.Windows.Automation.AutomationProperties.SetName(wave, "Waveform of " + name);
        play.Click += (_, _) => Toggle();
        System.Windows.Automation.AutomationProperties.SetName(play, "Play or stop " + name);
        repeat.Checked += (_, _) => ApplyRepeat();
        repeat.Unchecked += (_, _) => ApplyRepeat();

        Button pathButton = new()
        {
            Content = source.ShownPath,
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(8, 0, 0, 0),
            ToolTip = "Click to copy the path in the project",
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        pathButton.SetResourceReference(ForegroundProperty, "Muted");
        pathButton.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(source.ShownPath ?? string.Empty);
                status.Text = "Copied the path.";
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                status.Text = "The clipboard is busy; try again.";
            }
        };
        System.Windows.Automation.AutomationProperties.SetName(pathButton, "Copy the path " + source.ShownPath);
        Border chip = new()
        {
            Child = new TextBlock { Text = "⠿ " + name, Margin = new Thickness(8, 2, 8, 2) },
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.SizeAll,
            ToolTip = "Drag this onto the board or a file field, like a file of the project tree",
        };
        chip.SetResourceReference(Border.BorderBrushProperty, "Line");
        chip.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragDrop.DoDragDrop(chip, new DataObject(DataFormats.FileDrop, new[] { source.FilePath ?? string.Empty }), DragDropEffects.Copy);
        };
        System.Windows.Automation.AutomationProperties.SetName(chip, "Drag " + name);

        DockPanel controls = new() { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        controls.Children.Add(play);
        controls.Children.Add(time);
        controls.Children.Add(repeat);
        DockPanel file = new() { Margin = new Thickness(0, 8, 0, 0) };
        file.Children.Add(chip);
        file.Children.Add(pathButton);
        StackPanel root = new() { Margin = new Thickness(12) };
        root.Children.Add(wave);
        root.Children.Add(controls);
        if (source.Seams is { } seams) root.Children.Add(SeamRow(seams));   // J3.1: the joins of a loop, one at a time, alone or with the sound around
        if (source.FilePath is not null) root.Children.Add(file);   // a port of a block is no file: nothing to drag or copy
        root.Children.Add(status);
        Content = root;

        tick.Tick += (_, _) => ShowPlace();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Space && e.OriginalSource is not ButtonBase) { Toggle(); e.Handled = true; }
        };
        Closed += (_, _) =>
        {
            reading.Cancel();
            tick.Stop();
            player.Dispose();
            OpenWindows.Remove(source.Key);
            if (ReferenceEquals(sounding, this)) sounding = null;
        };
        ShowPlace();
    }

    /// <summary>Gets whether this window's sound plays.</summary>
    public bool IsPlaying => player.Playing;

    /// <summary>Opens (or brings forward) the preview of a sound file and plays it.</summary>
    /// <param name="owner">The main window.</param>
    /// <param name="fullPath">The file, already checked to be inside the project.</param>
    /// <param name="shownPath">The path in the project, as shown and copied.</param>
    /// <param name="beforePlay">Stops the other playback of the Studio before this one plays (one sound at a time).</param>
    /// <param name="autoPlay">Whether it starts playing.</param>
    /// <returns>The window.</returns>
    public static FilePreviewWindow Open(Window owner, string fullPath, string shownPath, Action? beforePlay, bool autoPlay = true) =>
        Open(owner, new PreviewSource(fullPath, Path.GetFileName(fullPath), () => SoundFiles.Open(fullPath), fullPath, shownPath), beforePlay, autoPlay);

    /// <summary>Opens (or brings forward) the preview of any sound (a port of a block, J3) and plays it.</summary>
    /// <param name="owner">The main window.</param>
    /// <param name="source">What to play and how it is named.</param>
    /// <param name="beforePlay">Stops the other playback of the Studio before this one plays.</param>
    /// <param name="autoPlay">Whether it starts playing.</param>
    /// <returns>The window.</returns>
    public static FilePreviewWindow Open(Window owner, PreviewSource source, Action? beforePlay, bool autoPlay = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (OpenWindows.TryGetValue(source.Key, out FilePreviewWindow? known))
        {
            known.Activate();
            if (autoPlay && !known.IsPlaying) known.PlayFrom(null);
            return known;
        }

        FilePreviewWindow made = new(source, beforePlay) { Owner = owner };
        if (OpenWindows.Count > 0)
        {
            made.WindowStartupLocation = WindowStartupLocation.Manual;   // the next ones a little lower, like the web
            made.Left = owner.Left + ((owner.ActualWidth - made.Width) / 2) + (OpenWindows.Count * 28);
            made.Top = owner.Top + (owner.ActualHeight / 2) - 150 + (OpenWindows.Count * 28);
        }

        OpenWindows[source.Key] = made;
        made.Show();
        _ = made.LoadAsync(autoPlay);
        return made;
    }

    /// <summary>Stops every preview (the song starts, or the project closes).</summary>
    public static void StopAll()
    {
        foreach (FilePreviewWindow w in OpenWindows.Values.ToArray()) w.Stop();
    }

    /// <summary>Closes every preview (the project closes).</summary>
    public static void CloseAll()
    {
        foreach (FilePreviewWindow w in OpenWindows.Values.ToArray()) w.Close();
    }

    private async Task LoadAsync(bool autoPlay)
    {
        CancellationToken token = reading.Token;
        try
        {
            WavePeaks peaks = await Task.Run(
                () =>
                {
                    using NAudio.Wave.WaveStream sound = openNow();
                    return SoundFiles.Peaks(sound, 460, token);
                },
                token);
            if (token.IsCancellationRequested) return;
            wave.Peaks = peaks;
            ShowPlace();
            if (autoPlay) PlayFrom(null);
        }
        catch (OperationCanceledException)
        {
            // the window closed while it read
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            status.Text = ex.Message;
            play.IsEnabled = false;
        }
    }

    // the row of the joins: only the join or with the sound around it, and the step from join to join (the web's port preview)
    private StackPanel SeamRow(Ample.Serendipity.Playback.SeamPreview seams)
    {
        withAround.IsEnabled = seams.HasAround;
        (seams.HasAround ? withAround : onlyJoin).IsChecked = true;
        Button previous = new() { Content = "◀", Padding = new Thickness(8, 1, 8, 1), ToolTip = "The join before" };
        Button next = new() { Content = "▶", Padding = new Thickness(8, 1, 8, 1), ToolTip = "The next join" };
        System.Windows.Automation.AutomationProperties.SetName(previous, "Previous join");
        System.Windows.Automation.AutomationProperties.SetName(next, "Next join");
        void Show() => joinText.Text = seams.Windows.Count == 0 ? "no join found: the whole region" : $"join {join + 1} of {seams.Windows.Count}";
        void Reload()
        {
            bool around = withAround.IsChecked == true;
            int at = join;
            openNow = () => seams.Open(at, around);
            bool was = player.Playing;
            player.Stop();
            wave.Peaks = null;
            Show();
            _ = LoadAsync(was);
        }

        onlyJoin.Checked += (_, _) => Reload();
        withAround.Checked += (_, _) => Reload();
        previous.Click += (_, _) => { join = Math.Max(0, join - 1); Reload(); };
        next.Click += (_, _) => { join = Math.Min(Math.Max(0, seams.Windows.Count - 1), join + 1); Reload(); };
        openNow = () => seams.Open(join, seams.HasAround);
        Show();
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        row.Children.Add(onlyJoin);
        row.Children.Add(withAround);
        row.Children.Add(previous);
        row.Children.Add(joinText);
        row.Children.Add(next);
        return row;
    }

    private void Toggle()
    {
        if (player.Playing) Stop();
        else PlayFrom(null);
    }

    private void PlayFrom(double? part)
    {
        if (wave.Peaks is null) return;
        if (sounding is { } other && !ReferenceEquals(other, this)) other.Stop();
        beforePlay?.Invoke();
        try
        {
            if (!player.Loaded) player.Play(openNow(), TimeSpan.Zero);
            ApplyRepeat();
            if (part is { } p) player.Position = TimeSpan.FromSeconds(player.Length.TotalSeconds * Math.Clamp(p, 0, 1));
            else if (player.Finished || player.Position >= player.Length) player.Position = TimeSpan.Zero;
            player.Resume();
            sounding = this;
            status.Text = source.Note;
            tick.Start();
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException)
        {
            status.Text = ex.Message;
        }

        ShowPlace();
    }

    private void Stop()
    {
        player.Pause();
        player.Position = TimeSpan.Zero;
        tick.Stop();
        ShowPlace();
    }

    private void ApplyRepeat()
    {
        TimeSpan end = source.LoopSeconds is > 0 and double limit && player.Length.TotalSeconds > limit ? TimeSpan.FromSeconds(limit) : player.Length;
        player.SetLoop(repeat.IsChecked == true && end > TimeSpan.Zero ? (TimeSpan.Zero, end) : null);
    }

    private void ShowPlace()
    {
        bool playing = player.Playing;
        play.Content = playing ? "■ Stop" : "▶ Play";
        double length = player.Loaded ? player.Length.TotalSeconds : wave.Peaks?.Seconds ?? 0;
        double at = player.Loaded ? player.Position.TotalSeconds : 0;
        time.Text = Clock(at) + " / " + Clock(length);
        wave.SetPlayhead(length > 0 && (playing || at > 0) ? at / length : null);
        if (!playing && player.Finished)
        {
            tick.Stop();
            play.Content = "▶ Play";
        }
    }

    /// <summary>A time as m:ss.s, twin of <c>clockText</c> in <c>web/lib/display-text.mjs</c>.</summary>
    /// <param name="seconds">The time.</param>
    /// <returns>The text.</returns>
    public static string Clock(double seconds)
    {
        double tenths = WebRounding.HalfUp(Math.Max(0, seconds) * 10), minutes = Math.Floor(tenths / 600);   // rounded first: 59.96 s is 1:00.0, never 0:60.0
        return minutes.ToString(CultureInfo.InvariantCulture) + ":" + ((tenths - (minutes * 600)) / 10).ToString("00.0", CultureInfo.InvariantCulture);
    }

    /// <summary>The waveform with the playhead and the part that has played; a click asks to play from there.</summary>
    internal sealed class PreviewWave : FrameworkElement
    {
        private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
        private static readonly Brush Wave = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x56, 0xA0, 0xF0)));
        private static readonly Brush Played = Frozen(new SolidColorBrush(StudioTheme.Argb(0x2E, 0x56, 0xA0, 0xF0)));
        private static readonly Pen Head = FrozenPen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 1.5));
        private double? head;

        public event Action<double>? SeekRequested;

        private WavePeaks? peaks;

        public WavePeaks? Peaks
        {
            get => peaks;
            set
            {
                peaks = value;
                InvalidateVisual();
            }
        }

        public void SetPlayhead(double? part)
        {
            if (head == part) return;
            head = part;
            InvalidateVisual();   // only while it plays: the timer runs only then
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (ActualWidth > 0) SeekRequested?.Invoke(e.GetPosition(this).X / ActualWidth);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, mid = h / 2;
            dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
            if (Peaks is { } p && p.Columns > 0)
            {
                StreamGeometry g = new();
                using (StreamGeometryContext c = g.Open())
                {
                    for (int x = 0; x < (int)w; x++)
                    {
                        int col = (int)((long)x * p.Columns / Math.Max(1, (int)w));
                        double top = mid - (p.Max[col] * mid), bottom = mid - (p.Min[col] * mid);
                        if (bottom - top < 1) bottom = top + 1;
                        c.BeginFigure(new Point(x, top), true, true);
                        c.LineTo(new Point(x + 1, top), false, false);
                        c.LineTo(new Point(x + 1, bottom), false, false);
                        c.LineTo(new Point(x, bottom), false, false);
                    }
                }

                g.Freeze();
                dc.DrawGeometry(Wave, null, g);
            }

            if (head is { } at)
            {
                double x = at * w;
                dc.DrawRectangle(Played, null, new Rect(0, 0, Math.Max(0, x), h));
                dc.DrawLine(Head, new Point(x, 0), new Point(x, h));
            }
        }

        private static Brush Frozen(Brush b)
        {
            b.Freeze();
            return b;
        }

        private static Pen FrozenPen(Pen p)
        {
            p.Freeze();
            return p;
        }
    }
}

/// <summary>What a preview window plays: a sound file of the project (with its path, to copy and to drag) or one port of a block (J3).</summary>
/// <param name="Key">One window per key (the full path, or the block and its port).</param>
/// <param name="Title">The name shown.</param>
/// <param name="Open">Opens the sound (off the UI thread too); the caller of it owns the stream.</param>
/// <param name="FilePath">The full path of a file, or null for a port.</param>
/// <param name="ShownPath">The path in the project, or null.</param>
/// <param name="Repeat">Whether Repeat starts on.</param>
/// <param name="LoopSeconds">The most that repeats (the first 20 seconds of a port, like the web), or null for all of it.</param>
/// <param name="Note">A line under the player.</param>
public sealed record PreviewSource(string Key, string Title, Func<NAudio.Wave.WaveStream> Open, string? FilePath = null, string? ShownPath = null,
    bool Repeat = false, double? LoopSeconds = null, string Note = "", Ample.Serendipity.Playback.SeamPreview? Seams = null);
