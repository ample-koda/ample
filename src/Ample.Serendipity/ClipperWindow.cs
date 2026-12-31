using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>The part of a sound chosen in the clipper (seconds) and the view of the file, twin of <c>web/lib/clip-range.mjs</c> (I7).</summary>
public sealed class ClipRegion
{
    /// <summary>The shortest part, in seconds.</summary>
    public const double MinPart = 0.02;

    /// <summary>Initializes a new instance of the <see cref="ClipRegion"/> class.</summary>
    /// <param name="total">The length of the sound.</param>
    /// <param name="start">The start as written (seconds, empty or 0: the beginning).</param>
    /// <param name="end">The end as written (empty or 0: the end of the file).</param>
    public ClipRegion(double total, string? start, string? end)
    {
        Total = Math.Max(MinPart, total);
        double s = Math.Min(Total, Seconds(start)), e = Seconds(end) > 0 ? Math.Min(Total, Seconds(end)) : Total;
        if (e <= s)
        {
            s = 0;
            e = Total;
        }

        Start = s;
        End = e;
        ViewEnd = Total;
    }

    /// <summary>Gets the length of the sound.</summary>
    public double Total { get; }

    /// <summary>Gets or sets the start of the part.</summary>
    public double Start { get; set; }

    /// <summary>Gets or sets the end of the part.</summary>
    public double End { get; set; }

    /// <summary>Gets the start of the view.</summary>
    public double ViewStart { get; private set; }

    /// <summary>Gets the end of the view.</summary>
    public double ViewEnd { get; private set; }

    /// <summary>Gets a value indicating whether the part is the whole file.</summary>
    public bool Whole => Start <= 0.005 && End >= Total - 0.005;

    /// <summary>A number of seconds as written ("1.5s", "1.5"); 0 when it is no number.</summary>
    /// <param name="text">The text.</param>
    public static double Seconds(string? text)
    {
        string t = new([.. (text ?? string.Empty).Where(c => char.IsAsciiDigit(c) || c == '.')]);
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : 0;
    }

    /// <summary>The time at a part (0 to 1) of the view.</summary>
    /// <param name="part">The part.</param>
    public double TimeAt(double part) => ViewStart + (part * (ViewEnd - ViewStart));

    /// <summary>The part (0 to 1) of the view at a time.</summary>
    /// <param name="time">The time.</param>
    public double PartOf(double time) => (time - ViewStart) / Math.Max(1e-9, ViewEnd - ViewStart);

    /// <summary>Moves the start (never past the end).</summary>
    /// <param name="time">The time.</param>
    public void SetStart(double time) => Start = Math.Clamp(time, 0, Math.Max(0, End - MinPart));

    /// <summary>Moves the end (never before the start).</summary>
    /// <param name="time">The time.</param>
    public void SetEnd(double time) => End = Math.Clamp(time, Math.Min(Total, Start + MinPart), Total);

    /// <summary>A part dragged from an anchor to a time (either way), at least <see cref="MinPart"/> long.</summary>
    /// <param name="anchor">Where the drag began.</param>
    /// <param name="here">Where it is.</param>
    public void Span(double anchor, double here)
    {
        double a = Math.Clamp(anchor, 0, Total), b = Math.Clamp(here, 0, Total);
        Start = Math.Min(Math.Min(a, b), Total - MinPart);   // a click at the very end still has a part to play
        End = Math.Min(Total, Math.Max(Math.Max(a, b), Start + MinPart));
    }

    /// <summary>Zooms the view around a time (factor below 1 zooms in), at least 50 ms and at most the file.</summary>
    /// <param name="focus">The time that stays.</param>
    /// <param name="factor">The factor.</param>
    public void Zoom(double focus, double factor)
    {
        double span = ViewEnd - ViewStart, next = Math.Clamp(span * factor, Math.Min(0.05, Total), Total);
        ViewStart = Math.Clamp(focus - ((focus - ViewStart) * (next / span)), 0, Total - next);
        ViewEnd = ViewStart + next;
    }

