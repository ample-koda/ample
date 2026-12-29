using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// What Koda looks at, drawn as neon lines from Koda's head to the thing (plan/pet/README.md, <c>web/app/koda-gaze.js</c>): a teal line to the block or the selected code Koda is asked
/// about, which stays while the bubble is open and fades when it closes, and thin pink lines that glance at the blocks the assistant reads while Koda thinks and fade by themselves.
/// The lines hang like cords and sway (<see cref="KodaStrand"/>), the dashes flow toward the end, and the end pulses. A layer over the whole window that never takes a click; the frame
/// loop runs only while there is a line.
/// </summary>
public sealed class KodaGaze : FrameworkElement
{
    private static readonly Color LookColor = Color.FromRgb(0x2F, 0xF3, 0xD6);
    private static readonly Color GlanceColor = Color.FromRgb(0xFF, 0x4F, 0xD8);

    private readonly List<Line> lines = [];
    private readonly Stopwatch clock = new();
    private double last;
    private bool running;

    public KodaGaze()
    {
        IsHitTestVisible = false;
        Focusable = false;
        System.Windows.Automation.AutomationProperties.SetName(this, "Koda lines");
        IsVisibleChanged += (_, _) => Clock();   // a window that closes while Koda looks at something: no frames for lines nobody sees
    }

    /// <summary>Gets or sets where Koda's head is, in the coordinates of this layer (null while Koda is not shown).</summary>
    public Func<Point?>? Head { get; set; }

    /// <summary>Gets the number of lines (a test, and whether the loop runs).</summary>
    public int Count => lines.Count;

    /// <summary>Gets the lines that are drawn now, with their kind and their two ends (for a test).</summary>
    public IReadOnlyList<(string Kind, Point From, Point To, double Opacity)> Drawn => [.. lines.Where(l => l.Shown).Select(l => (l.Kind, l.A, l.B, l.Alpha))];

    /// <summary>Koda looks at something: one line that stays while <paramref name="alive"/> holds (the line before it fades).</summary>
    /// <param name="target">Where the thing is in this layer, or null while it is out of sight (the line waits, invisible).</param>
    /// <param name="alive">Whether Koda still looks at it.</param>
    public void Look(Func<Rect?> target, Func<bool> alive)
    {
        foreach (Line old in lines.Where(l => l.Kind == "look")) old.Dying = true;
        Add(new Line("look", target, alive, 0));
    }

    /// <summary>The line that follows the pointer while Koda is aimed: the lines to what Koda looks at stay beside it.</summary>
    /// <param name="target">Where the pointer is in this layer.</param>
    /// <param name="alive">Whether the aim goes on.</param>
    public void Aim(Func<Rect?> target, Func<bool> alive) => Add(new Line("aim", target, alive, 0));

    /// <summary>Koda looks at one more thing: a line next to the ones that are there (Ctrl+Shift, or several things chosen together).</summary>
    /// <param name="target">Where the thing is in this layer, or null while it is out of sight.</param>
    /// <param name="alive">Whether Koda still looks at it.</param>
    public void LookAlso(Func<Rect?> target, Func<bool> alive)
    {
        if (lines.Count(l => l.Kind == "look" && !l.Dying) >= KodaItems.Most) return;
        Add(new Line("look", target, alive, 0));
    }

    /// <summary>Gets how many things Koda looks at with a line that stays.</summary>
    public int Looks => lines.Count(l => l.Kind == "look" && !l.Dying);

    /// <summary>Koda glances at something while it thinks: a thin line that fades by itself after <paramref name="lifeMs"/>.</summary>
    public void Glance(Func<Rect?> target, double lifeMs = 2400)
    {
        if (lines.Count(l => l.Kind == "glance" && !l.Dying) >= 6) return;   // a few at a time, never a web of lines
        Add(new Line("glance", target, null, lifeMs));
    }

    /// <summary>Every line fades.</summary>
    public void Clear()
    {
        foreach (Line line in lines) line.Dying = true;
    }

    /// <summary>Advances the lines by a time step in milliseconds without the screen clock (a test).</summary>
    public void Advance(double dt) => Step(dt);

    private void Add(Line line)
    {
        lines.Add(line);
        Clock();
    }

