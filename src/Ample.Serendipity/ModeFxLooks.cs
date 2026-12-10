using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>A stop of the light of an orbit: where round the circle (0 is the top, going clockwise) and how strong.</summary>
/// <param name="At">The place round the circle, 0 to 1.</param>
/// <param name="Alpha">The strength, 0 to 1.</param>
public readonly record struct OrbitStop(double At, double Alpha);

/// <summary>
/// Look B4 of the mock (owner's pick for Fuse, 2026-12-08): a light runs round the edge of the segment. A square much larger than the segment carries a
/// conic light (drawn once into a frozen bitmap, as WPF has no conic gradient) and turns about the centre; a face 2 px inside covers all but the edge, so
/// the light is seen on the 2 px ring. Armed and starting it turns at a steady speed (a storyboard); while it plays the sound turns it and sets the
/// strength of the light and the tint (<see cref="Level"/>, a few property sets per frame, nothing made).
/// </summary>
public sealed class OrbitLook : IModeFxLook
{
    private static readonly Dictionary<(Color, string), ImageSource> Conics = [];
    private readonly IReadOnlyList<OrbitStop> stops;
    private readonly bool audio;
    private readonly RotateTransform turn = new();
    private Grid? host;
    private Rectangle? light;
    private Border? face, tint, baseTint;
    private ModeFxState state;
    private double angle;

    /// <summary>Initializes a new instance of the <see cref="OrbitLook"/> class.</summary>
    /// <param name="stops">The light round the circle.</param>
    /// <param name="audio">Whether the sound turns it and sets its strength while it plays (B4).</param>
    public OrbitLook(IReadOnlyList<OrbitStop> stops, bool audio = false)
    {
        this.stops = stops;
        this.audio = audio;
    }

    /// <summary>Gets the time of one turn when armed.</summary>
    public static TimeSpan ArmedTurn { get; } = TimeSpan.FromSeconds(3.2);

    /// <summary>Gets the time of one turn when starting.</summary>
    public static TimeSpan StartingTurn { get; } = TimeSpan.FromSeconds(1.1);

    /// <summary>Gets the strength of the tint while it does not play.</summary>
    public static double StillTint { get; } = 0.34;

    /// <summary>Gets B1: one light round the edge.</summary>
    public static IReadOnlyList<OrbitStop> One { get; } = [new(0, 0), new(0.6, 0), new(0.82, 1), new(1, 0)];

    /// <summary>Gets B4: the light of the audio look (a little longer than B1).</summary>
    public static IReadOnlyList<OrbitStop> Audio { get; } = [new(0, 0), new(0.55, 0), new(0.82, 1), new(1, 0)];

    /// <inheritdoc/>
    public bool WantsLevel => audio;

    /// <summary>Gets the angle the sound has turned the light to (for a test).</summary>
    public double Angle => turn.Angle;

    /// <summary>Gets the strength of the light (for a test).</summary>
    public double LightOpacity => light?.Opacity ?? 0;

    /// <summary>Gets the strength of the tint (for a test).</summary>
    public double TintOpacity => tint?.Opacity ?? 0;

    /// <summary>How far the sound turns the light in a frame, in turns: (0.35 + 2.2 x level) turns a second.</summary>
    /// <param name="level">The level, 0 to 1.</param>
    /// <param name="seconds">The time of the frame.</param>
    /// <returns>The turns.</returns>
    public static double TurnsIn(double level, double seconds) => seconds * (0.35 + (2.2 * level));

    /// <summary>The strength of the light at a level: 0.3 + 0.7 x level.</summary>
    /// <param name="level">The level, 0 to 1.</param>
    /// <returns>The opacity.</returns>
    public static double LightAt(double level) => 0.3 + (0.7 * level);

    /// <summary>The strength of the tint at a level: 0.15 + 0.45 x level.</summary>
    /// <param name="level">The level, 0 to 1.</param>
    /// <returns>The opacity.</returns>
    public static double TintAt(double level) => 0.15 + (0.45 * level);

