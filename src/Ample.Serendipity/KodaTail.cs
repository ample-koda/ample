using System.Globalization;
using System.Text;

namespace Ample.Serendipity;

/// <summary>How the tail of one emotion hangs and moves (the TAILS table of <c>web/lib/koda-tail.mjs</c>, the same numbers).</summary>
/// <param name="A0">The first angle in degrees (0 to the right, positive down).</param>
/// <param name="Bend">How much each piece turns further down.</param>
/// <param name="Stiff">How hard a piece pulls back to its shape.</param>
/// <param name="Amp">The size of the wave.</param>
/// <param name="Freq">The speed of the wave.</param>
/// <param name="Phase">The shift of the wave from piece to piece.</param>
public sealed record KodaTailShape(double A0, double Bend, double Stiff, double Amp, double Freq, double Phase);

/// <summary>
/// The tail of Koda: a ribbon that hangs from the top of the stem (plan/pet/README.md). A line-for-line port of <c>web/lib/koda-tail.mjs</c>, so the native Koda moves exactly as the
/// web Koda does: every piece pulls back to a hanging curve, the movement of the body and of the window push it, a wave runs through it, and the outline gets thinner to the tip.
/// No drawing here: a step takes where the tail is fixed and gives the outline as points (a test runs the web file on the same input and compares).
/// </summary>
public sealed class KodaTail
{
    /// <summary>The number of pieces.</summary>
    public const int Segments = 11;

    /// <summary>The length of one piece.</summary>
    public const double Length = 7.6;

    private readonly double[] x = new double[Segments + 1];
    private readonly double[] y = new double[Segments + 1];
    private readonly double[] vx = new double[Segments + 1];
    private readonly double[] vy = new double[Segments + 1];

    /// <summary>A new tail hanging from (x0, y0), as the web's <c>createTail</c>.</summary>
    public KodaTail(double x0 = 0, double y0 = 0)
    {
        for (int k = 0; k <= Segments; k++)
        {
            x[k] = x0 + (k * Length);
            y[k] = y0 + (k * 2);
        }
    }

    /// <summary>The shapes per emotion (the web names).</summary>
    public static IReadOnlyDictionary<string, KodaTailShape> Shapes { get; } = new Dictionary<string, KodaTailShape>(StringComparer.Ordinal)
    {
        ["neutral"] = new(5, 12, 0.16, 0.10, 1.6, 0.5),
        ["happy"] = new(-10, 10, 0.14, 0.28, 5, 0.6),
        ["excited"] = new(-12, 12, 0.12, 0.5, 12, 0.5),
        ["love"] = new(0, 14, 0.10, 0.34, 2.6, 0.7),
        ["surprised"] = new(-38, 9, 0.30, 0.12, 18, 0.2),
        ["confused"] = new(-20, -14, 0.10, 0.30, 2.2, 1.6),
        ["sad"] = new(70, 4, 0.06, 0.04, 1, 0.4),
        ["sleepy"] = new(55, 6, 0.05, 0.07, 0.9, 0.4),
        ["angry"] = new(-34, 8, 0.34, 0.04, 9, 0.3),
        ["shy"] = new(25, 24, 0.09, 0.08, 1.4, 0.5),
        ["think"] = new(8, 12, 0.12, 0.22, 2.2, 0.6),
        ["asking"] = new(-25, 18, 0.10, 0.20, 2.4, 0.8),
        ["talk"] = new(5, 12, 0.12, 0.30, 7, 0.6),
        ["jump"] = new(-12, 12, 0.12, 0.50, 12, 0.5),
    };

    /// <summary>How much stiffer the tail is while live (or bare metal) is on (the web's <c>#tail</c>: <c>stiff * 1.6</c>).</summary>
    public const double LiveStiff = 1.6;

    /// <summary>How much less the tail sways while live is on (the web's <c>#tail</c>: <c>amp * 0.6</c>).</summary>
    public const double LiveAmp = 0.6;

