using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>The numbers of a live meter (F4, F5): a peak in decibels and the reduction between what goes in and what comes out.</summary>
public static class LiveLevels
{
    /// <summary>The floor of the meters, in dB.</summary>
    public const double Floor = -60;

    /// <summary>A peak (0..1, may be over 1) in decibels, never under the floor.</summary>
    /// <param name="peak">The peak.</param>
    public static double Db(float peak) => peak <= 0 || !float.IsFinite(peak) ? Floor : Math.Max(Floor, 20 * Math.Log10(peak));

    /// <summary>The part of the bar a level fills (0 at the floor, 1 at 0 dB and over).</summary>
    /// <param name="db">The level.</param>
    public static double Fill(double db) => Math.Clamp((db - Floor) / -Floor, 0, 1);

    /// <summary>How much quieter the output is than the input, in dB (0 when it is as loud or louder, or when nothing goes in): the reduction a compressor or a duck shows.</summary>
    /// <param name="peakIn">The peak going in.</param>
    /// <param name="peakOut">The peak coming out.</param>
    public static double Reduction(float peakIn, float peakOut)
    {
        double i = Db(peakIn), o = Db(peakOut);
        return i <= Floor ? 0 : Math.Max(0, i - o);
    }

    /// <summary>The text of a level, "-12.3 dB", or "-inf" at the floor.</summary>
    /// <param name="db">The level.</param>
    public static string Text(double db) => db <= Floor ? "-inf" : db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
}