    /// <summary>Moves the view along the file by a part of its width.</summary>
    /// <param name="part">The part (negative: back).</param>
    public void Pan(double part)
    {
        double span = ViewEnd - ViewStart;
        ViewStart = Math.Clamp(ViewStart + (part * span), 0, Total - span);
        ViewEnd = ViewStart + span;
    }

    /// <summary>Shows just the part, with a tenth of it around it.</summary>
    public void ZoomToPart()
    {
        double pad = (End - Start) * 0.1;
        ViewStart = Math.Clamp(Start - pad, 0, Total);
        ViewEnd = Math.Clamp(End + pad, Math.Min(Total, ViewStart + 0.05), Total);
    }

    /// <summary>Shows the whole file.</summary>
    public void ShowAll()
    {
        ViewStart = 0;
        ViewEnd = Total;
    }
}

/// <summary>
/// The clipper of an import-audio block (plan/native-studio-gaps.md I7, the web's <c>web/app/clipper.js</c>): the waveform of the file, a drag to choose a part, the start
/// and end handles, the wheel zooms (Shift moves along), Whole file, Zoom to part, Show all, a preview of just the part (once or repeated) and "Use this part".
/// </summary>
public sealed class ClipperWindow : Window
{
    private const double W = 720, H = 120, Grab = 8;
    private readonly float[] mono;
    private readonly int rate;
    private readonly ClipRegion region;
    private readonly TextBox startBox = new() { Width = 70 };
    private readonly TextBox endBox = new() { Width = 70 };
    private readonly Controls.PathTextBlock info = new() { Opacity = 0.85, Margin = new Thickness(0, 4, 0, 4) };
    private readonly CheckBox repeat = new() { Content = "repeat", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    private readonly TakePlayer player = new("clipper");
    private readonly string fullPath;
    private readonly WaveCanvas canvas;
    private Stream? sound;

    private ClipperWindow(string label, string fullPath, float[] mono, int rate, ClipRegion region)
    {
        this.fullPath = fullPath;
        this.mono = mono;
        this.rate = rate;
        this.region = region;
        Title = "Choose the part to use";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        canvas = new WaveCanvas(this);
        AutomationProperties.SetName(startBox, "Start in seconds");
        AutomationProperties.SetName(endBox, "End in seconds");
        startBox.LostKeyboardFocus += (_, _) => { region.SetStart(ClipRegion.Seconds(startBox.Text)); Sync(); };
        endBox.LostKeyboardFocus += (_, _) => { region.SetEnd(ClipRegion.Seconds(endBox.Text)); Sync(); };
        StackPanel root = new() { Margin = new Thickness(14) };
        root.Children.Add(new TextBlock { Text = label, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 6) });
        root.Children.Add(canvas);
        WrapPanel fields = new() { Margin = new Thickness(0, 6, 0, 0) };
        fields.Children.Add(new TextBlock { Text = "Start ", VerticalAlignment = VerticalAlignment.Center });
        fields.Children.Add(startBox);
        fields.Children.Add(new TextBlock { Text = " s   End ", VerticalAlignment = VerticalAlignment.Center });
        fields.Children.Add(endBox);
        fields.Children.Add(new TextBlock { Text = " s ", VerticalAlignment = VerticalAlignment.Center });
        fields.Children.Add(Act("Whole file", () => { region.Start = 0; region.End = region.Total; Sync(); }));
        fields.Children.Add(Act("Zoom to part", () => { region.ZoomToPart(); Sync(); }));
        fields.Children.Add(Act("Show all", () => { region.ShowAll(); Sync(); }));
        root.Children.Add(fields);
        root.Children.Add(info);
        WrapPanel bottom = new();
        bottom.Children.Add(Act("▶ Preview part", Preview));
        bottom.Children.Add(repeat);
        root.Children.Add(bottom);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(Act("Cancel", Close));
        Button use = Act("Use this part", () => { Chosen = true; Close(); });
        use.IsDefault = true;
        buttons.Children.Add(use);
        root.Children.Add(buttons);
        Content = root;
        Closed += (_, _) =>
        {
            player.Stop();
            player.Dispose();
            sound?.Dispose();
        };
        Sync();
    }

