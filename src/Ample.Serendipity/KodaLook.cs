using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>One ring of the transformation: its scale (of a circle of radius 12), opacity, stroke width (before the scale) and colour.</summary>
public readonly record struct KodaRing(double Scale, double Opacity, double Stroke, Color Color);

/// <summary>
/// How live mode looks at one moment (<see cref="KodaLook.At"/>): the headband, the sharp brows, the narrowed eyes and smaller pupils, and the transformation when the
/// switch changes (two rings, eight sparks, the headband that ties on, a short flash).
/// </summary>
/// <param name="Band">The opacity of the headband.</param>
/// <param name="Sharp">The opacity of the sharp brows (drawn only over open or wide eyes).</param>
/// <param name="EyeScaleY">The vertical scale of an open or wide eye around its middle.</param>
/// <param name="PupilScale">The scale of a pupil around its middle.</param>
/// <param name="Tie">The horizontal scale of the headband from its left end (0 to 1 while it is tied on).</param>
/// <param name="Ring1">The first ring.</param>
/// <param name="Ring2">The second ring (gold, a little later; only when switching on).</param>
/// <param name="SparkRotation">The turn of the sparks in degrees.</param>
/// <param name="SparkScale">The scale of the sparks.</param>
/// <param name="SparkOpacity">The opacity of the sparks.</param>
/// <param name="SparkColor">The colour of the sparks.</param>
/// <param name="Brightness">The brightness of the whole of Koda (the flash).</param>
/// <param name="Flash">How strong the red glow of the flash is (0 to 1).</param>
/// <param name="Transforming">Whether the transformation is running (the frame loop keeps drawing).</param>
public readonly record struct KodaLookFrame(
    double Band,
    double Sharp,
    double EyeScaleY,
    double PupilScale,
    double Tie,
    KodaRing Ring1,
    KodaRing Ring2,
    double SparkRotation,
    double SparkScale,
    double SparkOpacity,
    Color SparkColor,
    double Brightness,
    double Flash,
    bool Transforming);

/// <summary>
/// The look of live and bare metal, a port of <c>web/styles/koda-layer.css</c> (the rules under "unsafe mode" and "the transformation between draft and live") and
/// <c>web/app/koda-art.js</c> (<c>setRisk</c>, <c>#transform</c>): the same durations, delays, timing functions and colours. Pure, so it is tested.
/// </summary>
public static class KodaLook
{
    /// <summary>How long the transformation shows (the web removes <c>data-xf</c> after 1100 ms).</summary>
    public const double TransformSeconds = 1.1;

    /// <summary>The colour of live (rings, sparks, the switch, the dot): the web's #ff4a5f.</summary>
    public static readonly Color LiveColor = Color.FromRgb(0xFF, 0x4A, 0x5F);

    /// <summary>The colour of draft: the web's #5b8cff.</summary>
    public static readonly Color DraftColor = Color.FromRgb(0x5B, 0x8C, 0xFF);

    /// <summary>The second ring: the web's #ffd166.</summary>
    public static readonly Color GoldColor = Color.FromRgb(0xFF, 0xD1, 0x66);

    /// <summary>The headband: the web's #e5233a.</summary>
    public static readonly Color BandColor = Color.FromRgb(0xE5, 0x23, 0x3A);

    /// <summary>The edge of the headband: the web's #a3121f.</summary>
    public static readonly Color BandEdgeColor = Color.FromRgb(0xA3, 0x12, 0x1F);

    /// <summary>The pink of bare metal (the glow, the bubble edge): the web's #ff2d6f.</summary>
    public static readonly Color BarePink = Color.FromRgb(0xFF, 0x2D, 0x6F);

    /// <summary>The purple of bare metal: the web's #b13cff.</summary>
    public static readonly Color BarePurple = Color.FromRgb(0xB1, 0x3C, 0xFF);

    /// <summary>Bare metal turns the colours of Koda by this many degrees (the web's <c>hue-rotate(-18deg)</c>).</summary>
    public const double BareHue = -18;

    /// <summary>Bare metal saturates the colours of Koda this much (the web's <c>saturate(1.25)</c>).</summary>
    public const double BareSaturate = 1.25;

    private static readonly CubicBezier RingEase = new(0.1, 0.7, 0.3, 1);
    private static readonly CubicBezier SparkEase = new(0.1, 0.8, 0.3, 1);
    private static readonly CubicBezier TieEase = new(0.2, 1.5, 0.4, 1);
    private static readonly CubicBezier EyeEase = new(0.3, 1.6, 0.5, 1);