    /// <summary>The strength of the light at a place round the circle (straight lines between the stops).</summary>
    /// <param name="stops">The stops, in order.</param>
    /// <param name="at">The place, 0 to 1.</param>
    /// <returns>The strength.</returns>
    public static double AlphaAt(IReadOnlyList<OrbitStop> stops, double at)
    {
        ArgumentNullException.ThrowIfNull(stops);
        for (int i = 1; i < stops.Count; i++)
        {
            if (at > stops[i].At) continue;
            OrbitStop a = stops[i - 1], b = stops[i];
            return b.At <= a.At ? b.Alpha : a.Alpha + ((b.Alpha - a.Alpha) * (at - a.At) / (b.At - a.At));
        }

        return stops.Count > 0 ? stops[^1].Alpha : 0;
    }

    /// <inheritdoc/>
    public void Build(Grid host, Color color)
    {
        ArgumentNullException.ThrowIfNull(host);
        this.host = host;
        light = new Rectangle
        {
            Fill = new ImageBrush(Conic(color, stops)) { Stretch = Stretch.Fill },
            RenderTransform = turn,
            RenderTransformOrigin = new Point(0.5, 0.5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0,
        };
        light.Fill.Freeze();
        // the face is the segment's own back (a theme brush), the tint of the mode over it
        face = new Border { Margin = new Thickness(2), CornerRadius = new CornerRadius(3), Opacity = 0 };
        face.SetResourceReference(Border.BackgroundProperty, "BarFuseFace");
        tint = new Border
        {
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(3),
            Background = Frozen(new LinearGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B), 90)),
            Opacity = 0,
        };
        baseTint = new Border { Background = Frozen(new LinearGradientBrush(Alpha(color, 0.42), Alpha(color, 0.16), 90)), Opacity = 0 };
        host.SizeChanged += (_, _) => Size();
        host.Children.Add(baseTint);
        host.Children.Add(light);
        host.Children.Add(face);
        host.Children.Add(tint);
        Size();
    }

    /// <inheritdoc/>
    public Storyboard? Enter(ModeFxState state, TimeSpan beat, bool still)
    {
        if (light is null || face is null || tint is null) return null;
        this.state = state;
        bool on = state != ModeFxState.Off;
        face.Opacity = on ? 1 : 0;
        if (baseTint is not null) baseTint.Opacity = on ? 1 : 0;
        light.Opacity = on ? 1 : 0;
        tint.Opacity = on ? StillTint : 0;
        if (!on || still) return null;
        if (audio && state == ModeFxState.Running)
        {
            Level(0, 0);   // the sound turns it from here (Level)
            return null;
        }

        Storyboard board = new();
        DoubleAnimation spin = new(0, 360, new Duration(ModeFx.Period(state, ArmedTurn, StartingTurn, beat))) { RepeatBehavior = RepeatBehavior.Forever };
        Storyboard.SetTarget(spin, light);
        Storyboard.SetTargetProperty(spin, new PropertyPath("RenderTransform.Angle"));
        board.Children.Add(spin);
        return board;
    }

    /// <inheritdoc/>
    public void Level(double level, double seconds)
    {
        if (light is null || tint is null || state != ModeFxState.Running) return;   // armed and starting turn on their storyboard
        angle = (angle + (360 * TurnsIn(level, seconds))) % 360;
        turn.Angle = angle;
        light.Opacity = LightAt(level);
        tint.Opacity = TintAt(level);
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Color Alpha(Color c, double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), c.R, c.G, c.B);

    // the conic light, once per colour and stops: 128 x 128, frozen, so every segment shares it
    private static ImageSource Conic(Color c, IReadOnlyList<OrbitStop> stops)
    {
        System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
        string key = string.Join(";", stops.Select(s => s.At.ToString("0.###", inv) + ":" + s.Alpha.ToString("0.###", inv)));
        lock (Conics)
        {
            if (Conics.TryGetValue((c, key), out ImageSource? made)) return made;
            const int size = 128;
            int[] pixels = new int[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    double dx = x + 0.5 - (size / 2.0), dy = y + 0.5 - (size / 2.0);
                    double at = Math.Atan2(dx, -dy) / (2 * Math.PI);   // 0 at the top, clockwise (as a CSS conic gradient)
                    if (at < 0) at += 1;
                    int a = (int)Math.Round(Math.Clamp(AlphaAt(stops, at), 0, 1) * 255);
                    pixels[(y * size) + x] = (a << 24) | ((c.R * a / 255) << 16) | ((c.G * a / 255) << 8) | (c.B * a / 255);   // premultiplied
                }
            }

            BitmapSource bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
            bitmap.Freeze();
            Conics[(c, key)] = bitmap;
            return bitmap;
        }
    }

    // the light is a square round the centre, large enough that its edge never shows in the corners as it turns
    private void Size()
    {
        if (host is null || light is null) return;
        double side = 2 * Math.Sqrt((host.ActualWidth * host.ActualWidth) + (host.ActualHeight * host.ActualHeight));
        light.Width = side;
        light.Height = side;
        light.Margin = new Thickness(-side);   // let it be larger than the grid; the grid clips it
    }
}

