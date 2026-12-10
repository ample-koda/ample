namespace Ample.Serendipity;

/// <summary>A CSS timing function <c>cubic-bezier(x1, y1, x2, y2)</c>: the progress of a keyframe segment for a time fraction, solved as the browser does (Newton, then bisection).</summary>
public readonly record struct CubicBezier(double X1, double Y1, double X2, double Y2)
{
    /// <summary>CSS <c>ease</c>.</summary>
    public static CubicBezier Ease => new(0.25, 0.1, 0.25, 1);

    /// <summary>CSS <c>ease-in-out</c>.</summary>
    public static CubicBezier EaseInOut => new(0.42, 0, 0.58, 1);

    /// <summary>CSS <c>ease-out</c>.</summary>
    public static CubicBezier EaseOut => new(0, 0, 0.58, 1);

    /// <summary>CSS <c>ease-in</c>.</summary>
    public static CubicBezier EaseIn => new(0.42, 0, 1, 1);

    /// <summary>The eased progress (0..1 for most curves; a curve with y outside 0..1 overshoots) at the time fraction <paramref name="t"/>.</summary>
    public double At(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        double u = t;
        for (int i = 0; i < 8; i++)
        {
            double xe = Bez(u, X1, X2) - t;
            if (Math.Abs(xe) < 1e-7) return Bez(u, Y1, Y2);
            double d = Slope(u, X1, X2);
            if (Math.Abs(d) < 1e-6) break;
            u -= xe / d;
        }

        double lo = 0, hi = 1;
        u = t;
        for (int i = 0; i < 40; i++)
        {
            double xv = Bez(u, X1, X2);
            if (Math.Abs(xv - t) < 1e-7) break;
            if (xv < t) lo = u;
            else hi = u;
            u = (lo + hi) / 2;
        }

        return Bez(u, Y1, Y2);
    }

    private static double Bez(double u, double a, double b) => (((((1 - (3 * b)) + (3 * a)) * u) + ((3 * b) - (6 * a))) * u + (3 * a)) * u;

    private static double Slope(double u, double a, double b) => (3 * ((1 - (3 * b)) + (3 * a)) * u * u) + (2 * ((3 * b) - (6 * a)) * u) + (3 * a);
}

/// <summary>One keyframe of a body animation: where in the cycle (0..1), and the translation, scale and rotation (degrees) there.</summary>
public readonly record struct KodaPose(double At, double Tx = 0, double Ty = 0, double Sx = 1, double Sy = 1, double Rot = 0);

/// <summary>
/// How Koda's body moves per emotion: the keyframes of <c>web/styles/koda.css</c> (koda-bob, koda-bounce, koda-tilt, koda-sink, koda-nod, koda-startle) with their durations and timing
/// functions, interpolated per segment as a browser does. The body turns and scales around (130, 214) of the 260 by 240 picture, as <c>.koda .all</c> does. Pure, so it is tested.
/// </summary>
public static class KodaMotion
{
    /// <summary>The point the body moves around (the transform-origin of the web).</summary>
    public const double OriginX = 130, OriginY = 214;

    private static readonly KodaPose[] Bob = [new(0, Sx: 1.03, Sy: 0.97), new(0.5, Ty: -9, Sx: 0.98, Sy: 1.03), new(1, Sx: 1.03, Sy: 0.97)];

