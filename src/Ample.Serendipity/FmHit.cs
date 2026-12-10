using System.Windows;

namespace Ample.Serendipity;

/// <summary>The pure hit tests of the operator diagram: which operator box or which arrow is under a point.</summary>
public static class FmHit
{
    /// <summary>The operator whose box holds the point, or 0.</summary>
    /// <param name="centres">The centre of each operator.</param>
    /// <param name="p">The point.</param>
    /// <param name="box">The size of a box.</param>
    /// <returns>The operator number, or 0.</returns>
    public static int OperatorAt(IReadOnlyDictionary<int, Point> centres, Point p, double box)
    {
        ArgumentNullException.ThrowIfNull(centres);
        foreach ((int op, Point c) in centres)
        {
            if (Math.Abs(p.X - c.X) <= (box / 2) + 3 && Math.Abs(p.Y - c.Y) <= (box / 2) + 3) return op;
        }

        return 0;
    }

    /// <summary>The index of the link whose arrow passes within a reach of the point, or -1.</summary>
    /// <param name="graph">The graph.</param>
    /// <param name="centres">The centre of each operator.</param>
    /// <param name="p">The point.</param>
    /// <param name="box">The size of a box.</param>
    /// <param name="reach">How near counts.</param>
    /// <returns>The index into the links of the graph.</returns>
    public static int LinkAt(FmGraph graph, IReadOnlyDictionary<int, Point> centres, Point p, double box, double reach)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(centres);
        int best = -1;
        double bestD = reach;
        for (int i = 0; i < graph.Links.Count; i++)
        {
            (int from, int to) = graph.Links[i];
            if (from == to || !centres.TryGetValue(from, out Point a) || !centres.TryGetValue(to, out Point b)) continue;
            double d = Distance(p, new Point(a.X, a.Y + (box / 2)), new Point(b.X, b.Y - (box / 2)));
            if (d <= bestD) { best = i; bestD = d; }
        }

        return best;
    }

    /// <summary>The distance of a point to a segment.</summary>
    /// <param name="p">The point.</param>
    /// <param name="a">One end.</param>
    /// <param name="b">The other end.</param>
    /// <returns>The distance.</returns>
    public static double Distance(Point p, Point a, Point b)
    {
        Vector ab = b - a, ap = p - a;
        double len2 = (ab.X * ab.X) + (ab.Y * ab.Y);
        double t = len2 <= 0 ? 0 : Math.Clamp(((ap.X * ab.X) + (ap.Y * ab.Y)) / len2, 0, 1);
        Point q = new(a.X + (ab.X * t), a.Y + (ab.Y * t));
        return (p - q).Length;
    }
}
