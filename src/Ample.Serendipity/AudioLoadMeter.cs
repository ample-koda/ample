using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>How hot the audio load is: the colour of the meter.</summary>
public enum AudioLoadLevel
{
    /// <summary>Below <see cref="AudioLoadMeter.HighLoad"/>.</summary>
    Normal,

    /// <summary>From <see cref="AudioLoadMeter.HighLoad"/> to <see cref="AudioLoadMeter.OverLoad"/>.</summary>
    High,

    /// <summary>From <see cref="AudioLoadMeter.OverLoad"/> up: the next buffer may come late.</summary>
    Over,
}

/// <summary>
/// A small meter of the audio output for the transport bar: the label "Audio", a recessed track with a segmented fill for the share of each buffer's time the
/// render takes (smoothed), and "23 % · 0" with the dropouts since play started. It reads an <see cref="AudioLoad"/> on its own timer (about 12 times a second)
/// while it is loaded, never per buffer. The raised zone around it belongs to the bar.
/// </summary>
public sealed class AudioLoadMeter : UserControl
{
    /// <summary>The load from which the meter turns warm.</summary>
    public const double HighLoad = 0.7;

    /// <summary>The load from which the meter turns to the error colour.</summary>
    public const double OverLoad = 0.9;

    /// <summary>How long a new dropout keeps its count blinking.</summary>
    public static readonly TimeSpan FlashTime = TimeSpan.FromSeconds(1.5);

    private const double Smoothing = 0.3;   // the share of a new reading in the shown load (12 readings a second: about half a second to settle)

    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly LedStrip leds = new() { Height = 6 };
    private readonly Run percent = new();
    private readonly Run drops = new();
    private readonly ProcessUse use = new();
    private AudioLoad? source;
    private string useText = string.Empty;
    private double shown;
    private int shownDrops = -1;
    private int shownPercent = -1;
    private AudioLoadLevel shownLevel = (AudioLoadLevel)(-1);
    private DateTime flashUntil;

