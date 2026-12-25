using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The play lights on the board (a port of web/app/play-fx.js and web/styles/play-fx.css): while the song plays, the blocks that sound glow in neon, each kind with its own motion
/// (drums beat, a bass breathes slowly, notes flicker, a filter sweeps, a reverb rings, dynamics squash, a mixer merges, the master glows), and the lines between them run in the
/// direction of the signal. It lies over the board and takes no input. The lit set changes at most every eighth of a bar (<see cref="Show"/>); between those moments the layer
/// draws every light itself in one pass (one element, cached frozen pens and brushes, a cut-out of the cards for the wires), at most 30 times a second while something is lit,
/// instead of one WPF animation per rectangle and line. With "reduce motion" in Windows the lights stand still.
/// </summary>
public sealed class BoardLightsLayer : FrameworkElement
{
    private static readonly Color Cyan = StudioTheme.Rgb(0x2D, 0xE2, 0xFF);
    private static readonly Color Magenta = StudioTheme.Rgb(0xFF, 0x4F, 0xD8);
    private static readonly Color Violet = StudioTheme.Rgb(0x9B, 0x7B, 0xFF);
    private static readonly Color Amber = StudioTheme.Rgb(0xFF, 0xB3, 0x47);
    private static readonly Color Green = StudioTheme.Rgb(0x4D, 0xFF, 0xB0);
    private static readonly long FrameTicks = Stopwatch.Frequency / 30;
    private static readonly LinearGradientBrush Neon = MakeNeon();
    private static readonly Dictionary<(Color, double), SolidColorBrush> Brushes = [];

    private readonly Dictionary<string, Glow> glows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Wire> lines = new(StringComparer.Ordinal);
    private string[] blocks = [];
    private BlockGraphView? board;
    private double beat = 0.5;
    private bool motion = true;
    private bool hooked;
    private long lastDraw;
    private List<Rect> clipRects = [];
    private List<Rect> nextRects = [];
    private Geometry? wireClip;
    private MatrixTransform? place;
    private bool stale = true;   // the board drew again or the lit set changed: the cut-out, the transform and the curves are read again before the next draw
    private int stamp;