    /// <summary>Gets a value indicating whether the part was applied.</summary>
    public bool Chosen { get; private set; }

    /// <summary>Gets the part.</summary>
    public ClipRegion Region => region;

    /// <summary>Opens the clipper on a project audio file; null when it cannot be read or was cancelled.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="label">What the sound is (its path).</param>
    /// <param name="fullPath">The file (inside the project).</param>
    /// <param name="start">The start as written.</param>
    /// <param name="end">The end as written.</param>
    /// <param name="say">Tells why it cannot open.</param>
    public static ClipRegion? Ask(Window? owner, string label, string fullPath, string? start, string? end, Action<string> say)
    {
        ArgumentNullException.ThrowIfNull(say);
        float[] mono;
        int rate;
        try
        {
            using NAudio.Wave.AudioFileReader reader = new(fullPath);
            rate = reader.WaveFormat.SampleRate;
            int channels = Math.Max(1, reader.WaveFormat.Channels);
            long cap = (long)rate * 60 * 20;   // twenty minutes at most
            List<float> data = [];
            float[] buffer = new float[rate * channels];
            int got;
            while ((got = reader.Read(buffer, 0, buffer.Length)) > 0 && data.Count < cap)
            {
                for (int i = 0; i + channels <= got; i += channels)
                {
                    float sum = 0;
                    for (int c = 0; c < channels; c++) sum += buffer[i + c];
                    data.Add(sum / channels);
                }
            }

            mono = [.. data];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException or ArgumentException
            or System.Runtime.InteropServices.COMException)
        {
            say("The sound cannot be read: " + ex.Message);
            return null;
        }

        if (mono.Length == 0 || rate <= 0)
        {
            say("The sound is empty.");
            return null;
        }

        ClipperWindow window = new(label, fullPath, mono, rate, new ClipRegion(mono.Length / (double)rate, start, end)) { Owner = owner };
        window.ShowDialog();
        return window.Chosen ? window.Region : null;
    }

    private void Sync()
    {
        startBox.Text = region.Start.ToString("0.00", CultureInfo.InvariantCulture);
        endBox.Text = region.End.ToString("0.00", CultureInfo.InvariantCulture);
        string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        info.Text = $"{F(region.Start)} s to {F(region.End)} s · {F(region.End - region.Start)} s of {F(region.Total)} s · showing {F(region.ViewStart)} to {F(region.ViewEnd)} s";
        AutomationProperties.SetItemStatus(canvas, $"{F(region.Start)} to {F(region.End)}");
        canvas.InvalidateVisual();
        if (player.Loaded) player.SetLoop(repeat.IsChecked == true ? (TimeSpan.FromSeconds(region.Start), TimeSpan.FromSeconds(region.End)) : null);
    }

