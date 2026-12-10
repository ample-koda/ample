using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The review of a long take (web jam-take-review.js): the notes on a strip of bars, drag over it (or type two bar numbers) to choose the bars to keep, listen to the
/// choice, then keep it or throw the take away. It only shows the take and returns the choice; the caller writes it.
/// </summary>
public sealed class TakeReviewWindow : Window
{
    private readonly IReadOnlyList<ToolNote> take;
    private readonly double beatsPerBar;
    private readonly double tempo;
    private readonly Action<int> sound;
    private readonly int bars;
    private readonly TakeStrip strip;
    private readonly TextBlock info = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox fromBox = new() { Width = 46, Margin = new Thickness(4, 0, 4, 0) };
    private readonly TextBox toBox = new() { Width = 46, Margin = new Thickness(4, 0, 8, 0) };
    private readonly Button play = new() { Content = "▶ Preview", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
    private DispatcherTimer? previewTimer;
    private (int From, int To) range;   // 1 based, both ends inside
    private (IReadOnlyList<ToolNote> Notes, int Bars)? kept;

    private TakeReviewWindow(string title, IReadOnlyList<ToolNote> take, double beatsPerBar, double tempo, Action<int> sound, string keepLabel)
    {
        this.take = take;
        this.beatsPerBar = beatsPerBar;
        this.tempo = tempo > 0 ? tempo : 120;
        this.sound = sound;
        bars = TakeReview.Bars(take, beatsPerBar);
        range = (1, bars);
        Title = title;
        Width = 760;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        info.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        strip = new TakeStrip(this) { Height = 90 };
        System.Windows.Automation.AutomationProperties.SetName(strip, "The take: drag over the bars to keep, or click one bar. Use the bar fields for the keyboard");
        System.Windows.Automation.AutomationProperties.SetName(fromBox, "First bar to keep");
        System.Windows.Automation.AutomationProperties.SetName(toBox, "Last bar to keep");
        Button whole = new() { Content = "Whole take", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 10, 0), ToolTip = "Choose all of it" };
        Button keep = new() { Content = keepLabel, IsDefault = true, Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 6, 0) };
        Button discard = new() { Content = "Discard", IsCancel = true, Padding = new Thickness(10, 2, 10, 2), ToolTip = "Throw the take away" };
        play.ToolTip = "Listen to the bars that are chosen";
        play.Click += (_, _) => TogglePreview();
        whole.Click += (_, _) => Choose(1, bars);
        keep.Click += (_, _) =>
        {
            StopPreview();
            kept = TakeReview.Select(take, range.From - 1, range.To, beatsPerBar);
            DialogResult = true;
        };
        fromBox.LostKeyboardFocus += (_, _) => Typed(true);
        toBox.LostKeyboardFocus += (_, _) => Typed(false);
        fromBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Typed(true); e.Handled = true; } };
        toBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Typed(false); e.Handled = true; } };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(play);
        buttons.Children.Add(whole);
        buttons.Children.Add(new TextBlock { Text = "Bars", VerticalAlignment = VerticalAlignment.Center });
        buttons.Children.Add(fromBox);
        buttons.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center });
        buttons.Children.Add(toBox);
        buttons.Children.Add(keep);
        buttons.Children.Add(discard);
        StackPanel root = new() { Margin = new Thickness(12) };
        root.Children.Add(info);
        root.Children.Add(strip);
        root.Children.Add(buttons);
        Content = root;
        Closed += (_, _) => StopPreview();
        Describe();
    }

    /// <summary>Shows the review of a take and waits for the choice.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="take">The notes of the take, in beats.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="tempo">The tempo of the preview.</param>
    /// <param name="sound">Sounds one pitch (the preview).</param>
    /// <param name="keepLabel">The text of the button that keeps the choice.</param>
    /// <returns>The chosen notes (moved to the start) and their bars, or null when the take was thrown away.</returns>
    public static (IReadOnlyList<ToolNote> Notes, int Bars)? Ask(Window? owner, string title, IReadOnlyList<ToolNote> take, double beatsPerBar, double tempo, Action<int> sound,
        string keepLabel = "Keep")
    {
        TakeReviewWindow window = new(title, take, beatsPerBar, tempo, sound, keepLabel) { Owner = owner };
        return window.ShowDialog() == true ? window.kept : null;
    }

    /// <summary>Shows the review without waiting (the --shot pictures); the caller closes it.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="take">The notes of the take, in beats.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="from">The first chosen bar (1 based).</param>
    /// <param name="to">The last chosen bar.</param>
    /// <returns>The window.</returns>
    internal static Window ShowForShot(Window owner, string title, IReadOnlyList<ToolNote> take, double beatsPerBar, int from, int to)
    {
        TakeReviewWindow window = new(title, take, beatsPerBar, 120, _ => { }, "Make a clip") { Owner = owner };
        window.Choose(from, to);
        window.Show();
        return window;
    }

    private void Typed(bool first)
    {
        StopPreview();
        (int from, int to) = TakeReview.EditRange(first, (first ? fromBox : toBox).Text, range, bars);
        Choose(from, to);   // also writes both fields again, so a bad entry snaps back
    }

    private void Choose(int from, int to)
    {
        range = (from, to);
        Describe();
        strip.InvalidateVisual();
    }

    private void Describe()
    {
        int chosen = TakeReview.Select(take, range.From - 1, range.To, beatsPerBar).Notes.Count;
        info.Text = string.Create(CultureInfo.InvariantCulture,
            $"{take.Count} notes over {bars} bar{(bars == 1 ? string.Empty : "s")}. Chosen: bar{(range.To > range.From ? "s" : string.Empty)} {range.From}–{range.To} ({chosen} notes).");
        fromBox.Text = range.From.ToString(CultureInfo.InvariantCulture);
        toBox.Text = range.To.ToString(CultureInfo.InvariantCulture);
    }

    // the preview sounds each chosen note at its time on the song's tempo; the newest press of the button wins
    private void TogglePreview()
    {
        if (previewTimer is not null) { StopPreview(); return; }
        IReadOnlyList<ToolNote> notes = [.. TakeReview.Select(take, range.From - 1, range.To, beatsPerBar).Notes.OrderBy(n => n.Start)];
        if (notes.Count == 0) return;
        double secondsPerBeat = 60 / tempo;
        Stopwatch clock = Stopwatch.StartNew();
        int next = 0;
        previewTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(15) };
        previewTimer.Tick += (_, _) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            while (next < notes.Count && notes[next].Start * secondsPerBeat <= now) sound(notes[next++].Pitch);
            if (next >= notes.Count) StopPreview();
        };
        play.Content = "■ Stop";
        previewTimer.Start();
    }

    private void StopPreview()
    {
        previewTimer?.Stop();
        previewTimer = null;
        play.Content = "▶ Preview";
    }

    // the strip: the bars, the chosen range, and every note as a short bar at its pitch
    private sealed class TakeStrip(TakeReviewWindow owner) : FrameworkElement
    {
        private static readonly Brush Back = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
        private static readonly Brush Chosen = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Argb(0x2E, 0xFF, 0xFF, 0xFF)));
        private static readonly Brush NoteBrush = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x37, 0x94, 0xFF)));
        private static readonly Pen BarLine = StaticFrozen.Of(new Pen(new SolidColorBrush(StudioTheme.Argb(0x33, 0xFF, 0xFF, 0xFF)), 1));
        private int? dragStart;
        private bool moved;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            int bars = owner.bars;
            dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(Chosen, null, new Rect((owner.range.From - 1) / (double)bars * w, 0, (owner.range.To - owner.range.From + 1) / (double)bars * w, h));
            for (int b = 0; b <= bars; b++) dc.DrawLine(BarLine, new Point(Math.Round(b / (double)bars * w) + 0.5, 0), new Point(Math.Round(b / (double)bars * w) + 0.5, h));
            if (owner.take.Count == 0) return;
            int lo = Math.Min(owner.take.Min(n => n.Pitch), 60) - 1, hi = Math.Max(owner.take.Max(n => n.Pitch), 60) + 1;
            double total = bars * owner.beatsPerBar;
            foreach (ToolNote n in owner.take)
            {
                double y = h - ((n.Pitch - lo) / (double)Math.Max(1, hi - lo) * (h - 10)) - 8;
                dc.DrawRectangle(NoteBrush, null, new Rect(n.Start / total * w, y, Math.Max(2, n.Length / total * w), 5));
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            owner.StopPreview();
            dragStart = TakeReview.BarAt(e.GetPosition(this).X, ActualWidth, owner.bars);
            moved = false;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragStart is not { } start) return;
            int bar = TakeReview.BarAt(e.GetPosition(this).X, ActualWidth, owner.bars);
            moved |= bar != start;
            owner.Choose(Math.Min(start, bar) + 1, Math.Max(start, bar) + 1);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (dragStart is { } start && !moved) owner.Choose(start + 1, start + 1);   // a click chooses that one bar; Whole take is its own button
            dragStart = null;
            ReleaseMouseCapture();
        }
    }
}
