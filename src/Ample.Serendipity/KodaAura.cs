using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>R3: the neon behind a dancing Koda (web paintAura): a soft glow and nine equalizer bars that follow what plays, or the one block Koda is linked to.</summary>
public sealed class KodaAura : FrameworkElement
{
    /// <summary>The number of bars.</summary>
    public const int Bars = 9;

    private static readonly Color Cyan = Color.FromRgb(0x2D, 0xE2, 0xFF);
    private static readonly Color Magenta = Color.FromRgb(0xFF, 0x4F, 0xD8);
    private static readonly Brush Glow = Frozen(new RadialGradientBrush(
        [new GradientStop(Color.FromArgb(0x90, 0x2D, 0xE2, 0xFF), 0), new GradientStop(Color.FromArgb(0x40, 0xFF, 0x4F, 0xD8), 0.6), new GradientStop(Colors.Transparent, 1)]));
    private static readonly Brush Bar = Frozen(new LinearGradientBrush(Magenta, Cyan, 90));
    private readonly double[] eq = new double[Bars];
    private double level;
    private double pulse;

    /// <summary>Initializes a new instance of the <see cref="KodaAura"/> class.</summary>
    public KodaAura()
    {
        IsHitTestVisible = false;
        Opacity = 0;
    }

    /// <summary>Gets the heights of the bars (0..1), for a test.</summary>
    public IReadOnlyList<double> Heights => eq;

    /// <summary>The bars of a linked block: its level shared over the bars with a moving shape (there is no spectrum per block).</summary>
    /// <param name="own">The level of the block, 0..1.</param>
    /// <param name="ms">The time of the dance.</param>
    /// <returns>The bars.</returns>
    public static double[] LinkedBands(double own, double ms) =>
        [.. Enumerable.Range(0, Bars).Select(i => Math.Clamp(own, 0, 1) * (0.45 + (0.55 * Math.Abs(Math.Sin((ms / 230) + (i * 1.9))))))];

    /// <summary>The bars of the output from its spectrum in dB (lowest first): the loudest band of each of the nine groups, -66 dB empty and -6 dB full.</summary>
    /// <param name="spectrum">The bands in dB.</param>
    /// <returns>The bars.</returns>
    public static double[] OutputBands(IReadOnlyList<double> spectrum)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        double[] bars = new double[Bars];
        for (int i = 0; i < spectrum.Count; i++)
        {
            int at = i * Bars / spectrum.Count;
            bars[at] = Math.Max(bars[at], Math.Clamp((spectrum[i] + 66) / 60, 0, 1));
        }

        return bars;
    }

    /// <summary>One frame: the bars rise fast and fall slowly.</summary>
    /// <param name="bands">The wanted heights.</param>
    /// <param name="loudness">The level for the glow, 0..1.</param>
    /// <param name="beat">The pulse of the last beat, 0..1.</param>
    /// <param name="strength">How strong the whole aura is, 0..1.</param>
    public void Show(IReadOnlyList<double> bands, double loudness, double beat, double strength)
    {
        ArgumentNullException.ThrowIfNull(bands);
        for (int i = 0; i < Bars; i++)
        {
            double wanted = i < bands.Count ? bands[i] : 0;
            eq[i] += (wanted - eq[i]) * (wanted > eq[i] ? 0.6 : 0.18);
        }

        level += (loudness - level) * 0.3;
        pulse = beat;
        Opacity = Math.Clamp(strength, 0, 1);
        InvalidateVisual();
    }

    /// <summary>Puts the aura out.</summary>
    public void Out()
    {
        Array.Clear(eq);
        level = pulse = 0;
        Opacity = 0;
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0 || Opacity <= 0) return;
        double reach = 0.42 + (Math.Min(1, level * 1.6) * 0.12) + (pulse * 0.08);
        dc.DrawEllipse(Glow, null, new Point(w / 2, h / 2), w * reach, h * reach);
        double slot = w * 0.8 / Bars;
        for (int i = 0; i < Bars; i++)
        {
            double tall = h * 0.28 * (0.08 + (eq[i] * 0.92));
            dc.DrawRoundedRectangle(Bar, null, new Rect((w * 0.1) + (i * slot) + 1, h - tall, Math.Max(1, slot - 2), tall), 2, 2);
        }
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
