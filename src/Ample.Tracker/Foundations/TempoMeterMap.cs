using System.Numerics;

namespace Ample.Tracker.Foundations;

/// <summary>Bars of one meter: the first bar, its beat from the start of the song as a fraction, and the beats of a bar as a
/// fraction.</summary>
internal sealed record MeterSpan(int Bar, BigInteger StartNum, BigInteger StartDen, int BeatsNum, int BeatsDen);

/// <summary>A stretch of one tempo or one ramp: its first beat and frame as fractions, both tempos, and the frames of a ramp as a
/// fraction.</summary>
internal sealed record TempoPiece(
    BigInteger BeatNum, BigInteger BeatDen, BigInteger FrameNum, BigInteger FrameDen, int From, int To, BigInteger RampNum, BigInteger RampDen);

public sealed partial class TempoMeterMap
{
    private const int MostBars = 1 << 24;
    private readonly List<MeterSpan> spans = [];
    private readonly List<TempoPiece> pieces = [];
    private readonly List<long> starts = [];
    private readonly int rate;
    private readonly string identity;

    private TempoMeterMap(int rate, string identity)
    {
        this.rate = rate;
        this.identity = identity;
    }

    public partial int Rate => rate;

    public partial string Identity => identity;

    public partial bool IsConstant => pieces.Count == 1 && spans.Count == 1;

    public static partial TempoMeterMap Create(IReadOnlyList<TempoEntry> tempos, IReadOnlyList<MeterEntry> meters, int rate)
    {
        ArgumentNullException.ThrowIfNull(tempos);
        ArgumentNullException.ThrowIfNull(meters);
        if (rate < 1000 || rate > 768000) throw new ArgumentException("The rate must be 1000 to 768000 frames per second.");
        if (tempos.Count == 0 || meters.Count == 0) throw new ArgumentException("A map needs a tempo and a meter at bar 1.");
        string identity = $"{rate}";
        foreach (MeterEntry m in meters) identity += $";m{m.Bar}={m.Numerator}/{m.Denominator}";
        foreach (TempoEntry t in tempos)
        {
            identity += $";t{t.Bar}:{t.Beat.Numerator}/{t.Beat.Denominator}={t.TempoTenThousandths}~{t.RampBars}";
        }

        TempoMeterMap map = new(rate, identity);
        map.ReadMeters(meters);
        map.ReadTempos(tempos);
        int known = Math.Min(65536, Math.Max(tempos[tempos.Count - 1].Bar + tempos[tempos.Count - 1].RampBars, meters[meters.Count - 1].Bar) + 1);
        for (int bar = 1; bar <= known; bar++) map.starts.Add(map.FrameAt(bar, Big.Of(0), Big.Of(1)));
        return map;
    }

    private void ReadMeters(IReadOnlyList<MeterEntry> meters)
    {
        for (int i = 0; i < meters.Count; i++)
        {
            MeterEntry m = meters[i];
            if (m.Numerator < 1 || m.Numerator > 64) throw new ArgumentException($"The meter at bar {m.Bar} has {m.Numerator} beats: 1 to 64.");
            if (m.Denominator < 1 || m.Denominator > 64 || (m.Denominator & (m.Denominator - 1)) != 0)
            {
                throw new ArgumentException($"The meter at bar {m.Bar} has notes of 1/{m.Denominator}: 1, 2, 4, 8, 16, 32 or 64.");
            }

            if (i == 0)
            {
                if (m.Bar != 1) throw new ArgumentException("The first meter must be at bar 1.");
                spans.Add(new MeterSpan(1, Big.Of(0), Big.Of(1), 4 * m.Numerator, m.Denominator));
                continue;
            }

            MeterSpan before = spans[spans.Count - 1];
            if (m.Bar <= before.Bar || m.Bar > MostBars) throw new ArgumentException($"The meter at bar {m.Bar} does not come after bar {before.Bar}.");
            BigInteger num = Big.Of((long)(m.Bar - before.Bar) * before.BeatsNum), den = Big.Of(before.BeatsDen);
            spans.Add(new MeterSpan(m.Bar, Sum(before.StartNum, before.StartDen, num, den), Big.Mul(before.StartDen, den), 4 * m.Numerator, m.Denominator));
        }
    }