    // the frames of the screen are followed only while there is a line and the layer is in view
    private void Clock()
    {
        bool wanted = IsVisible && lines.Count > 0;
        if (wanted == running) return;
        running = wanted;
        if (wanted)
        {
            clock.Restart();
            last = 0;
            CompositionTarget.Rendering += Frame;
        }
        else
        {
            CompositionTarget.Rendering -= Frame;
        }
    }

    private void Frame(object? sender, EventArgs e)
    {
        double now = clock.Elapsed.TotalMilliseconds;
        double dt = Math.Min(64, now - last);
        last = now;
        Step(dt);
        Clock();
        InvalidateVisual();
    }

    private void Step(double dt)
    {
        Point? head = Head?.Invoke();
        bool still = !SystemParameters.ClientAreaAnimation;
        foreach (Line s in lines.ToList())
        {
            if (s.Alive is { } alive && !alive()) s.Dying = true;
            Rect? to = head is null ? null : s.Target();
            s.Away = head is null || to is null;
            s.Age += dt;
            if (s.Kind == "glance")
            {
                s.Life -= dt;
                if (s.Life <= 0) s.Dying = true;
            }

            s.Alpha = s.Dying || s.Away ? s.Alpha - (dt / (s.Kind == "glance" ? 500 : 450)) : Math.Min(1, s.Alpha + (dt / 220));
            if (s.Alpha <= 0 && s.Dying)
            {
                lines.Remove(s);
                continue;
            }

            if (head is { } a && to is { } rect)
            {
                Point b = KodaStrand.NearestOnRect(rect, a);
                s.Cord ??= new KodaStrand(a, b);
                if (still) s.Cord.Straight(a, b);
                else s.Cord.Step(a, b, dt, s.Kind == "glance" ? 0.12 : 0.2);
                s.A = a;
                s.B = b;
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        double seconds = clock.Elapsed.TotalSeconds;
        bool still = !SystemParameters.ClientAreaAnimation;
        foreach (Line s in lines.Where(l => l.Shown))
        {
            bool glance = s.Kind == "glance";
            Color c = glance ? GlanceColor : LookColor;
            StreamGeometry curve = new();
            using (StreamGeometryContext g = curve.Open())
            {
                g.BeginFigure(s.A, false, false);
                g.QuadraticBezierTo(s.Cord!.Control(s.A, s.B), s.B, true, true);
            }

            curve.Freeze();
            dc.PushOpacity(Math.Clamp(s.Alpha, 0, 1));
            // the glow: a wide, faint stroke under a narrower one (the web blurs one stroke of 5 px at 16 %)
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(18, c.R, c.G, c.B)), glance ? 6 : 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, curve);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(40, c.R, c.G, c.B)), glance ? 3 : 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, curve);
            // the line: round dashes that flow toward the end (koda-gz-flow: 22 px in 1.1 s; a glance: finer and faster)
            double width = glance ? 1.2 : 1.8;
            (double dash, double gap, double period) = glance ? (1.0, 6.0, 0.8) : (2.0, 9.0, 1.1);
            double offset = still ? 0 : seconds / period * 22 % 22;
            Pen line = new(new SolidColorBrush(c), width)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                DashCap = PenLineCap.Round,
                DashStyle = new DashStyle([dash / width, gap / width], -offset / width),
            };
            dc.DrawGeometry(null, line, curve);
            // the end pulses (koda-gz-ring: 1 to 1.5 and back in 1.6 s)
            double r = (glance ? 3 : 5) * (still ? 1 : 1 + (0.5 * KodaMotion.Sample([new(0, Sx: 0), new(0.5, Sx: 1), new(1, Sx: 0)], CubicBezier.EaseInOut, KodaMotion.Cycle(seconds, 1.6)).Sx));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(50, c.R, c.G, c.B)), null, s.B, r * 2, r * 2);
            dc.DrawEllipse(new SolidColorBrush(c), null, s.B, r, r);
            dc.Pop();
        }
    }

    private sealed class Line(string kind, Func<Rect?> target, Func<bool>? alive, double life)
    {
        public string Kind { get; } = kind;

        public Func<Rect?> Target { get; } = target;

        public Func<bool>? Alive { get; } = alive;

        public double Life { get; set; } = life;

        public double Age { get; set; }

        public double Alpha { get; set; }

        public bool Dying { get; set; }

        public bool Away { get; set; }

        public KodaStrand? Cord { get; set; }

        public Point A { get; set; }

        public Point B { get; set; }

        public bool Shown => Cord is not null && Alpha > 0;
    }
}