    /// <summary>Initializes a new instance of the <see cref="AudioLoadMeter"/> class.</summary>
    public AudioLoadMeter()
    {
        Focusable = false;
        MinWidth = 56;
        TextBlock label = Small("Audio");
        label.SetResourceReference(TextBlock.ForegroundProperty, "BarMuted");
        Border track = new() { BorderThickness = new Thickness(1), Child = leds, SnapsToDevicePixels = true, Margin = new Thickness(0, 1, 0, 1) };
        track.SetResourceReference(Border.BackgroundProperty, "BarLedTrack");
        track.SetResourceReference(Border.BorderBrushProperty, "BarWellBorder");
        TextBlock value = Small(null);
        value.SetResourceReference(TextBlock.ForegroundProperty, "BarText");
        value.Inlines.Add(percent);
        value.Inlines.Add(new Run(" · "));
        value.Inlines.Add(drops);
        Content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, track, value } };
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Off);
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => { if (source is not null) timer.Start(); };
        Unloaded += (_, _) => timer.Stop();
        Show(0, 0);
    }

    /// <summary>Raised when the hint has other numbers.</summary>
    public event Action? HintChanged;

    /// <summary>Gets the load shown now (0 to 1 and more; smoothed).</summary>
    public double ShownLoad => shown;

    /// <summary>Gets the dropouts shown now.</summary>
    public int ShownDropouts => Math.Max(0, shownDrops);

    /// <summary>Gets the short value text under the track, for example "23 % · 0".</summary>
    public string ValueText => percent.Text + " · " + drops.Text;

    /// <summary>Gets the hint of the meter as shown in its tooltip and automation name.</summary>
    public string HintText => Text(shown, ShownDropouts);

    /// <summary>Reads this measure on the meter's timer while the meter is loaded (null: stop reading).</summary>
    /// <param name="load">The measure, normally <c>StudioAudioOutput.Shared.Load</c>.</param>
    public void Attach(AudioLoad? load)
    {
        source = load;
        if (load is null) timer.Stop();
        else if (IsLoaded) timer.Start();
        Show(0, 0);
    }

    /// <summary>The hint text for a load and a dropout count, for example "Audio load 23 % · 0 dropouts".</summary>
    /// <param name="load">The load (0.23 for 23 %).</param>
    /// <param name="dropouts">The dropouts.</param>
    /// <returns>The text.</returns>
    public static string Text(double load, int dropouts) =>
        $"Audio load {Percent(load).ToString(CultureInfo.InvariantCulture)} % · {dropouts.ToString(CultureInfo.InvariantCulture)} {(dropouts == 1 ? "dropout" : "dropouts")}";

    /// <summary>The colour step of a load.</summary>
    /// <param name="load">The load.</param>
    /// <returns>The step.</returns>
    public static AudioLoadLevel Level(double load) => load >= OverLoad ? AudioLoadLevel.Over : load >= HighLoad ? AudioLoadLevel.High : AudioLoadLevel.Normal;

    /// <summary>The whole percent shown for a load (0 to 999).</summary>
    /// <param name="load">The load.</param>
    /// <returns>The percent.</returns>
    public static int Percent(double load) => double.IsFinite(load) ? (int)Math.Clamp(Math.Round(load * 100), 0, 999) : 0;

    /// <summary>The smoothed load after a new reading.</summary>
    /// <param name="shown">The load shown before.</param>
    /// <param name="reading">The new reading.</param>
    /// <returns>The load to show.</returns>
    public static double Smooth(double shown, double reading) => shown + ((reading - shown) * Smoothing);

    /// <summary>Shows a load and a dropout count (what the timer does with each reading; the tests call it directly).</summary>
    /// <param name="load">The load to show (already smoothed).</param>
    /// <param name="dropouts">The dropouts.</param>
    public void Show(double load, int dropouts)
    {
        shown = double.IsFinite(load) ? Math.Max(0, load) : 0;
        int p = Percent(shown);
        AudioLoadLevel level = Level(shown);
        if (p != shownPercent)
        {
            shownPercent = p;
            percent.Text = p.ToString(CultureInfo.InvariantCulture) + " %";
            leds.Fill = Math.Min(1, shown);
        }

        if (level != shownLevel)
        {
            shownLevel = level;
            leds.SetResourceReference(LedStrip.LedBrushProperty, level switch { AudioLoadLevel.Over => "Error", AudioLoadLevel.High => "Warning", _ => "BarLed" });
        }

        DateTime now = DateTime.UtcNow;
        if (dropouts > shownDrops && shownDrops >= 0 && dropouts > 0) flashUntil = now + FlashTime;
        if (dropouts != shownDrops)
        {
            shownDrops = dropouts;
            drops.Text = dropouts.ToString(CultureInfo.InvariantCulture);
            if (dropouts > 0) drops.SetResourceReference(TextElement.ForegroundProperty, "Error");
            else drops.ClearValue(TextElement.ForegroundProperty);
        }

        drops.FontWeight = now < flashUntil && (now.Millisecond / 250 % 2 == 0) ? FontWeights.Bold : FontWeights.Normal;
        string hint = Text(shown, dropouts);
        if (!string.Equals(ToolTip as string, hint, StringComparison.Ordinal))
        {
            ToolTip = hint;
            AutomationProperties.SetName(this, hint);
        }

        string both = useText.Length == 0 ? hint : hint + "\n" + useText;
        if (Hint.GetText(this) == both) return;
        Hint.SetText(this, both);
        HintChanged?.Invoke();
    }

    /// <summary>Shows what the Studio uses of the computer, and how busy that is, on the second line of the hint.</summary>
    /// <param name="bytes">The memory.</param>
    /// <param name="cpu">The part of all processors, from 0 to 1.</param>
    /// <param name="all">The same for all programs together.</param>
    internal void ShowUse(long bytes, double cpu, double all)
    {
        useText = ProcessUse.Text(bytes, cpu, all);
        Show(shown, ShownDropouts);
    }

    private static TextBlock Small(string? text)
    {
        TextBlock block = new() { FontSize = 10, Padding = new Thickness(0, 1, 0, 1) };   // the padding keeps descenders and accents inside the box
        if (text is not null) block.Text = text;
        return block;
    }

    private void Tick()
    {
        if (source is null) return;
        if (use.Read() is { } now) ShowUse(now.Bytes, now.Cpu, now.All);
        AudioLoadReading reading = source.Read();
        Show(Smooth(shown, reading.Load), reading.Dropouts);
    }

    /// <summary>The segmented fill of the track: 4 px on, 1 px off, drawn as rectangles.</summary>
    private sealed class LedStrip : FrameworkElement
    {
        public static readonly DependencyProperty LedBrushProperty =
            DependencyProperty.Register(nameof(LedBrush), typeof(Brush), typeof(LedStrip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        private double fill;

        public Brush? LedBrush => (Brush?)GetValue(LedBrushProperty);

        public double Fill
        {
            get => fill;
            set
            {
                if (fill == value) return;
                fill = value;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (LedBrush is not { } brush) return;
            double end = ActualWidth * fill, h = ActualHeight;
            for (double x = 0; x + 4 <= end + 0.5; x += 5) dc.DrawRectangle(brush, null, new Rect(x, 0, 4, h));
        }
    }
}
