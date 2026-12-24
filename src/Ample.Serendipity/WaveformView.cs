using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The player strip under the transport bar: the waveform of the song with the bars along it, the play position and the loop region. A click or a drag
/// scrubs (it asks to play from that moment); Shift and a drag chooses a region to play in a loop, snapped to beats (hold Alt for no snapping); the edges of a region
/// can be dragged to move its start or its end (Alt again for fine moves); a right click clears the region. Ctrl and the wheel zoom around the mouse, the wheel scrolls;
/// while zoomed in, a minimap of the whole song along the bottom shows and moves the view (a double click on it shows the whole song again). While the song plays the view
/// turns the page to keep the play position in sight. It only draws and reports: the window plays, loops and remembers.
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
    // the FL look (owner, 2026-12-14): the shape lighter at its edges and darker at the middle line, the part not yet played dim, the played part bright with
    // a light outline, and a handle on the play position
    private static readonly Brush Wave = FrozenGradient(StudioTheme.Rgb(0x9C, 0xF2, 0xE0), StudioTheme.Rgb(0x2E, 0x8F, 0x7E), 1);
    private static readonly Brush WaveDim = FrozenGradient(StudioTheme.Rgb(0x9C, 0xF2, 0xE0), StudioTheme.Rgb(0x2E, 0x8F, 0x7E), 0.4);
    private static readonly Pen WaveEdge = FrozenPen(new SolidColorBrush(StudioTheme.Rgb(0xC8, 0xFF, 0xF2)), 0.75);
    private static readonly Brush HandleBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
    private static readonly Geometry Handle = FrozenGeometry(Geometry.Parse("M -6,0 L 6,0 L 0,8 Z"));
    private static readonly Brush MapWave = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x3A, 0x8F, 0x7E)));
    private static readonly Brush MapBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x14, 0x14, 0x15)));
    private static readonly Brush MapWindow = Frozen(new SolidColorBrush(StudioTheme.Argb(0x40, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush RegionFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x30, 0xFF, 0xB9, 0x00)));
    private static readonly Brush DraftFill = Frozen(new SolidColorBrush(StudioTheme.Argb(0x24, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CaptionBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xE5, 0xA0, 0x00)));
    private static readonly Brush Muted = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
    private static readonly Pen BarPen = FrozenPen(new SolidColorBrush(StudioTheme.Rgb(0x33, 0x33, 0x37)), 1);
    private static readonly Pen HeadPen = FrozenPen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 1.5);
    private static readonly Pen MapHeadPen = FrozenPen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 1);
    private static readonly Pen RegionPen = FrozenPen(new SolidColorBrush(StudioTheme.Rgb(0xE5, 0xA0, 0x00)), 2);
    private const double RulerHeight = 14;
    private const double MapHeight = 14;
    private const double ZoomStep = 1.25;

    private enum Drag
    {
        None,
        Scrub,
        Choose,
        MoveStart,
        MoveEnd,
        Map,
    }

    private WavePeaks? peaks;
    private WavePyramid? pyramid;
    private double solidPart = 1, readPart = 1;   // how far the take was read before the last part came, and now
    private Brush? freshWave, freshMap;
    private WaveZoom zoom;
    private (WaveZoom Zoom, double Width, double Top, double Height, int Level)? waveKey;
    private StreamGeometry? waveShape;   // the visible part, in pixels; made again only when the view or the size changes
    private (double Width, double Top, double Height)? mapKey;
    private StreamGeometry? mapShape;
    private double tempo = 120, beatsPerBar = 4;
    private ProjectInfo? map;   // the composition line of a song whose tempo or meter changes, or null
    private double position;          // seconds
    private PlayRegion? region;
    private Drag drag;
    private double pressedSeconds;    // the moment of the press (the fixed end of a new region)
    private PlayRegion? draft;

    /// <summary>Raised while the person scrubs: the moment (seconds) to play from.</summary>
    public event Action<double>? SeekRequested;

    /// <summary>Raised when a region is chosen or one of its edges was moved: the region to play in a loop.</summary>
    public event Action<PlayRegion>? RegionChosen;

    /// <summary>Raised when the region is cleared with a right click.</summary>
    public event Action? RegionCleared;

    /// <summary>Gets the length of the audio in seconds, or 0 when there is no waveform.</summary>
    public double Seconds => peaks?.Seconds ?? 0;

    /// <summary>Gets the region that is shown, or null.</summary>
    public PlayRegion? Region => region;

    /// <summary>Gets or sets the caption at the right of the ruler (what the strip shows when it is not the whole song), or null.</summary>
    public string? Caption
    {
        get => caption;
        set
        {
            caption = value;
            InvalidateVisual();
        }
    }

    private string? caption;

    /// <summary>Gets the part of the song that is shown.</summary>
    public WaveZoom View => zoom;

    /// <summary>Shows the waveform of a song (null for none) with its composition line, which tells where its bars are.</summary>
    /// <param name="waveform">The waveform, or null.</param>
    /// <param name="project">The composition line, or null.</param>
    public void Show(WavePeaks? waveform, ProjectInfo? project)
    {
        Show(waveform, project?.Tempo ?? 120, project?.BeatsPerBar ?? 4);
        map = SongPlaces.Changes(project) ? project : null;
    }

    /// <summary>Shows the waveform of a song (null for none) with the timing that tells where its bars are. A new build of the same length keeps the zoom.</summary>
    /// <param name="waveform">The waveform of the master, or null.</param>
    /// <param name="tempoBpm">Beats per minute.</param>
    /// <param name="beatsInBar">Beats in a bar.</param>
    public void Show(WavePeaks? waveform, double tempoBpm, double beatsInBar)
    {
        bool sameLength = peaks is not null && waveform is not null && Math.Abs(peaks.Seconds - waveform.Seconds) < 0.01;
        peaks = waveform;
        pyramid = waveform is { Columns: >= 2 } ? new WavePyramid(waveform) : null;
        // the part that is new since the last call fades in: a take that is still being read grows softly instead of in hard steps
        double read = waveform?.ReadPart ?? 1;
        solidPart = pyramid is null || !sameLength || read < readPart ? 0 : readPart;
        readPart = pyramid is null ? 1 : read;
        freshWave = readPart > solidPart ? Fading(WaveDim) : null;
        freshMap = readPart > solidPart ? Fading(MapWave) : null;
        zoom = sameLength ? zoom.Clamp(Seconds) : WaveZoom.All(Seconds);
        waveKey = null;
        mapKey = null;
        tempo = tempoBpm > 0 ? tempoBpm : 120;
        beatsPerBar = beatsInBar > 0 ? beatsInBar : 4;
        map = null;
        if (waveform is null) region = null;
        InvalidateVisual();
    }

    /// <summary>Shows a part of the song (held inside it).</summary>
    /// <param name="view">The part.</param>
    public void ZoomTo(WaveZoom view)
    {
        zoom = view.Clamp(Seconds);
        InvalidateVisual();
    }

    /// <summary>Moves the play position (seconds); the view turns the page when the position leaves it. Nothing is redrawn when it stays on the same pixel.</summary>
    /// <param name="seconds">The position.</param>
    public void SetPosition(double seconds)
    {
        double before = X(position);
        position = seconds;
        WaveZoom followed = drag == Drag.None ? zoom.Follow(seconds, Seconds) : zoom;
        if (followed != zoom)
        {
            zoom = followed;
            InvalidateVisual();
            return;
        }

        if (Math.Abs(X(position) - before) >= 0.5) DrawPlay();   // playing moves only the play layer, the strip itself is not drawn again
    }

    /// <summary>Shows a loop range of whole bars (null for none) without reporting it.</summary>
    /// <param name="range">The region in bars.</param>
    public void SetLoop(LoopRange? range) => SetRegion(range is not { } r ? null : map is null ? PlayRegion.FromBars(r, tempo, beatsPerBar) : SongTime.Region(r, map));

    /// <summary>Shows a region (null for none) without reporting it.</summary>
    /// <param name="range">The region in seconds.</param>
    public void SetRegion(PlayRegion? range)
    {
        region = range;
        InvalidateVisual();
    }

    private bool MapShown => zoom.IsZoomed(Seconds) && ActualHeight > RulerHeight + MapHeight + 20;

    private double BodyBottom => Math.Max(RulerHeight, MapShown ? ActualHeight - MapHeight : ActualHeight);   // a place lower than the ruler draws no wave

    // where a moment is on the strip, and which moment a position means (through the view)
    private double X(double seconds) => zoom.XOf(seconds, ActualWidth);

    private double At(double x) => zoom.SecondsAt(x, ActualWidth);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        FullRenders++;
        double w = ActualWidth, h = ActualHeight, bottom = BodyBottom;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        double total = Seconds;
        if (peaks is null || pyramid is null || total <= 0)
        {
            DrawText(dc, "No waveform", 10, 8);
            DrawPlay();
            return;
        }

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, bottom)));
        double barSeconds = beatsPerBar * 60 / tempo;
        double LineAt(int bar0) => map is null ? bar0 * barSeconds : SongPlaces.SecondsAt(map, bar0 + 1);
        int firstBar = map is null ? (int)Math.Floor(zoom.Start / barSeconds) : (int)Math.Floor(SongPlaces.BarsAt(map, Math.Max(0, zoom.Start))) - 1;
        double barPixels = (map is null ? barSeconds : LineAt(firstBar + 1) - LineAt(firstBar)) / zoom.Span * w;
        int every = WaveGeometry.LabelEvery(barPixels, 34);
        if (barPixels >= 3)
        {
            // only the bars in view: the work is the width of the strip, not the length of the song
            for (int bar = Math.Max(0, firstBar); LineAt(bar) <= zoom.End && LineAt(bar) < total; bar++)
            {
                double x = Math.Round(X(LineAt(bar))) + 0.5;
                dc.DrawLine(BarPen, new Point(x, bar % every == 0 ? 0 : RulerHeight - 4), new Point(x, bottom));
                if (bar % every == 0) DrawText(dc, (bar + 1).ToString(CultureInfo.InvariantCulture), x + 3, 0);
            }
        }

        if ((draft ?? region) is { } shown)
        {
            double x1 = X(shown.From), x2 = X(shown.To);
            bool chosen = draft is null || drag is Drag.MoveStart or Drag.MoveEnd;
            dc.DrawRectangle(chosen ? RegionFill : DraftFill, null, new Rect(x1, RulerHeight, Math.Max(2, x2 - x1), bottom - RulerHeight));
            if (chosen)
            {
                dc.DrawLine(RegionPen, new Point(x1, RulerHeight), new Point(x1, bottom));
                dc.DrawLine(RegionPen, new Point(x2, RulerHeight), new Point(x2, bottom));
            }
        }

        DrawRead(dc, WaveShape(w, RulerHeight + 2, bottom - RulerHeight - 4), WaveDim, freshWave, X(solidPart * Seconds), X(readPart * Seconds), RulerHeight, bottom);
        dc.Pop();
        if (caption is { Length: > 0 } text)
        {
            FormattedText label = Label(text, CaptionBrush);
            dc.DrawRectangle(Back, null, new Rect(w - label.Width - 12, 0, label.Width + 12, RulerHeight));
            dc.DrawText(label, new Point(w - label.Width - 6, 0));
        }

        if (MapShown) DrawMap(dc, w, bottom);
        DrawPlay();
    }

    /// <summary>How often the whole strip was drawn (OnRender), for the test that playing moves only the play layer.</summary>
    internal int FullRenders { get; private set; }

    // the play layer over the strip: the played part of the waveform bright, the play head with its handle, and the head on the minimap
    private readonly DrawingVisual play = new();

    /// <summary>Initializes a new instance of the <see cref="WaveformView"/> class.</summary>
    public WaveformView() => AddVisualChild(play);

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? play : throw new ArgumentOutOfRangeException(nameof(index));

    private void DrawPlay()
    {
        using DrawingContext dc = play.RenderOpen();
        double w = ActualWidth, bottom = BodyBottom, total = Seconds;
        if (peaks is null || pyramid is null || total <= 0 || w <= 0) return;
        double playedX = X(position);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, bottom)));
        if (playedX > 0)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, RulerHeight, Math.Min(w, playedX), bottom - RulerHeight)));
            dc.DrawGeometry(Wave, WaveEdge, WaveShape(w, RulerHeight + 2, bottom - RulerHeight - 4));
            dc.Pop();
        }

        dc.DrawLine(HeadPen, new Point(playedX, 0), new Point(playedX, bottom));
        dc.PushTransform(new TranslateTransform(playedX, 0));
        dc.DrawGeometry(HandleBrush, null, Handle);
        dc.Pop();
        dc.Pop();
        if (!MapShown) return;
        double head = Math.Round(Math.Clamp(position / total, 0, 1) * w) + 0.5;
        dc.DrawLine(MapHeadPen, new Point(head, bottom), new Point(head, bottom + MapHeight));
    }

    // the minimap: the whole song small, the part in view as a light window, the play position as a thin line
    private void DrawMap(DrawingContext dc, double w, double top)
    {
        double total = Seconds;
        dc.DrawRectangle(MapBack, null, new Rect(0, top, w, MapHeight));
        if (mapKey != (w, top, MapHeight) || mapShape is null)
        {
            mapShape = Shape(WaveZoom.All(total), w, top + 1, MapHeight - 2);
            mapKey = (w, top, MapHeight);
        }

        DrawRead(dc, mapShape, MapWave, freshMap, solidPart * w, readPart * w, top, top + MapHeight);
        double x1 = zoom.Start / total * w, x2 = zoom.End / total * w;
        dc.DrawRectangle(MapWindow, null, new Rect(x1, top, Math.Max(3, x2 - x1), MapHeight));   // its head is on the play layer
    }

    private static Brush Fading(Brush plain)
    {
        Brush brush = plain.Clone();
        brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(0, plain.Opacity, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.HoldEnd });
        return brush;
    }

    // the part that was read before with the plain fill, the new part with the fill that fades in (a brush animation: no extra redraws)
    private static void DrawRead(DrawingContext dc, Geometry shape, Brush plain, Brush? fresh, double solidX, double readX, double top, double bottom)
    {
        if (fresh is null)
        {
            dc.DrawGeometry(plain, null, shape);
            return;
        }

        dc.PushClip(new RectangleGeometry(new Rect(-1e6, top, Math.Max(0, solidX + 1e6), bottom - top)));
        dc.DrawGeometry(plain, null, shape);
        dc.Pop();
        if (readX <= solidX) return;
        dc.PushClip(new RectangleGeometry(new Rect(solidX, top, readX - solidX, bottom - top)));
        dc.DrawGeometry(fresh, null, shape);
        dc.Pop();
    }

    private StreamGeometry WaveShape(double w, double top, double height)
    {
        int level = pyramid!.LevelFor(zoom.Span, w);
        if (waveKey != (zoom, w, top, height, level) || waveShape is null)
        {
            waveShape = Shape(zoom, w, top, height);
            waveKey = (zoom, w, top, height, level);
        }

        return waveShape;
    }

    // the outline of the columns of the right level that are in view, in pixels: at most a few points per pixel of width
    private StreamGeometry Shape(WaveZoom view, double w, double top, double height)
    {
        StreamGeometry shape = new();
        if (pyramid is not { } p || w <= 0 || view.Span <= 0)
        {
            shape.Freeze();
            return shape;
        }

        (float[] min, float[] max) = p.Level(p.LevelFor(view.Span, w));
        int n = min.Length;
        double columnSeconds = p.Seconds / n, middle = top + height / 2, half = height / 2;
        int first = Math.Clamp((int)Math.Floor(view.Start / columnSeconds) - 1, 0, n - 1);
        int last = Math.Clamp((int)Math.Ceiling(view.End / columnSeconds) + 1, first, n - 1);
        using (StreamGeometryContext g = shape.Open())
        {
            double ColumnX(int i) => view.XOf((i + 0.5) * columnSeconds, w);
            g.BeginFigure(new Point(ColumnX(first), middle - max[first] * half), true, true);
            for (int i = first + 1; i <= last; i++) g.LineTo(new Point(ColumnX(i), middle - max[i] * half), true, false);
            for (int i = last; i >= first; i--) g.LineTo(new Point(ColumnX(i), middle - min[i] * half), true, false);
        }

        shape.Freeze();
        return shape;
    }

    private void DrawText(DrawingContext dc, string text, double x, double y) => dc.DrawText(Label(text, Muted), new Point(x, y));

    private FormattedText Label(string text, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static bool Free => (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

    private double SnappedAt(double x) =>
        Math.Clamp(map is null || Free ? WaveGeometry.Snap(At(x), tempo, Free) : SongTime.NearestBeat(map, At(x)), 0, Seconds);

    private int EdgeUnder(double x) => region is { } r ? WaveGeometry.EdgeAt(x, X(r.From), X(r.To)) : 0;

    private bool OnMap(Point p) => MapShown && p.Y >= BodyBottom;

    private void MapTo(double x)
    {
        zoom = zoom.CentreOn(Math.Clamp(x / Math.Max(1, ActualWidth), 0, 1) * Seconds, Seconds);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Seconds <= 0) return;
        double notches = e.Delta / 120.0;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            zoom = zoom.ZoomAround(Math.Pow(ZoomStep, notches), At(e.GetPosition(this).X), Seconds);
        }
        else
        {
            zoom = zoom.ScrollBy(-notches * zoom.Span / 10, Seconds);   // the wheel down moves later, as in a DAW
        }

        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        if (Seconds <= 0) return;
        Point at = e.GetPosition(this);
        if (OnMap(at))
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2) zoom = WaveZoom.All(Seconds);   // the whole song again
            else
            {
                drag = Drag.Map;
                MapTo(at.X);
                CaptureMouse();
            }

            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            if (region is not null) RegionCleared?.Invoke();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;
        double x = at.X;
        int edge = EdgeUnder(x);
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            drag = Drag.Choose;
            pressedSeconds = SnappedAt(x);
            draft = null;
        }
        else if (edge != 0)
        {
            drag = edge < 0 ? Drag.MoveStart : Drag.MoveEnd;   // an edge of the region: move it
            draft = region;
        }
        else
        {
            drag = Drag.Scrub;
            SeekRequested?.Invoke(At(x));
        }

        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point at = e.GetPosition(this);
        double x = at.X;
        if (drag == Drag.None)
        {
            Cursor = Seconds > 0 && !OnMap(at) && EdgeUnder(x) != 0 ? Cursors.SizeWE : null;
            return;
        }

        switch (drag)
        {
            case Drag.Map:
                MapTo(x);
                return;
            case Drag.Scrub:
                SeekRequested?.Invoke(At(x));
                break;
            case Drag.Choose:
                draft = PlayRegion.Of(pressedSeconds, SnappedAt(x), Seconds);
                break;
            case Drag.MoveStart when region is { } r:
                draft = PlayRegion.Of(Math.Min(SnappedAt(x), r.To - PlayRegion.MinSeconds), r.To, Seconds) ?? draft;
                break;
            case Drag.MoveEnd when region is { } r:
                draft = PlayRegion.Of(r.From, Math.Max(SnappedAt(x), r.From + PlayRegion.MinSeconds), Seconds) ?? draft;
                break;
        }

        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || drag == Drag.None) return;
        Drag was = drag;
        PlayRegion? made = draft;
        drag = Drag.None;
        draft = null;
        ReleaseMouseCapture();
        if (was is Drag.Choose or Drag.MoveStart or Drag.MoveEnd && made is { } chosen)
        {
            region = chosen;
            RegionChosen?.Invoke(chosen);
        }

        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (drag == Drag.None) return;
        drag = Drag.None;   // capture taken away mid-drag: the region that was being drawn is dropped
        draft = null;
        InvalidateVisual();
    }

    private static Brush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Brush FrozenGradient(Color edge, Color middle, double opacity)
    {
        LinearGradientBrush brush = new(
            new GradientStopCollection { new(edge, 0), new(middle, 0.5), new(edge, 1) }, new Point(0, 0), new Point(0, 1))
        { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    private static Geometry FrozenGeometry(Geometry geometry)
    {
        geometry.Freeze();
        return geometry;
    }

    private static Pen FrozenPen(Brush brush, double thickness)
    {
        Pen pen = new(brush, thickness);
        pen.Freeze();
        return pen;
    }
}