/// <summary>
/// Look F4 of the mock (owner's pick for Pulse, 2026-12-08): a small scope of the sound. The last 50 levels of the meter (one per UI frame) are drawn as
/// a line that swings up and down round the middle, so it reads as a wave; a wider faint line under it is the glow (no effect). The points live in one
/// array changed in place, and one small element draws both lines; it takes no part in layout, so a frame redraws only it (a Polyline whose points change
/// lays out the whole bar at every frame: measured 980 ms of UI time per second). Its height scales with the state: armed 0.06, starting 0.3, playing 1.
/// </summary>
public sealed class ScopeLook : IModeFxLook
{
    /// <summary>The number of levels the line shows.</summary>
    public const int Count = 50;

    private readonly double[] levels = new double[Count];
    private readonly Point[] points = new Point[Count];
    private Grid? host;
    private Border? tint;
    private Trace? trace;
    private int newest;
    private double scale;

    /// <inheritdoc/>
    public bool WantsLevel => true;

    /// <summary>Gets the points of the line (for a test).</summary>
    public IReadOnlyList<Point> Points => points;

    /// <summary>The height of the line in a state, as a part of the full swing.</summary>
    /// <param name="state">The state.</param>
    /// <returns>0.06 armed, 0.3 starting, 1 playing, 0 off.</returns>
    public static double ScaleOf(ModeFxState state) => state switch
    {
        ModeFxState.Running => 1,
        ModeFxState.Starting => 0.3,
        ModeFxState.Armed => 0.06,
        _ => 0,
    };

    /// <summary>Where point <paramref name="i"/> of the line sits in a box: every other point swings the other way, shaped by a slow sine.</summary>
    /// <param name="i">The point, 0 (oldest) to <see cref="Count"/> - 1.</param>
    /// <param name="level">Its level, 0 to 1.</param>
    /// <param name="scale">The height of the state.</param>
    /// <param name="width">The width of the box.</param>
    /// <param name="height">The height of the box.</param>
    /// <returns>The point.</returns>
    public static Point PointAt(int i, double level, double scale, double width, double height)
    {
        double swing = (i % 2 == 1 ? 1 : -1) * level * scale * (14 / 34.0) * height * (0.6 + (0.4 * Math.Sin(i * 1.7)));
        return new Point(i * width / (Count - 1), (height / 2) + swing);
    }

    /// <inheritdoc/>
    public void Build(Grid host, Color color)
    {
        ArgumentNullException.ThrowIfNull(host);
        this.host = host;
        tint = new Border { Background = Frozen(new LinearGradientBrush(Alpha(color, 0.24), Alpha(color, 0.08), 90)), Opacity = 0 };
        Pen glowPen = Frozen(new Pen(new SolidColorBrush(Alpha(color, 0.18)), 4) { LineJoin = PenLineJoin.Round });
        Pen linePen = Frozen(new Pen(new SolidColorBrush(color), 1.6) { LineJoin = PenLineJoin.Round });
        trace = new Trace(points, glowPen, linePen) { Opacity = 0 };
        host.SizeChanged += (_, _) => Draw();
        host.Children.Add(tint);
        host.Children.Add(trace);
        Draw();
    }