    // the part on the window's player, repeated on the audio clock when repeat is on
    private void Preview()
    {
        if (player.Playing)
        {
            player.Stop();
            return;
        }

        try
        {
            player.Stop();
            sound?.Dispose();
            NAudio.Wave.WaveStream stream = new NAudio.Wave.AudioFileReader(fullPath);
            sound = stream;
            player.Play(stream, TimeSpan.FromSeconds(region.Start));
            // repeat: the part loops on the audio clock; without it the sound plays on from the start of the part (the player has no stop point)
            player.SetLoop(repeat.IsChecked == true ? (TimeSpan.FromSeconds(region.Start), TimeSpan.FromSeconds(region.End)) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException or ArgumentException)
        {
            info.Text = "The part cannot be played: " + ex.Message;
        }
    }

    private static Button Act(string text, Action run)
    {
        Button button = new() { Content = text, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => run();
        return button;
    }

    // the waveform with the part, its handles and the drags
    private sealed class WaveCanvas : FrameworkElement
    {
        private readonly ClipperWindow owner;
        private string? grabbed;
        private double anchor;
        private bool dragging;

        public WaveCanvas(ClipperWindow owner)
        {
            this.owner = owner;
            Width = W;
            Height = H;
            Cursor = Cursors.Cross;
            AutomationProperties.SetName(this, "The sound and the chosen part");
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            ClipRegion r = owner.region;
            double px = e.GetPosition(this).X;
            grabbed = Math.Abs(px - (r.PartOf(r.Start) * W)) <= Grab ? "start" : Math.Abs(px - (r.PartOf(r.End) * W)) <= Grab ? "end" : null;
            anchor = Math.Clamp(r.TimeAt(px / W), 0, r.Total);
            if (grabbed is null) r.Span(anchor, anchor);
            dragging = CaptureMouse();
            owner.Sync();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            ClipRegion r = owner.region;
            double px = e.GetPosition(this).X;
            if (!dragging)
            {
                bool near = Math.Abs(px - (r.PartOf(r.Start) * W)) <= Grab || Math.Abs(px - (r.PartOf(r.End) * W)) <= Grab;
                Cursor = near ? Cursors.SizeWE : Cursors.Cross;
                return;
            }

            double here = Math.Clamp(r.TimeAt(px / W), 0, r.Total);
            if (grabbed == "start") r.SetStart(here);
            else if (grabbed == "end") r.SetEnd(here);
            else r.Span(anchor, here);
            owner.Sync();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            dragging = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            ClipRegion r = owner.region;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) r.Pan(-e.Delta / 1200.0);
            else r.Zoom(r.TimeAt(e.GetPosition(this).X / W), e.Delta > 0 ? 0.8 : 1.25);
            owner.Sync();
            e.Handled = true;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            ClipRegion r = owner.region;
            drawingContext.DrawRectangle(EffectPlot.Paint(0x1E, 0x1E, 0x22), null, new Rect(0, 0, W, H));
            double x0 = r.PartOf(r.Start) * W, x1 = r.PartOf(r.End) * W;
            drawingContext.DrawRectangle(EffectPlot.Paint(0x56, 0xA0, 0xF0, 0x2E), null, new Rect(x0, 0, Math.Max(1, x1 - x0), H));
            double perColumn = (r.ViewEnd - r.ViewStart) * owner.rate / W, mid = H / 2;
            Brush wave = EffectPlot.Paint(0x56, 0xA0, 0xF0);
            for (int column = 0; column < (int)W; column++)
            {
                long from = (long)Math.Floor((r.ViewStart * owner.rate) + (column * perColumn));
                long to = Math.Min(owner.mono.Length, Math.Max(from + 1, (long)Math.Floor(from + perColumn)));
                float lo = 0, hi = 0;
                long stride = Math.Max(1, (to - from) / 64);
                for (long i = Math.Max(0, from); i < to; i += stride)
                {
                    float v = owner.mono[i];
                    if (v < lo) lo = v;
                    if (v > hi) hi = v;
                }

                drawingContext.DrawRectangle(wave, null, new Rect(column, mid + (lo * mid), 1, Math.Max(1, (hi - lo) * mid)));
            }

            Brush grip = EffectPlot.Paint(0xE8, 0xC3, 0x5B);
            drawingContext.DrawRectangle(grip, null, new Rect(x0 - 1, 0, 3, H));
            drawingContext.DrawRectangle(grip, null, new Rect(x1 - 2, 0, 3, H));
            drawingContext.DrawRectangle(grip, null, new Rect(x0 - 1, 0, 9, 10));
            drawingContext.DrawRectangle(grip, null, new Rect(x1 - 8, H - 10, 9, 10));
        }
    }
}
