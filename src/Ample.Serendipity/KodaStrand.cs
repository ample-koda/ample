using System.Text.RegularExpressions;
using System.Windows;

namespace Ample.Serendipity;

/// <summary>
/// The neon lines of Koda (what Koda looks at, and what it glances at while it thinks): a line is a curve between Koda and a point whose middle hangs like a loose cord on a spring,
/// so it sways when either end moves. A line-for-line port of <c>web/lib/koda-strand.mjs</c> (a test runs the web file on the same input and compares). Pure.
/// </summary>
public sealed class KodaStrand
{
    /// <summary>A new line with its middle at the straight line between a and b.</summary>
    public KodaStrand(Point a, Point b)
    {
        X = (a.X + b.X) / 2;
        Y = (a.Y + b.Y) / 2;
    }

    /// <summary>Gets the middle of the cord.</summary>
    public double X { get; private set; }

    /// <summary>Gets the middle of the cord.</summary>
    public double Y { get; private set; }

    private double vx;
    private double vy;

    /// <summary>One step of the spring (dt in ms): the middle moves toward a point below the straight line, by an amount that grows with the length (the web's <c>stepStrand</c>).</summary>
    public void Step(Point a, Point b, double dt, double slack = 0.2)
    {
        double h = Math.Min(0.05, dt / 1000);
        double len = Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
        double tx = (a.X + b.X) / 2, ty = ((a.Y + b.Y) / 2) + Math.Min(90, len * slack);
        const double K = 140, D = 9;
        vx += (((tx - X) * K) - (vx * D)) * h;
        vy += (((ty - Y) * K) - (vy * D)) * h;
        X += vx * h;
        Y += vy * h;
    }

    /// <summary>Puts the middle on the straight line (reduced motion: no sway).</summary>
    public void Straight(Point a, Point b)
    {
        X = (a.X + b.X) / 2;
        Y = (a.Y + b.Y) / 2;
        vx = vy = 0;
    }

    /// <summary>The control point of the quadratic curve that passes through the swaying middle (the web's <c>strandPath</c>).</summary>
    public Point Control(Point a, Point b) => new((2 * X) - ((a.X + b.X) / 2), (2 * Y) - ((a.Y + b.Y) / 2));

    /// <summary>
    /// Where a line ends on a rectangle (the web's <c>nearestOnRect</c>): the middle of the side that faces the point it comes from, the centre when the point is inside; a long thin box
    /// (a row) is reached level with its middle, never on its top or bottom edge.
    /// </summary>
    public static Point NearestOnRect(Rect rect, Point p)
    {
        double cx = (rect.Left + rect.Right) / 2, cy = (rect.Top + rect.Bottom) / 2;
        double w = Math.Max(1, rect.Width), h = Math.Max(1, rect.Height);
        bool inside = p.X > rect.Left && p.X < rect.Right && p.Y > rect.Top && p.Y < rect.Bottom;
        if (inside) return new Point(cx, cy);
        if (w > 6 * h) return new Point(p.X > cx ? rect.Right : rect.Left, cy);
        double dx = (p.X - cx) / w, dy = (p.Y - cy) / h;
        if (Math.Abs(dx) >= Math.Abs(dy)) return new Point(dx > 0 ? rect.Right : rect.Left, cy);
        return new Point(cx, dy > 0 ? rect.Bottom : rect.Top);
    }

    /// <summary>
    /// The blocks a line of the assistant's work names as a word (the web's <c>namedBlocks</c> of <c>koda-glance.mjs</c>): only names that stand alone, not inside a longer name
    /// (<c>bass</c> is not found in <c>bass2</c> or <c>sub-bass</c>).
    /// </summary>
    public static IReadOnlyList<string> NamedBlocks(string text, IEnumerable<string> ids) =>
        [.. ids.Where(id => id.Length > 0 && Stands(text ?? string.Empty, id)).Distinct(StringComparer.Ordinal)];

    private static bool Stands(string text, string id) =>
        Regex.IsMatch(text, $@"(?<![\w-]){Regex.Escape(id)}(?![\w-])", RegexOptions.None, TimeSpan.FromMilliseconds(50));
}