    /// <inheritdoc/>
    public Storyboard? Enter(ModeFxState state, TimeSpan beat, bool still)
    {
        if (tint is null || trace is null) return null;
        bool on = state != ModeFxState.Off;
        tint.Opacity = on ? 1 : 0;
        if (on)
        {
            trace.SetResourceReference(UIElement.OpacityProperty, "BarPulseLineOpacity");   // faded so the name reads over it (theme values)
            trace.SetResourceReference(UIElement.OpacityMaskProperty, "ModeFxPulseMask");
        }
        else trace.Opacity = 0;
        scale = ScaleOf(state);
        if (!on || still) Array.Clear(levels);   // a still segment: a flat line
        Draw();
        return null;   // the sound moves it (Level), nothing runs on a clock
    }

    /// <inheritdoc/>
    public void Level(double level, double seconds)
    {
        newest = (newest + 1) % Count;
        levels[newest] = level;
        Draw();
    }

    private static Color Alpha(Color c, double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), c.R, c.G, c.B);

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    // the oldest level on the left, the newest on the right; the points are set in place
    private void Draw()
    {
        if (host is null) return;
        double w = host.ActualWidth, h = host.ActualHeight;
        for (int i = 0; i < Count; i++) points[i] = PointAt(i, levels[(newest + 1 + i) % Count], scale, w, h);
        trace?.InvalidateVisual();   // only this element draws again
    }

    // draws the glow and the line from the points; it asks for no room, so a redraw never lays out the bar
    private sealed class Trace(Point[] points, Pen glow, Pen line) : FrameworkElement
    {
        private readonly StreamGeometry shape = new();

        protected override Size MeasureOverride(Size availableSize) => default;

        protected override void OnRender(DrawingContext drawingContext)
        {
            using (StreamGeometryContext path = shape.Open())
            {
                path.BeginFigure(points[0], false, false);
                for (int i = 1; i < points.Length; i++) path.LineTo(points[i], true, true);
            }

            drawingContext.DrawGeometry(null, glow, shape);
            drawingContext.DrawGeometry(null, line, shape);
        }
    }
}