    private void ReadTempos(IReadOnlyList<TempoEntry> tempos)
    {
        for (int i = 0; i < tempos.Count; i++)
        {
            TempoEntry t = tempos[i];
            if (t.TempoTenThousandths < 1000 || t.TempoTenThousandths > 100_000_000)
            {
                throw new ArgumentException($"The tempo at bar {t.Bar} is not between 0.1 and 10000.");
            }

            if (t.Bar < 1 || t.Bar > MostBars || t.RampBars < 0 || t.RampBars > MostBars || t.Beat.Numerator < t.Beat.Denominator)
            {
                throw new ArgumentException($"The tempo at bar {t.Bar} has no valid place.");
            }

            BigInteger den = Big.Of(t.Beat.Denominator), num = Big.Of(t.Beat.Numerator - t.Beat.Denominator);
            BigInteger bn = BeatNum(t.Bar, num, den), bd = BeatDen(t.Bar, den);
            if (i == 0)
            {
                if (Big.Compare(bn, Big.Of(0)) != 0 || t.RampBars != 0) throw new ArgumentException("The first tempo must be at bar 1, without a ramp.");
                pieces.Add(new TempoPiece(Big.Of(0), Big.Of(1), Big.Of(0), Big.Of(1), t.TempoTenThousandths, t.TempoTenThousandths, Big.Of(0), Big.Of(1)));
                continue;
            }

            TempoPiece before = pieces[pieces.Count - 1];
            if (Big.Compare(Big.Mul(bn, before.BeatDen), Big.Mul(before.BeatNum, bd)) < 0)
            {
                throw new ArgumentException($"The tempo at bar {t.Bar} does not come after the one before it, or lies inside its ramp.");
            }

            int old = before.To;
            if (t.RampBars == 0)
            {
                Push(before, bn, bd, t.TempoTenThousandths, t.TempoTenThousandths, Big.Of(0), Big.Of(1));
                continue;
            }

            BigInteger en = BeatNum(t.Bar + t.RampBars, num, den), ed = BeatDen(t.Bar + t.RampBars, den);
            BigInteger ln = Big.Sub(Big.Mul(en, bd), Big.Mul(bn, ed)), ld = Big.Mul(ed, bd);
            BigInteger rn = Big.Mul(ln, Big.Of(rate * 1_200_000L)), rd = Big.Mul(ld, Big.Of((long)old + t.TempoTenThousandths));
            Push(before, bn, bd, old, t.TempoTenThousandths, rn, rd);
            TempoPiece ramp = pieces[pieces.Count - 1];
            BigInteger fn = Sum(ramp.FrameNum, ramp.FrameDen, rn, rd), fd = Big.Mul(ramp.FrameDen, rd);
            Put(en, ed, fn, fd, t.TempoTenThousandths, t.TempoTenThousandths, Big.Of(0), Big.Of(1));
        }
    }

    /// <summary>a/b + c/d, the part above the line; the part below it is b times d.</summary>
    private static BigInteger Sum(BigInteger a, BigInteger b, BigInteger c, BigInteger d) => Big.Add(Big.Mul(a, d), Big.Mul(c, b));

    /// <summary>A piece that starts at a beat; the piece before it is constant and gives the frame. One at the same beat is
    /// replaced.</summary>
    private void Push(TempoPiece before, BigInteger bn, BigInteger bd, int from, int to, BigInteger rn, BigInteger rd)
    {
        BigInteger xn = Big.Sub(Big.Mul(bn, before.BeatDen), Big.Mul(before.BeatNum, bd)), xd = Big.Mul(bd, before.BeatDen);
        BigInteger num = Big.Mul(xn, Big.Of(rate * 600_000L)), den = Big.Mul(xd, Big.Of(before.To));
        if (Big.Compare(xn, Big.Of(0)) == 0) pieces.RemoveAt(pieces.Count - 1);
        Put(bn, bd, Sum(before.FrameNum, before.FrameDen, num, den), Big.Mul(before.FrameDen, den), from, to, rn, rd);
    }

    /// <summary>Adds a piece with its fractions in lowest terms.</summary>
    private void Put(BigInteger bn, BigInteger bd, BigInteger fn, BigInteger fd, int from, int to, BigInteger rn, BigInteger rd)
    {
        BigInteger b = Big.Gcd(bn, bd), f = Big.Gcd(fn, fd), r = Big.Gcd(rn, rd);
        pieces.Add(new TempoPiece(
            Big.Exact(bn, b), Big.Exact(bd, b), Big.Exact(fn, f), Big.Exact(fd, f), from, to, Big.Exact(rn, r), Big.Exact(rd, r)));
    }

    private MeterSpan SpanOf(int bar)
    {
        int i = spans.Count - 1;
        while (i > 0 && spans[i].Bar > bar) i--;
        return spans[i];
    }

    /// <summary>The beat of a place from the start of the song, the part above the line.</summary>
    private BigInteger BeatNum(int bar, BigInteger num, BigInteger den)
    {
        MeterSpan s = SpanOf(bar);
        BigInteger n = Sum(s.StartNum, s.StartDen, Big.Of((long)(bar - s.Bar) * s.BeatsNum), Big.Of(s.BeatsDen));
        return Sum(n, Big.Mul(s.StartDen, Big.Of(s.BeatsDen)), num, den);
    }

    /// <summary>The part below the line of the same beat.</summary>
    private BigInteger BeatDen(int bar, BigInteger den)
    {
        MeterSpan s = SpanOf(bar);
        return Big.Mul(Big.Mul(s.StartDen, Big.Of(s.BeatsDen)), den);
    }