    private static readonly Dictionary<string, (double Seconds, CubicBezier Easing, KodaPose[] Keys)> Bodies = new(StringComparer.Ordinal)
    {
        ["neutral"] = (2.4, new CubicBezier(0.45, 0, 0.55, 1), Bob),
        ["think"] = (3.0, CubicBezier.EaseInOut, Bob),
        ["talk"] = (2.2, CubicBezier.EaseInOut, Bob),
        ["happy"] = (1.0, new CubicBezier(0.3, 0.9, 0.4, 1), [new(0, Sx: 1.08, Sy: 0.92), new(0.35, Ty: -22, Sx: 0.95, Sy: 1.07), new(0.7, Sx: 1.06, Sy: 0.94), new(1, Sx: 1.08, Sy: 0.92)]),
        ["confused"] = (1.6, CubicBezier.EaseInOut, [new(0, Rot: -6), new(0.5, Ty: -6, Rot: 6), new(1, Rot: -6)]),
        ["asking"] = (1.6, CubicBezier.EaseInOut, [new(0, Rot: -6), new(0.5, Ty: -6, Rot: 6), new(1, Rot: -6)]),
        // R3 (web/styles/koda.css koda-hop2, koda-sway, koda-shake, koda-shy)
        ["excited"] = (0.55, new CubicBezier(0.3, 0.9, 0.4, 1), [new(0, Sx: 1.1, Sy: 0.9), new(0.4, Ty: -32, Sx: 0.93, Sy: 1.1, Rot: -4), new(1, Sx: 1.1, Sy: 0.9)]),
        ["love"] = (2.2, CubicBezier.EaseInOut, [new(0, Rot: -5), new(0.5, Ty: -8, Rot: 5), new(1, Rot: -5)]),
        ["angry"] = (0.14, new CubicBezier(0, 0, 1, 1), [new(0, Tx: -1.6), new(0.5, Tx: 1.6), new(1, Tx: -1.6)]),
        ["shy"] = (3.0, CubicBezier.EaseInOut, [new(0, Sx: 0.96, Sy: 0.96, Rot: 7), new(0.5, Ty: 2, Sx: 0.95, Sy: 0.95, Rot: 11), new(1, Sx: 0.96, Sy: 0.96, Rot: 7)]),
        ["sad"] = (3.0, CubicBezier.EaseInOut, [new(0, Ty: 2, Sx: 1.03, Sy: 0.95), new(0.5, Ty: 8, Sx: 1.05, Sy: 0.92), new(1, Ty: 2, Sx: 1.03, Sy: 0.95)]),
        ["sleepy"] = (3.6, CubicBezier.EaseInOut, [new(0, Ty: 2, Rot: -3), new(0.45, Ty: 8, Rot: 7), new(0.55, Ty: 8, Rot: 7), new(1, Ty: 2, Rot: -3)]),
        ["surprised"] = (1.8, new CubicBezier(0.3, 1.5, 0.5, 1),
            [new(0, Sx: 0.98, Sy: 1.02), new(0.08, Ty: -34, Sx: 0.9, Sy: 1.14), new(0.22, Sx: 1.08, Sy: 0.92), new(0.34, Sx: 1.02, Sy: 0.99), new(1, Sx: 0.98, Sy: 1.02)]),
    };

    // live: every emotion has its own sharper movement (web/styles/koda-layer.css, k-stance, k-focus, k-kiai, k-flinch, k-turn, k-kneel, k-breathe); a translate
    // that the web writes after a scale is scaled here (scale(1.12,.86) translateY(4px) moves 3.44), the small turn of a translate after a rotate is left out
    private static readonly Dictionary<string, (double Seconds, CubicBezier Easing, KodaPose[] Keys, bool Hold)> LiveBodies = new(StringComparer.Ordinal)
    {
        ["neutral"] = (2.4, new CubicBezier(0.6, 0, 0.2, 1),
            [new(0, Sx: 1.02, Sy: 0.98), new(0.30, Ty: 3, Sx: 1.06, Sy: 0.93), new(0.45, Ty: 3, Sx: 1.06, Sy: 0.93), new(0.70, Ty: 3, Sx: 1.06, Sy: 0.93),
                new(0.80, Ty: -5, Sx: 0.97, Sy: 1.04), new(1, Sx: 1.02, Sy: 0.98)], false),
        ["think"] = (2.6, CubicBezier.EaseInOut, [new(0, Rot: -1.5, Sx: 1.02, Sy: 0.98), new(0.5, Ty: -2, Rot: 1.5), new(1, Rot: -1.5, Sx: 1.02, Sy: 0.98)], false),
        ["happy"] = (1.3, new CubicBezier(0.2, 0.9, 0.3, 1),
            [new(0, Sx: 1.1, Sy: 0.88), new(0.14, Ty: 3.44, Sx: 1.12, Sy: 0.86), new(0.34, Ty: -30, Sx: 0.92, Sy: 1.12), new(0.52, Sx: 1.1, Sy: 0.88), new(0.64),
                new(1, Sx: 1.1, Sy: 0.88)], false),
        ["surprised"] = (1.8, new CubicBezier(0.2, 1.2, 0.4, 1),
            [new(0), new(0.06, Tx: -12, Ty: -10, Rot: -13, Sx: 0.95, Sy: 1.08), new(0.30, Tx: -6, Rot: -6), new(0.50, Tx: -6, Rot: -6), new(0.70), new(1)], false),
        ["confused"] = (1.4, CubicBezier.EaseInOut, [new(0, Rot: -6), new(0.33, Tx: 4, Rot: 5), new(0.66, Ty: -4, Rot: -2), new(1)], true),
        ["asking"] = (1.4, CubicBezier.EaseInOut, [new(0, Rot: -6), new(0.33, Tx: 4, Rot: 5), new(0.66, Ty: -4, Rot: -2), new(1)], true),
        ["sad"] = (3.2, new CubicBezier(0.5, 0, 0.3, 1),
            [new(0, Ty: 2, Sx: 1.03, Sy: 0.95), new(0.35, Ty: 12, Sx: 1.08, Sy: 0.86), new(0.70, Ty: 12, Sx: 1.08, Sy: 0.86), new(1, Ty: 2, Sx: 1.03, Sy: 0.95)], false),
        ["sleepy"] = (4.0, CubicBezier.EaseInOut, [new(0, Sx: 1.02, Sy: 0.98), new(0.5, Ty: -3.075, Sx: 0.99, Sy: 1.025), new(1, Sx: 1.02, Sy: 0.98)], false),
    };