/// <summary>
/// The live row of an effect panel or a component's controls (plan/native-studio-gaps.md F4 and F5): while the block runs live in the chain that plays (Fuse or Pulse), the
/// peaks going in and coming out (and, for a compressor or a duck, the reduction between them), read from the chain's <see cref="BlockMeter"/> twenty times a second; while it
/// does not, a note and a Live button that starts its chain. The values are also the item status for UI Automation.
/// </summary>
public sealed partial class LiveMeterStrip : Border
{
    private static readonly Brush Muted = EffectPlot.Paint(0x9D, 0x9D, 0x9D);
    private static readonly Brush Level = EffectPlot.Paint(0x4E, 0xC9, 0xB0);
    private static readonly Brush Hot = EffectPlot.Paint(0xF4, 0x87, 0x71);
    private static readonly Brush Track = EffectPlot.Paint(0x2D, 0x2D, 0x30);
    private readonly Func<BlockMeter?> meter;
    private readonly bool reduction;
    private static readonly Dictionary<string, (bool On, DateTime Until)> Requested = new(StringComparer.Ordinal);
    private DateTime holdUntil = DateTime.MinValue;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly TextBlock state = new() { Foreground = Muted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Bar inBar = new("in");
    private readonly Bar outBar = new("out");
    private readonly Bar reductionBar = new("reduction");
    private readonly System.Windows.Controls.Primitives.ToggleButton? live;
    private readonly SpectrumBars spectrum = new();

    /// <summary>Initializes a new instance of the <see cref="LiveMeterStrip"/> class.</summary>
    /// <param name="meter">Gives the meter of the block while it runs live, else null.</param>
    /// <param name="goLive">Starts the live chain of the block, or null for no Live button.</param>
    /// <param name="reduction">Shows the reduction (a compressor, a duck).</param>
    /// <param name="cannotReason">Why the block cannot run live: the Live switch is then disabled and the reason is its tip.</param>
    /// <param name="key">The block: a request for live is kept under it while the panel is made again (every check and selection makes it again).</param>
    public LiveMeterStrip(Func<BlockMeter?> meter, Action? goLive, bool reduction, string? key = null, string? cannotReason = null)
    {
        this.meter = meter ?? throw new ArgumentNullException(nameof(meter));
        this.reduction = reduction;
        Margin = new Thickness(6, 4, 6, 0);
        AutomationProperties.SetName(this, "Live meter");
        KodaTargets.SetItem(this, () => KodaLevel(key ?? string.Empty));
        WrapPanel row = new() { Orientation = Orientation.Horizontal };
        row.Children.Add(state);
        row.Children.Add(inBar);
        row.Children.Add(outBar);
        if (reduction) row.Children.Add(reductionBar);
        row.Children.Add(spectrum);
        if (goLive is not null)
        {
            live = new System.Windows.Controls.Primitives.ToggleButton { Content = "Live", Template = Skin.Lit(), MinWidth = 56, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Play in the chain" };
            AutomationProperties.SetName(live, "Live");
            live.Visibility = Visibility.Collapsed;   // hidden: Pulse plays everything live, and this switch would replace Pulse by the Fuse chain (the code stays)
            if (cannotReason is { Length: > 0 })
            {
                live.IsEnabled = false;
                live.ToolTip = cannotReason;
                AutomationProperties.SetHelpText(live, cannotReason);
            }

            if (key is not null && Requested.TryGetValue(key, out (bool On, DateTime Until) asked) && asked.Until > DateTime.UtcNow)
            {
                live.IsChecked = asked.On;   // before the handlers: a panel made again keeps the request while the chain starts
                holdUntil = asked.Until;
            }

            // the light stays as set while the chain starts (1.5 s), then follows what the chain really does
            void Switch()
            {
                if ((live.IsChecked == true) == IsLive)
                {
                    if (key is not null) Requested.Remove(key);   // the light agrees with the chain: nothing is asked
                    return;
                }
                holdUntil = DateTime.UtcNow.AddMilliseconds(1500);
                if (key is not null) Requested[key] = (live.IsChecked == true, holdUntil);
                goLive();
            }

            // Checked and Unchecked also come from the Toggle pattern of UI Automation, which raises no Click
            live.Checked += (_, _) => Switch();
            live.Unchecked += (_, _) => Switch();
            row.Children.Add(live);
        }

        Child = row;
        timer.Tick += (_, _) => Update();
        Loaded += (_, _) =>
        {
            Update();
            timer.Start();
        };
        Unloaded += (_, _) => timer.Stop();
        Update();
    }

    internal System.Windows.Controls.Primitives.ToggleButton? LiveSwitch => live;

    /// <summary>Gets a value indicating whether the block ran live at the last reading.</summary>
    public bool IsLive { get; private set; }

    /// <summary>Gets or sets the hook for the true gain reduction in dB (null: in minus out).</summary>
    public Func<double?>? Reduction { get; set; }

    /// <summary>Gets or sets the hook for the reduction of the built take at the play position (a block that does not run live, such as a compressor with sections), or null.</summary>
    public Func<double?>? Played { get; set; }

    /// <summary>Gets or sets the hook for the live spectrum (bands in dB from 20 Hz to 20 kHz), or null for none.</summary>
    public Func<IReadOnlyList<double>?>? Spectrum { get; set; }

    /// <summary>Reads the meter once and draws it (also what the timer does).</summary>
    public void Update()
    {
        BlockMeter? now = meter();
        IsLive = now is not null;
        inBar.Visibility = outBar.Visibility = IsLive ? Visibility.Visible : Visibility.Collapsed;
        reductionBar.Visibility = IsLive && reduction ? Visibility.Visible : Visibility.Collapsed;
        if (live is not null && live.IsChecked != IsLive && DateTime.UtcNow >= holdUntil) live.IsChecked = IsLive;
        state.Visibility = Visibility.Collapsed;
        if (now is null && reduction && Played is not null)
        {
            // no live chain: the reduction the build made, read at the play position
            double? at = Played();
            double shown = Math.Max(0, at ?? 0);
            state.Text = at is null ? "Built" : "Played";
            state.Visibility = Visibility.Visible;
            reductionBar.Visibility = Visibility.Collapsed;   // the GR column of the panel shows it
            AutomationProperties.SetItemStatus(this, $"{(at is null ? "built" : "played")}; reduction {shown.ToString("0.0", CultureInfo.InvariantCulture)} dB");
            return;
        }

        if (now is null)
        {
            AutomationProperties.SetItemStatus(this, "not live");
            return;
        }

        double i = LiveLevels.Db(now.PeakIn), o = LiveLevels.Db(now.PeakOut);
        inBar.Show(i, LiveLevels.Text(i));
        outBar.Show(o, LiveLevels.Text(o));
        double gr = Reduction?.Invoke() is double measured ? Math.Max(0, measured) : LiveLevels.Reduction(now.PeakIn, now.PeakOut);   // the true reduction when the chain gives it
        spectrum.Show(Spectrum?.Invoke());
        if (reduction) reductionBar.Show(LiveLevels.Floor + gr, "-" + gr.ToString("0.0", CultureInfo.InvariantCulture) + " dB");
        string cut = reduction ? $"; reduction {gr.ToString("0.0", CultureInfo.InvariantCulture)} dB" : string.Empty;
        AutomationProperties.SetItemStatus(this, $"live; in {LiveLevels.Text(i)}; out {LiveLevels.Text(o)}" + cut);
    }

    // the live spectrum: a bar per band, -60 to 0 dB; hidden while there is none (Fuse and Pulse give no spectrum yet)
    private sealed class SpectrumBars : FrameworkElement
    {
        private IReadOnlyList<double>? bands;

        public SpectrumBars()
        {
            Width = 120;
            Height = 18;
            Margin = new Thickness(6, 0, 0, 0);
            Visibility = Visibility.Collapsed;
            AutomationProperties.SetName(this, "Live spectrum");
        }

        public void Show(IReadOnlyList<double>? next)
        {
            bands = next;
            Visibility = next is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (bands is not { Count: > 0 } b) return;
            double w = Width / b.Count;
            drawingContext.DrawRectangle(Track, null, new Rect(0, 0, Width, Height));
            for (int i = 0; i < b.Count; i++)
            {
                if (StudioMaterials.On)
                {
                    StudioMaterials.Meter(drawingContext, new Rect(i * w, 0, Math.Max(1, w - 1), Height), LiveLevels.Fill(b[i]), upright: true);
                    continue;
                }

                double h = Height * LiveLevels.Fill(b[i]);
                if (h > 0) drawingContext.DrawRectangle(Level, null, new Rect(i * w, Height - h, Math.Max(1, w - 1), h));
            }
        }
    }

    // one bar with its name and its number
    private sealed class Bar : StackPanel
    {
        private readonly Border fill = new() { Background = Level, Width = 0, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBlock number = new() { Foreground = Muted, FontSize = 10, MinWidth = 52, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly Lights lights = new() { Width = Width0, Height = 8 };
        private const double Width0 = 70;

        public Bar(string name)
        {
            Orientation = Orientation.Horizontal;
            Margin = new Thickness(4, 0, 4, 0);
            Children.Add(new TextBlock { Text = name, Foreground = Muted, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
            Children.Add(new Border { Background = Track, Width = Width0, Height = 8, VerticalAlignment = VerticalAlignment.Center, Child = StudioMaterials.On ? lights : fill });
            Children.Add(number);
        }

        public void Show(double db, string text)
        {
            lights.Show(LiveLevels.Fill(db));
            fill.Width = Width0 * LiveLevels.Fill(db);
            fill.Background = db > -1 ? Hot : Level;
            number.Text = text;
        }
    }

    // the bar in AMPLE Metal: separate lights
    private sealed class Lights : FrameworkElement
    {
        private double lit;

        public void Show(double fraction)
        {
            if (fraction == lit) return;
            lit = fraction;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext) => StudioMaterials.Meter(drawingContext, new Rect(0, 0, ActualWidth, ActualHeight), lit, upright: false);
    }
}