    /// <summary>Initializes a new instance of the <see cref="BoardLightsLayer"/> class.</summary>
    public BoardLightsLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => Clock();   // a tab behind another one, or a song that was closed while it played: no frames for lights nobody sees
    }

    /// <summary>Gets a value indicating whether the layer follows the frames of the screen now (for a test).</summary>
    internal bool FollowsFrames => hooked;

    /// <summary>Gets the blocks that are lit now (for a test and a picture).</summary>
    public IReadOnlyCollection<string> LitBlocks => glows.Keys;

    /// <summary>Gets the links that are lit now (their keys).</summary>
    public IReadOnlyCollection<string> LitLinks => lines.Keys;

    /// <summary>Follows a board: after each of its draws the lights take the place of the cards and lines again.</summary>
    /// <param name="view">The board.</param>
    public void Follow(BlockGraphView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (board is not null) board.Drawn -= Place;
        board = view;
        board.Drawn += Place;
    }

    /// <summary>Draws the lights a number of times into a drawing (the layer's own drawing code, not the screen) and gives the average and longest time in ms (a measurement).</summary>
    /// <param name="frames">How many times.</param>
    /// <returns>The average and the longest time.</returns>
    internal (double Average, double Longest) MeasureFrames(int frames)
    {
        double total = 0, longest = 0;
        for (int i = 0; i < frames; i++)
        {
            stale = true;
            long start = Stopwatch.GetTimestamp();
            DrawingVisual visual = new();
            using (DrawingContext dc = visual.RenderOpen()) OnRender(dc);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            total += ms;
            longest = Math.Max(longest, ms);
        }

        return (total / Math.Max(1, frames), longest);
    }

    /// <summary>Puts every light out.</summary>
    public void Clear()
    {
        glows.Clear();
        lines.Clear();
        Unhook();
        InvalidateVisual();
    }

    /// <summary>Shows what is lit: new lights start in step with the music, lights that are no longer lit go out, the others only follow their level.</summary>
    /// <param name="lit">The lit blocks and links.</param>
    /// <param name="links">The links of the song (the lit ones are drawn).</param>
    /// <param name="types">The type of every block (for its kind of motion).</param>
    /// <param name="levels">The level (0 to 1) of the blocks whose own sound is known.</param>
    /// <param name="beatSeconds">One beat in seconds.</param>
    /// <param name="phaseSeconds">The playback time, so a new motion starts in step with the beat.</param>
    public void Show(
        ActivityState lit,
        IReadOnlyList<ActivityLink> links,
        IReadOnlyDictionary<string, string> types,
        IReadOnlyDictionary<string, double> levels,
        double beatSeconds,
        double phaseSeconds)
    {
        ArgumentNullException.ThrowIfNull(lit);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(levels);
        if (Math.Abs(beatSeconds - beat) > 1e-6)
        {
            glows.Clear();   // another tempo: every motion starts again at the new speed
            lines.Clear();
            beat = Math.Max(0.05, beatSeconds);
        }

        blocks = [.. types.Keys];
        stale = true;
        motion = SystemParameters.ClientAreaAnimation;
        double phase = beat * 8 > 0 ? phaseSeconds % (beat * 8) : 0;   // every motion repeats in 1, 2, 4 or 8 beats: one phase keeps them all in step
        long now = Stopwatch.GetTimestamp();
        foreach (string gone in glows.Keys.Where(id => !lit.Nodes.Contains(id)).ToList()) glows.Remove(gone);
        foreach (string id in lit.Nodes)
        {
            if (!glows.TryGetValue(id, out Glow? glow)) glows[id] = glow = new Glow(BlockActivity.FxKind(types.GetValueOrDefault(id, string.Empty)), now - (long)(phase * Stopwatch.Frequency));
            glow.SetLevel(levels.TryGetValue(id, out double level) ? level : 0.5);
        }

        Dictionary<string, ActivityLink> byKey = links.GroupBy(l => l.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (string gone in lines.Keys.Where(k => !lit.Links.Contains(k)).ToList()) lines.Remove(gone);
        foreach (string key in lit.Links)
        {
            if (lines.ContainsKey(key) || !byKey.TryGetValue(key, out ActivityLink? link)) continue;   // a note-reference line has no curve on this board
            lines[key] = new Wire(link, levels.TryGetValue(link.From, out double level) ? level : 0.4, now);
        }

        Clock();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        long start = Stopwatch.GetTimestamp();
        try
        {
            RenderLights(dc);
        }
        finally
        {
            RenderTrace.Note("lights", start);
        }
    }

    private void RenderLights(DrawingContext dc)
    {
        if (board is null || glows.Count + lines.Count == 0) return;
        long now = Stopwatch.GetTimestamp();
        Refresh();
        if (place is null) return;
        dc.PushTransform(place);
        if (lines.Count > 0)
        {
            Geometry? clip = wireClip;
            if (clip is not null) dc.PushClip(clip);
            foreach (Wire wire in lines.Values)
            {
                if (wire.CurveAt(board, stamp) is not { } curve) continue;
                double seconds = (double)(now - wire.Start) / Stopwatch.Frequency;
                dc.DrawGeometry(null, wire.PenAt(motion ? seconds / (beat * 1.4) % 1 : 0), curve);
            }

            if (clip is not null) dc.Pop();
        }

        foreach ((string id, Glow glow) in glows)
        {
            if (board.CardRect(id) is not { } r) continue;
            glow.Draw(dc, r, (double)(now - glow.Start) / Stopwatch.Frequency, beat, motion);
        }

        dc.Pop();
    }

    // the lights take the place of the cards and lines as the board draws them now
    private void Place()
    {
        stale = true;
        InvalidateVisual();
    }

    // what only changes when the board draws again or the lit set changes, read once then and not on every frame (perf review: the frames of the lights made a cut-out
    // of every card, a transform and a curve per wire 30 times a second while a song played)
    private void Refresh()
    {
        if (!stale || board is null) return;
        stale = false;
        stamp++;
        Matrix matrix = board.BoardTransform;
        if (place is null || place.Matrix != matrix)
        {
            place = new MatrixTransform(matrix);
            place.Freeze();
        }

        nextRects.Clear();
        foreach (string id in blocks)
        {
            if (board.CardRect(id) is { } r) nextRects.Add(r);
        }

        if (wireClip is not null && SameRects(nextRects, clipRects)) return;
        (clipRects, nextRects) = (nextRects, clipRects);
        wireClip = WireClip(clipRects);
    }

    private static bool SameRects(List<Rect> a, List<Rect> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i]) return false;
        }

        return true;
    }

    /// <summary>
    /// The wires pass under the cards as the board's own lines do: everything but the cards (with their round corners). Made once per change of the cards as a frozen
    /// path, so a frame does not combine the geometries again.
    /// </summary>
    /// <param name="cards">The cards in board coordinates.</param>
    /// <returns>The cut-out.</returns>
    internal static Geometry WireClip(IReadOnlyList<Rect> cards)
    {
        GeometryGroup group = new();
        foreach (Rect r in cards) group.Children.Add(new RectangleGeometry(r, 6, 6));
        Geometry cut = Geometry.Combine(new RectangleGeometry(new Rect(-1e6, -1e6, 2e6, 2e6)), group, GeometryCombineMode.Exclude, null, 0.01, ToleranceType.Absolute);
        cut.Freeze();
        return cut;
    }

    // the frames of the screen are followed only while something is lit and in view: a handler that stays on keeps the window drawing for ever
    private void Clock()
    {
        if (IsVisible && motion && glows.Count + lines.Count > 0) Hook();
        else Unhook();
    }

    private void Hook()
    {
        if (hooked) return;
        hooked = true;
        CompositionTarget.Rendering += Frame;
    }

    private void Unhook()
    {
        if (!hooked) return;
        hooked = false;
        CompositionTarget.Rendering -= Frame;
    }

    // one clock for every light: at most 30 draws a second
    private void Frame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        if (now - lastDraw < FrameTicks) return;
        lastDraw = now;
        InvalidateVisual();
    }

    private static Color ColourOf(string kind) => kind switch
    {
        "low" or "master" => Magenta,
        "echo" or "merge" => Violet,
        "squash" => Amber,
        "wave" => Green,
        _ => Cyan,
    };

    private static SolidColorBrush Brush(Color c, double alpha)
    {
        if (Brushes.TryGetValue((c, alpha), out SolidColorBrush? known)) return known;
        SolidColorBrush brush = new(Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B));
        brush.Freeze();
        return Brushes[(c, alpha)] = brush;
    }

    private static LinearGradientBrush MakeNeon()
    {
        LinearGradientBrush neon = new(Cyan, Magenta, 0);
        neon.Freeze();
        return neon;
    }

    private static double Ease(double p) => 1 - Math.Pow(1 - p, 3);   // CubicEase, ease out

    private static double Lerp(double a, double b, double p) => a + ((b - a) * p);

    /// <summary>A lit line: a dashed neon stroke from cyan to magenta that runs from the output to the input at the speed of the beat.</summary>
    private sealed class Wire
    {
        private const int Steps = 24;
        private readonly Pen?[] pens = new Pen?[Steps];
        private Geometry? curve;
        private int curveStamp = -1;

        public Wire(ActivityLink link, double level, long start)
        {
            Link = link;
            Start = start;
            Thickness = 2.5 + (Math.Clamp(level, 0, 1) * 2.5);
        }

        public ActivityLink Link { get; }

        public long Start { get; }

        public double Thickness { get; }

        // the curve as the board draws it now, read again only after the board drew again
        public Geometry? CurveAt(BlockGraphView board, int stamp)
        {
            if (curveStamp == stamp) return curve;
            curveStamp = stamp;
            return curve = board.LinkCurve(Link.From, Link.Output, Link.To, Link.Input);
        }

        // the dash runs one period (24 / thickness thicknesses) in 1.4 beats: the position within it is stepped in 24 frozen pens
        public Pen PenAt(double fraction)
        {
            int step = Math.Clamp((int)(fraction * Steps), 0, Steps - 1);
            if (pens[step] is { } known) return known;
            double period = 24 / Thickness;
            Pen pen = new(Neon, Thickness)
            {
                DashStyle = new DashStyle([14 / Thickness, 10 / Thickness], -(step * period / Steps)),
                DashCap = PenLineCap.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            pen.Freeze();
            return pens[step] = pen;
        }
    }

    /// <summary>The light of one card: three soft rings round its edge in the colour of its kind, a motion of its kind, and for some kinds a sweep or an echo ring.</summary>
    private sealed class Glow
    {
        private static readonly double[] Flicker = [1, 0.45, 0.9, 0.4, 1, 0.55, 0.95, 0.4];
        private readonly string kind;
        private readonly Color colour;
        private readonly bool heavy;
        private readonly Pen edge;
        private readonly double edgeInflate;
        private readonly LinearGradientBrush? band;
        private readonly TranslateTransform? move;
        private readonly Pen? ring;
        private readonly ScaleTransform? grow;
        private Pen near = null!;
        private Pen far = null!;
        private double nearInflate;
        private double farInflate;

        public Glow(string kind, long start)
        {
            this.kind = kind;
            Start = start;
            colour = ColourOf(kind);
            heavy = kind is "low" or "master" or "merge";
            double t = heavy ? 2.5 : 1.5;
            edge = new Pen(Brush(colour, 0.95), t);
            edge.Freeze();
            edgeInflate = 3 - (t / 2);   // the old rectangle had a margin of -3 and its stroke inside it
            if (kind == "sweep")
            {
                band = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0.5),
                    EndPoint = new Point(1, 0.5),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(0, colour.R, colour.G, colour.B), 0.35),
                        new GradientStop(Color.FromArgb(0x70, colour.R, colour.G, colour.B), 0.5),
                        new GradientStop(Color.FromArgb(0, colour.R, colour.G, colour.B), 0.65),
                    },
                };
                move = new TranslateTransform();
                band.RelativeTransform = move;
            }

            if (kind == "echo")
            {
                ring = new Pen(Brush(colour, 0.8), 1.5);
                ring.Freeze();
                grow = new ScaleTransform();
            }

            SetLevel(0.5);
        }

        public long Start { get; }

        /// <summary>How strong the glow is: its own loudness (0 to 1).</summary>
        /// <param name="level">The level, 0 to 1.</param>
        public void SetLevel(double level)
        {
            double l = Math.Clamp(level, 0, 1);
            double reach = (heavy ? 6 : 4) + (l * 8);
            double nearT = 3 + (l * 3);
            nearInflate = 3;           // margin -(3 + nearT/2), less half of its own stroke
            farInflate = 3 + nearT;    // margin -(3 + nearT + reach/2), less half of its own stroke
            near = new Pen(Brush(colour, 0.35), nearT);
            near.Freeze();
            far = new Pen(Brush(colour, 0.14), reach);
            far.Freeze();
        }

        public void Draw(DrawingContext dc, Rect card, double seconds, double beat, bool motion)
        {
            dc.PushOpacity(motion ? OpacityAt(seconds, beat) : 0.9);
            dc.DrawRoundedRectangle(null, far, Inflate(card, farInflate), 10, 10);
            dc.DrawRoundedRectangle(null, near, Inflate(card, nearInflate), 8, 8);
            dc.DrawRoundedRectangle(null, edge, Inflate(card, edgeInflate), 6, 6);
            if (band is not null)
            {
                if (motion) move!.X = Lerp(-0.8, 0.8, seconds / (beat * 4) % 1);
                dc.DrawRoundedRectangle(band, null, card, 6, 6);
            }

            if (ring is not null && motion)
            {
                double p = seconds / (beat * 2) % 1;
                grow!.ScaleX = Lerp(1, 1.14, p);
                grow.ScaleY = Lerp(1, 1.3, p);
                grow.CenterX = card.X + (card.Width / 2);
                grow.CenterY = card.Y + (card.Height / 2);
                dc.PushTransform(grow);
                dc.PushOpacity(Lerp(0.8, 0, p));
                dc.DrawRoundedRectangle(null, ring, Inflate(card, 0.75), 6, 6);
                dc.Pop();
                dc.Pop();
            }

            dc.Pop();
        }

        private static Rect Inflate(Rect r, double by) => new(r.X - by, r.Y - by, r.Width + (2 * by), r.Height + (2 * by));

        // the motion of a kind, as in play-fx.css (breathe, hit, flicker, squash), at the time since the light started (it started at the phase of the music)
        private double OpacityAt(double t, double beat)
        {
            double Breathe(double beats)
            {
                double p = t / (beat * beats / 2) % 2;
                return Lerp(0.5, 1, p <= 1 ? p : 2 - p);
            }

            double Hit(double beats, double low) => Lerp(1, low, Ease(t / (beat * beats) % 1));
            switch (kind)
            {
                case "pulse": return Hit(1, 0.35);
                case "master": return Hit(4, 0.55);
                case "low": case "merge": return Breathe(2);
                case "wave": return Breathe(8);
                case "note":
                    return Flicker[(int)(t / (beat * 2) % 1 * 8) % 8];

                case "squash":
                    {
                        double p = t / beat % 1;
                        return p < 0.3 ? Lerp(1, 0.4, p / 0.3) : Lerp(0.4, 1, (p - 0.3) / 0.7);
                    }

                default: return Breathe(4);
            }
        }
    }
}