    /// <summary>The pose of the body of an emotion at a time in seconds (a still pose for reduced motion is the first keyframe); live has its own sharper movements.</summary>
    public static KodaPose Body(string emotion, double seconds, bool still = false, bool live = false)
    {
        if (live && LiveBodies.TryGetValue(emotion, out var sharp))
        {
            // the k-turn of confused and asking jumps from pose to pose (steps(1, end))
            return still ? sharp.Keys[0] : Sample(sharp.Keys, sharp.Easing, Cycle(seconds, sharp.Seconds), sharp.Hold);
        }

        (double length, CubicBezier easing, KodaPose[] keys) = Bodies.TryGetValue(emotion, out var found) ? found : Bodies["neutral"];
        return still ? keys[0] : Sample(keys, easing, Cycle(seconds, length));
    }

    /// <summary>The fraction of a looping animation of <paramref name="length"/> seconds at a time, optionally delayed.</summary>
    public static double Cycle(double seconds, double length, double delay = 0)
    {
        double t = (seconds - delay) / length;
        return t - Math.Floor(t);
    }

    /// <summary>
    /// Interpolates keyframes at a fraction: the easing works per segment, between the two keyframes around the fraction (as CSS does); with <paramref name="hold"/>
    /// each keyframe holds until the next one (CSS <c>steps(1, end)</c>).
    /// </summary>
    public static KodaPose Sample(IReadOnlyList<KodaPose> keys, CubicBezier easing, double fraction, bool hold = false)
    {
        for (int i = 1; i < keys.Count; i++)
        {
            if (fraction > keys[i].At && i < keys.Count - 1) continue;
            KodaPose a = keys[i - 1], b = keys[i];
            double span = b.At - a.At;
            double p = span <= 0 ? 1 : hold ? (fraction >= b.At ? 1 : 0) : easing.At(Math.Clamp((fraction - a.At) / span, 0, 1));
            static double Mix(double x, double y, double k) => x + ((y - x) * k);
            return new KodaPose(fraction, Mix(a.Tx, b.Tx, p), Mix(a.Ty, b.Ty, p), Mix(a.Sx, b.Sx, p), Mix(a.Sy, b.Sy, p), Mix(a.Rot, b.Rot, p));
        }

        return keys[^1];
    }

    /// <summary>The eyes blink (koda-blink, 3.8 s): their vertical scale, 1 most of the time and 0.08 at 96 % of the cycle.</summary>
    public static double Blink(double seconds) =>
        Sample([new(0, Sy: 1), new(0.93, Sy: 1), new(0.96, Sy: 0.08), new(1, Sy: 1)], CubicBezier.Ease, Cycle(seconds, 3.8)).Sy;

    /// <summary>A head hops while Koda thinks (koda-hop, 0.8 s): its vertical offset, the second head 0.4 s later.</summary>
    public static double Hop(double seconds, double delay = 0) =>
        Sample([new(0), new(0.25, Ty: -16), new(0.55), new(1)], new CubicBezier(0.3, 1.4, 0.5, 1), Cycle(seconds, 0.8, delay)).Ty;

    /// <summary>The pupils look around while Koda thinks (koda-look, 1.4 s).</summary>
    public static (double X, double Y) Look(double seconds)
    {
        KodaPose p = Sample([new(0, Tx: -2.4, Ty: -2.4), new(0.5, Tx: 2.4, Ty: -3), new(1, Tx: -2.4, Ty: -2.4)], CubicBezier.Ease, Cycle(seconds, 1.4));
        return (p.Tx, p.Ty);
    }
}