    private long FrameAt(int bar, BigInteger num, BigInteger den)
    {
        BigInteger bn = BeatNum(bar, num, den), bd = BeatDen(bar, den);
        int i = pieces.Count - 1;
        while (i > 0 && Big.Compare(Big.Mul(pieces[i].BeatNum, bd), Big.Mul(bn, pieces[i].BeatDen)) > 0) i--;
        TempoPiece p = pieces[i];
        BigInteger xn = Big.Mul(Big.Sub(Big.Mul(bn, p.BeatDen), Big.Mul(p.BeatNum, bd)), Big.Of(rate * 600_000L)), xd = Big.Mul(bd, p.BeatDen);
        if (p.From != p.To) return InRamp(p, xn, xd);
        BigInteger d = Big.Mul(xd, Big.Of(p.From));
        return Big.Floor(Sum(p.FrameNum, p.FrameDen, xn, d), Big.Mul(p.FrameDen, d));
    }

    /// <summary>The last frame of a ramp at or before a place: a guess with a square root, set right by comparing whole
    /// numbers.</summary>
    private static long InRamp(TempoPiece p, BigInteger xn, BigInteger xd)
    {
        double x = Big.Ratio(xn, xd), length = Big.Ratio(p.RampNum, p.RampDen), a = p.From;
        double t = 2 * x / (a + Math.Sqrt(Math.Max(0.0, a * a + 2 * (p.To - a) * x / length)));
        long frame = (long)Math.Floor(Big.Ratio(p.FrameNum, p.FrameDen) + t);
        while (!Reached(p, frame, xn, xd)) frame--;
        while (Reached(p, frame + 1, xn, xd)) frame++;
        return frame;
    }

    /// <summary>Whether the beats that a ramp has passed at a frame are at most x: a t + (b - a) t^2 / (2 T) against x, all times the
    /// same.</summary>
    private static bool Reached(TempoPiece p, long frame, BigInteger xn, BigInteger xd)
    {
        BigInteger t = Big.Sub(Big.Mul(Big.Of(frame), p.FrameDen), p.FrameNum), two = Big.Mul(Big.Of(2), p.RampNum);
        if (Big.Compare(t, Big.Of(0)) <= 0) return true;
        BigInteger line = Big.Mul(Big.Mul(Big.Mul(Big.Of(p.From), t), Big.Mul(two, p.FrameDen)), xd);
        BigInteger bend = Big.Mul(Big.Mul(Big.Of((long)p.To - p.From), Big.Mul(t, t)), Big.Mul(p.RampDen, xd));
        return Big.Compare(Big.Add(line, bend), Big.Mul(Big.Mul(xn, two), Big.Mul(p.FrameDen, p.FrameDen))) <= 0;
    }

    public partial long BarStart(int bar)
    {
        if (bar < 1 || bar > MostBars) throw new ArgumentOutOfRangeException(nameof(bar), "Bars count from 1.");
        return bar <= starts.Count ? starts[bar - 1] : FrameAt(bar, Big.Of(0), Big.Of(1));
    }

    public partial long Frame(int bar, Rational beat)
    {
        if (bar < 1 || bar > MostBars || beat.Numerator < beat.Denominator) throw new ArgumentException("Bars and beats count from 1.");
        return FrameAt(bar, Big.Of(beat.Numerator - beat.Denominator), Big.Of(beat.Denominator));
    }

    public partial long FrameOf(int bar, long microbeats)
    {
        if (bar < 1 || bar > MostBars || microbeats < 0) throw new ArgumentException("Bars count from 1, microbeats from 0.");
        return microbeats == 0 ? BarStart(bar) : FrameAt(bar, Big.Of(microbeats), Big.Of(1_000_000));
    }

    public partial BarPlace Place(long frame)
    {
        if (frame <= 0) return new BarPlace(1, 0);
        int low = 1, high = 2;
        while (high < MostBars && BarStart(high) <= frame) { low = high; high *= 2; }
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (BarStart(middle) <= frame) low = middle;
            else high = middle;
        }

        MeterSpan s = SpanOf(low);
        long last = (long)s.BeatsNum * 1_000_000 / s.BeatsDen, from = 0, to = last;
        while (from < to)
        {
            long half = (from + to) / 2;
            if (FrameOf(low, half) >= frame) to = half;
            else from = half + 1;
        }

        return from >= last ? new BarPlace(low + 1, 0) : new BarPlace(low, from);
    }

    public partial double TempoAt(long frame)
    {
        int i = pieces.Count - 1;
        while (i > 0 && Big.Compare(pieces[i].FrameNum, Big.Mul(Big.Of(frame), pieces[i].FrameDen)) > 0) i--;
        TempoPiece p = pieces[i];
        if (p.From == p.To) return p.From / 10000.0;
        double t = frame - Big.Ratio(p.FrameNum, p.FrameDen);
        return (p.From + (p.To - p.From) * Math.Max(0.0, t) / Big.Ratio(p.RampNum, p.RampDen)) / 10000.0;
    }

    public partial double BeatsInBar(int bar)
    {
        MeterSpan s = SpanOf(bar);
        return (double)s.BeatsNum / s.BeatsDen;
    }
}