/// <summary>
/// The Build segment while Build and play runs (owner, 2026-12-08): it fills in the accent (pink in AMPLE Neon) left to right with the real progress
/// of the build, then the segment turns to the accent and a pink band runs across it, left to right again and again (the mock's waiting Build), until
/// the sound starts, then it is the plain chosen segment again. The fill is a scale transform; the band a translate transform.
/// </summary>
public static class BuildFx
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToggleButton, Fill> All = [];

    /// <summary>The time of one pass of the band.</summary>
    public static readonly TimeSpan BandTime = TimeSpan.FromSeconds(1.2);

    /// <summary>Gives the Build segment its fill and band.</summary>
    /// <param name="segment">The segment.</param>
    public static void Attach(ToggleButton segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (All.TryGetValue(segment, out _)) return;
        segment.ApplyTemplate();
        if (segment.Template?.FindName("FxHost", segment) is not Grid host) return;
        host.ClipToBounds = true;
        host.IsHitTestVisible = false;
        Color pink = (host.TryFindResource("BarButtonOnBorder") as SolidColorBrush)?.Color ?? Colors.HotPink;   // the accent of the theme
        All.Add(segment, new Fill(host, pink, segment.Content as UIElement, segment.Template.FindName("Face", segment) as Border));
    }

    /// <summary>Shows the build: a fraction from 0 to 1 fills, null moves the band (the end not known, or built and waiting for the sound), NaN shows nothing.</summary>
    /// <param name="segment">The segment.</param>
    /// <param name="progress">The progress.</param>
    public static void Show(ToggleButton segment, double? progress)
    {
        if (All.TryGetValue(segment, out Fill? fill)) fill.Show(progress, ModeFx.ReducedMotion);
    }

    /// <summary>Gets what the segment shows (for a test): the fill fraction, null for the band, NaN for nothing.</summary>
    /// <param name="segment">The segment.</param>
    /// <returns>The shown progress.</returns>
    public static double? Shown(ToggleButton segment) => All.TryGetValue(segment, out Fill? fill) ? fill.Now : double.NaN;

    private sealed class Fill
    {
        private readonly Grid host;
        private readonly Rectangle track, bar, band;
        private readonly Border? face;
        private readonly Color pink;
        private readonly ScaleTransform grow = new(0, 1);
        private readonly TranslateTransform slide = new();
        private readonly UIElement? label;
        private readonly System.Windows.Media.Effects.Effect glowText;
        private bool moving;

        public Fill(Grid host, Color pink, UIElement? label, Border? face)
        {
            this.host = host;
            this.label = label;
            this.face = face;
            this.pink = pink;
            glowText = Frozen(new System.Windows.Media.Effects.DropShadowEffect { Color = pink, BlurRadius = 6, ShadowDepth = 0, Opacity = 0.9 });
            track = new Rectangle { Fill = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, pink.R, pink.G, pink.B))), Opacity = 0 };
            bar = new Rectangle { Fill = Frozen(new SolidColorBrush(Color.FromArgb(0xA6, pink.R, pink.G, pink.B))), RenderTransform = grow, Opacity = 0 };
            LinearGradientBrush glow = new() { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            glow.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0xCC, pink.R, pink.G, pink.B), 0.5));
            glow.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            band = new Rectangle { Fill = Frozen(glow), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = slide, Opacity = 0 };
            host.SizeChanged += (_, _) => band.Width = host.ActualWidth * 0.4;
            host.Children.Add(track);
            host.Children.Add(bar);
            host.Children.Add(band);
        }

        public double? Now { get; private set; } = double.NaN;

        public void Show(double? progress, bool still)
        {
            bool sameKind = Now is null == progress is null && (Now is { } a && double.IsNaN(a)) == (progress is { } b && double.IsNaN(b));
            Now = progress;
            if (progress is { } p && !double.IsNaN(p))
            {
                StopBand();
                track.Opacity = 1;
                bar.Opacity = 1;
                grow.ScaleX = Math.Clamp(p, 0, 1);
                return;
            }

            track.Opacity = 0;
            bar.Opacity = 0;
            if (progress is null)
            {
                band.Opacity = 1;
                face?.SetValue(Border.BackgroundProperty, Warm());
                if (label is not null) label.Effect = glowText;   // the name glows while it waits, as a lit mode
                if (moving && sameKind) return;
                double w = Math.Max(1, host.ActualWidth);
                band.Width = w * 0.4;
                if (still)
                {
                    slide.X = w * 0.3;   // the band rests in the middle
                    return;
                }

                moving = true;
                slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-band.Width, w, new Duration(BandTime))
                {
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                });
                return;
            }

            StopBand();
        }

        private void StopBand()
        {
            band.Opacity = 0;
            face?.ClearValue(Border.BackgroundProperty);
            if (label is not null) label.Effect = null;
            if (!moving) return;
            moving = false;
            slide.BeginAnimation(TranslateTransform.XProperty, null);
        }

        // the waiting Build of the mock: in place of the chosen fill, the accent from 0.42 at the top to 0.16 at the bottom over the plain segment back
        private Brush Warm()
        {
            Brush under = face?.TryFindResource("BarSegmentBack") as Brush ?? Brushes.Black;
            DrawingGroup layers = new();
            Rect all = new(0, 0, 1, 1);
            layers.Children.Add(new GeometryDrawing(under, null, new RectangleGeometry(all)));
            LinearGradientBrush tint = new(Color.FromArgb(0x6B, pink.R, pink.G, pink.B), Color.FromArgb(0x29, pink.R, pink.G, pink.B), 90);
            layers.Children.Add(new GeometryDrawing(tint, null, new RectangleGeometry(all)));
            return Frozen(new DrawingBrush(layers) { Stretch = Stretch.Fill });
        }

        private static T Frozen<T>(T freezable) where T : Freezable
        {
            freezable.Freeze();
            return freezable;
        }
    }
}