    /// <summary>
    /// The shape of an emotion with the power of the model taken into account (the web's <c>#tail</c> with the default power 0.5 leaves it as it is); live mode
    /// makes it stiffer and sway less, a tighter, more purposeful movement.
    /// </summary>
    public static KodaTailShape ShapeOf(string emotion, double power = 0.5, bool live = false)
    {
        KodaTailShape cfg = Shapes.TryGetValue(emotion, out KodaTailShape? s) ? s : Shapes["neutral"];
        KodaTailShape calm = cfg with { Stiff = cfg.Stiff * (0.85 + (0.3 * power)), Amp = cfg.Amp * (1.1 - (0.2 * power)) };
        return live ? calm with { Stiff = calm.Stiff * LiveStiff, Amp = calm.Amp * LiveAmp } : calm;
    }

    /// <summary>The points of the tail now (for a test).</summary>
    public IReadOnlyList<(double X, double Y)> Points => [.. Enumerable.Range(0, Segments + 1).Select(i => (x[i], y[i]))];

    /// <summary>
    /// One step, as the web's <c>stepTail</c>: the base (bx, by) is where the tail is fixed, rot the turn of the body in radians, t the time in milliseconds, (dx, dy) how far the whole
    /// picture moved since the last step (the pieces stay behind), still true for reduced motion (no wave).
    /// </summary>
    public void Step(double bx, double by, double rot, double t, double dx, double dy, KodaTailShape cfg, bool still)
    {
        if (dx != 0 || dy != 0)
        {
            for (int i = 0; i <= Segments; i++)
            {
                x[i] -= dx;
                y[i] -= dy;
            }
        }

        x[0] = bx;
        y[0] = by;
        double angle = rot + (cfg.A0 * Math.PI / 180);
        double wave = still ? 0 : 1;
        for (int i = 1; i <= Segments; i++)
        {
            angle += cfg.Bend * Math.PI / 180 * (i == 1 ? 0.4 : 1) * 0.55;
            double shake = wave * cfg.Amp * Math.Sin((t / 1000 * cfg.Freq) - (i * cfg.Phase)) * (((double)i / Segments) + 0.25);
            double tx = x[i - 1] + (Length * Math.Cos(angle + shake));
            double ty = y[i - 1] + (Length * Math.Sin(angle + shake));
            vx[i] = (vx[i] + ((tx - x[i]) * cfg.Stiff)) * 0.82;
            vy[i] = (vy[i] + ((ty - y[i]) * cfg.Stiff) + 0.06) * 0.82;
            x[i] += vx[i];
            y[i] += vy[i];
            double ex = x[i] - x[i - 1];
            double ey = y[i] - y[i - 1];
            double len = Math.Sqrt((ex * ex) + (ey * ey));
            if (len == 0) len = 1;
            x[i] = x[i - 1] + (ex / len * Length);
            y[i] = y[i - 1] + (ey / len * Length);
        }
    }

    /// <summary>The outline of the ribbon around the points, thinner towards the tip (the web's <c>outline</c>): the left side, the tip, the right side back.</summary>
    public IReadOnlyList<(double X, double Y)> Outline()
    {
        int n = Segments;
        List<(double, double)> left = [];
        List<(double, double)> right = [];
        for (int i = 0; i <= n; i++)
        {
            int q = Math.Min(n, i + 1), o = Math.Max(0, i - 1);
            double nx = -(y[q] - y[o]), ny = x[q] - x[o];
            double nl = Math.Sqrt((nx * nx) + (ny * ny));
            if (nl == 0) nl = 1;
            nx /= nl;
            ny /= nl;
            double wd = (4.6 * (1 - ((double)i / (n + 1)))) + 0.8;
            left.Add((x[i] + (nx * wd), y[i] + (ny * wd)));
            right.Add((x[i] - (nx * wd), y[i] - (ny * wd)));
        }

        right.Reverse();
        return [.. left, (x[n], y[n]), .. right];
    }

    /// <summary>The outline as SVG path text with one decimal (as the web writes it), for a test against the web file.</summary>
    public string OutlinePath()
    {
        IReadOnlyList<(double X, double Y)> points = Outline();
        StringBuilder path = new("M");
        for (int i = 0; i < points.Count; i++)
        {
            if (i > 0) path.Append('L');
            path.Append(points[i].X.ToString("0.0", CultureInfo.InvariantCulture)).Append(' ').Append(points[i].Y.ToString("0.0", CultureInfo.InvariantCulture));
        }

        return path.Append('Z').ToString();
    }
}
