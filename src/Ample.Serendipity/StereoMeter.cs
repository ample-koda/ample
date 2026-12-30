using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>Two thin bars, left over right, of what is played now (plan/native-studio-gaps.md E8). A bar is drawn on a scale of -60 to 0 dB and is red close to full scale.</summary>
public sealed partial class StereoMeter : FrameworkElement
{
    private static readonly Brush Back = Frozen(0x1B, 0x1B, 0x1C);
    private static readonly Brush Level = Frozen(0x00, 0x7A, 0xCC);
    private static readonly Brush Hot = Frozen(0xE5, 0x51, 0x40);
    private float left;
    private float right;
    private readonly List<StereoMeter> followers = [];

    /// <summary>Initializes a new instance of the <see cref="StereoMeter"/> class.</summary>
    public StereoMeter() => KodaTargets.SetItem(this, () => KodaLevel);

    /// <summary>Makes another meter show what this one shows, until <see cref="Unfollow"/>.</summary>
    /// <param name="meter">The other meter.</param>
    public void Follow(StereoMeter meter) => followers.Add(meter);

    /// <summary>Lets go of a meter that followed.</summary>
    /// <param name="meter">The other meter.</param>
    public void Unfollow(StereoMeter meter) => followers.Remove(meter);

    /// <summary>Shows the peaks (0..1) of the two channels; a bar falls back slowly and the view is redrawn only when something changed.</summary>
    /// <param name="newLeft">The left peak.</param>
    /// <param name="newRight">The right peak.</param>
    public void Set(float newLeft, float newRight)
    {
        float l = Math.Max(Math.Clamp(newLeft, 0f, 1f), left * 0.82f);
        float r = Math.Max(Math.Clamp(newRight, 0f, 1f), right * 0.82f);
        if (l < 0.0005f) l = 0;
        if (r < 0.0005f) r = 0;
        foreach (StereoMeter each in followers) each.Set(newLeft, newRight);
        if (l == left && r == right) return;
        (left, right) = (l, r);
        InvalidateVisual();
    }

    /// <summary>Gets what the two bars show now.</summary>
    internal (double Left, double Right) Shown => (left, right);

    /// <summary>Goes dark at once: the sound stopped, and nothing sets it until the next one.</summary>
    public void Rest()
    {
        foreach (StereoMeter each in followers) each.Rest();
        if (left == 0 && right == 0) return;
        (left, right) = (0, 0);
        InvalidateVisual();
    }

    /// <summary>Gets the width of a bar as a fraction (0..1) for a peak: -60 dB is empty, 0 dB is full.</summary>
    public static double Fraction(float peak) => peak <= 0 ? 0 : Math.Clamp((20 * Math.Log10(peak) + 60) / 60, 0, 1);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double half = (ActualHeight - 2) / 2;
        Draw(dc, 0, half, left);
        Draw(dc, half + 2, half, right);
    }

    private void Draw(DrawingContext dc, double top, double height, float peak)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Meter(dc, new Rect(0, top, ActualWidth, Math.Max(0, height)), Fraction(peak), upright: false);
            return;
        }

        dc.DrawRectangle(Back, null, new Rect(0, top, ActualWidth, height));
        double width = ActualWidth * Fraction(peak);
        if (width > 0) dc.DrawRectangle(peak > 0.89f ? Hot : Level, null, new Rect(0, top, width, height));
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