    /// <summary>
    /// The look at a moment: <paramref name="live"/> is the state now, <paramref name="since"/> the seconds since the switch last changed (a large number when it
    /// has not changed while Koda was shown); with reduced motion everything is settled at once.
    /// </summary>
    public static KodaLookFrame At(bool live, double since, bool still)
    {
        double s = still || !double.IsFinite(since) ? 1000 : Math.Max(0, since);
        double band = Fade(live, s, 0.35);   // .koda .pet .band{transition:opacity .35s}
        double sharp = Fade(live, s, 0.25);  // .band,.sharp{transition:opacity .25s}, the later rule wins for the band
        double eyeK = s >= 0.3 ? 1 : EyeEase.At(s / 0.3);   // .eye{transition:transform .3s cubic-bezier(.3,1.6,.5,1)}, to scaleY(.7)
        double eye = live ? 1 + ((0.7 - 1) * eyeK) : 0.7 + ((1 - 0.7) * eyeK);
        double pupil = live ? 0.82 : 1;
        bool transforming = s < TransformSeconds;
        KodaRing none = new(0.4, 0, 4, live ? LiveColor : DraftColor);
        if (!transforming) return new KodaLookFrame(band, sharp, eye, pupil, 1, none, none, 0, 1, 0, none.Color, 1, 0, false);
        if (live)
        {
            // k-xring .6s cubic-bezier(.1,.7,.3,1) both: scale .4 to 5.2, opacity .95 to 0, stroke 7 to 1; the second ring .14s later and gold
            KodaRing ring1 = Ring(Progress(s, 0, 0.6), RingEase, LiveColor);
            KodaRing ring2 = Ring(Progress(s, 0.14, 0.6), RingEase, GoldColor);
            // k-xspark .65s cubic-bezier(.1,.8,.3,1): turn 0 to 45, scale .4 to 1.7, opacity 1 to 0
            double sp = SparkEase.At(Progress(s, 0, 0.65));
            // k-tie .5s cubic-bezier(.2,1.5,.4,1) .12s both: the headband grows from its left end
            double tie = TieEase.At(Progress(s, 0.12, 0.5));
            // k-xflash .6s ease-out: brightness 1, 1.9 at 25 % (with a red glow of 12 px), 1
            double flash = Flash(s);
            return new KodaLookFrame(band, sharp, eye, pupil, tie, ring1, ring2, 45 * sp, 0.4 + (1.3 * sp), 1 - sp, LiveColor, 1 + (0.9 * flash), flash, true);
        }

        // switched off: one ring falls in (k-xin .55s ease-in: scale 5 to .4, opacity 0, .8 at 70 %, 0), the sparks fly out (k-xspark .5s ease-out), blue
        double fin = Progress(s, 0, 0.55);
        double scale = 5 + ((0.4 - 5) * CubicBezier.EaseIn.At(fin));
        double opacity = fin < 0.7 ? 0.8 * CubicBezier.EaseIn.At(fin / 0.7) : 0.8 * (1 - CubicBezier.EaseIn.At((fin - 0.7) / 0.3));
        double off = CubicBezier.EaseOut.At(Progress(s, 0, 0.5));
        return new KodaLookFrame(band, sharp, eye, pupil, 1, new KodaRing(scale, opacity, 4, DraftColor), none with { Color = DraftColor }, 45 * off, 0.4 + (1.3 * off), 1 - off,
            DraftColor, 1, 0, true);
    }

    /// <summary>The colour as bare metal shows it: turned by <see cref="BareHue"/> and saturated by <see cref="BareSaturate"/>, as the CSS filters do (in sRGB).</summary>
    public static Color Bare(Color c) => Saturate(HueRotate(c, BareHue), BareSaturate);

    /// <summary>The CSS <c>hue-rotate()</c> filter on one colour (the matrix of the Filter Effects specification).</summary>
    public static Color HueRotate(Color c, double degrees)
    {
        double a = degrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        double r = c.R, g = c.G, b = c.B;
        double nr = (r * (0.213 + (cos * 0.787) - (sin * 0.213))) + (g * (0.715 - (cos * 0.715) - (sin * 0.715))) + (b * (0.072 - (cos * 0.072) + (sin * 0.928)));
        double ng = (r * (0.213 - (cos * 0.213) + (sin * 0.143))) + (g * (0.715 + (cos * 0.285) + (sin * 0.140))) + (b * (0.072 - (cos * 0.072) - (sin * 0.283)));
        double nb = (r * (0.213 - (cos * 0.213) - (sin * 0.787))) + (g * (0.715 - (cos * 0.715) + (sin * 0.715))) + (b * (0.072 + (cos * 0.928) + (sin * 0.072)));
        return Color.FromArgb(c.A, Byte(nr), Byte(ng), Byte(nb));
    }

    /// <summary>The CSS <c>saturate()</c> filter on one colour.</summary>
    public static Color Saturate(Color c, double s)
    {
        double r = c.R, g = c.G, b = c.B;
        double nr = (r * (0.213 + (0.787 * s))) + (g * (0.715 - (0.715 * s))) + (b * (0.072 - (0.072 * s)));
        double ng = (r * (0.213 - (0.213 * s))) + (g * (0.715 + (0.285 * s))) + (b * (0.072 - (0.072 * s)));
        double nb = (r * (0.213 - (0.213 * s))) + (g * (0.715 - (0.715 * s))) + (b * (0.072 + (0.928 * s)));
        return Color.FromArgb(c.A, Byte(nr), Byte(ng), Byte(nb));
    }

    /// <summary>The CSS <c>brightness()</c> filter on one colour.</summary>
    public static Color Brighten(Color c, double k) => k == 1 ? c : Color.FromArgb(c.A, Byte(c.R * k), Byte(c.G * k), Byte(c.B * k));

    private static KodaRing Ring(double f, CubicBezier ease, Color color)
    {
        double e = ease.At(f);
        return new KodaRing(0.4 + (4.8 * e), 0.95 * (1 - e), 7 - (6 * e), color);
    }

    private static double Flash(double s)
    {
        double f = Progress(s, 0, 0.6);
        return f < 0.25 ? CubicBezier.EaseOut.At(f / 0.25) : 1 - CubicBezier.EaseOut.At((f - 0.25) / 0.75);
    }

    private static double Fade(bool live, double s, double length)
    {
        double k = s >= length ? 1 : CubicBezier.Ease.At(s / length);
        return live ? k : 1 - k;
    }

    // the fraction of an animation with a delay (fill both: before the delay it holds the start, after the end the end)
    private static double Progress(double s, double delay, double length) => Math.Clamp((s - delay) / length, 0, 1);

    private static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
