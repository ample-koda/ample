using System.Numerics;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The measured reverb (<c>room { model nectar }</c>) against the numbers of plan/flp-import/reverb-nectar-spec.md: onset and first tap per size, T60 per band
/// and per decay, the damping and colour rates, the cut filters, the energy, linearity, determinism, two sides that do not correlate, and a range build.
/// </summary>
public sealed class ReverbNectarTests
{
    private const int Rate = 44100;

    private static readonly NectarKnobs Open = new(LowCut: 0, HighCut: 1, Damping: 1, Colour: 0.5);

    private static double[] Impulse(double seconds)
    {
        double[] x = new double[(int)(seconds * Rate)];
        x[0] = 1;
        return x;
    }

    private static double[] Ir(NectarKnobs k, double seconds, bool right = false) => ReverbNectar.Wet(k, Impulse(seconds), Rate, right);

    private static double T0(double decay, double size) =>
        Math.Sqrt(Math.Pow(29.4 * Math.Pow(decay + 0.006, 1.02) * Math.Pow(size / 0.402, -0.07), 2) + Math.Pow(0.36 * size, 2));

    // the power per sample (dB) of each band, per frame of a Hann window, as a white noise of that power would give it
    private static List<(double T, double Db)> Curve(double[] y, double lo, double hi, int win = 2048, int hop = 1024)
    {
        double[] window = [.. Enumerable.Range(0, win).Select(i => 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / win)))];
        double w2 = window.Sum(v => v * v);
        int first = (int)Math.Ceiling(lo * win / Rate), last = (int)Math.Floor(hi * win / Rate);
        List<(double, double)> points = [];
        for (int s = 0; s + win <= y.Length; s += hop)
        {
            Complex[] frame = [.. Enumerable.Range(0, win).Select(i => new Complex(y[s + i] * window[i], 0))];
            Fft(frame);
            double e = 0;
            for (int b = first; b <= last; b++) e += frame[b].Magnitude * frame[b].Magnitude;
            points.Add(((s + (win / 2.0)) / Rate, 10 * Math.Log10((e / (last - first + 1) / w2) + 1e-300)));
        }

        return points;
    }

    private static void Fft(Complex[] a)
    {
        int n = a.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            Complex step = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
            for (int i = 0; i < n; i += len)
            {
                Complex w = 1;
                for (int j = 0; j < len / 2; j++)
                {
                    Complex u = a[i + j], v = a[i + j + (len / 2)] * w;
                    a[i + j] = u + v;
                    a[i + j + (len / 2)] = u - v;
                    w *= step;
                }
            }
        }
    }

    private static (double Slope, double Intercept) Fit(IReadOnlyList<(double T, double Db)> p)
    {
        double mt = p.Average(x => x.T), md = p.Average(x => x.Db);
        double slope = p.Sum(x => (x.T - mt) * (x.Db - md)) / p.Sum(x => (x.T - mt) * (x.T - mt));
        return (slope, md - (slope * mt));
    }

    // the decay of a band in dB/s: a straight line through 30 dB of the tail, from where the room is full
    private static double Rate60(double[] y, double lo, double hi, double from)
    {
        List<(double T, double Db)> c = Curve(y, lo, hi);
        (double _, double start) = c.First(p => p.T >= from);
        double stop = c.FirstOrDefault(p => p.T > from && p.Db < start - 30).T;
        if (stop == 0) stop = c[^1].T;
        return -Fit([.. c.Where(p => p.T >= from && p.T <= stop)]).Slope;
    }

    private static double Mag(double[] c, double hz)
    {
        Complex z1 = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / Rate), z2 = z1 * z1;
        return c.Length == 3
            ? ((c[0] + (c[1] * z1)) / (1 + (c[2] * z1))).Magnitude
            : ((c[0] + (c[1] * z1) + (c[2] * z2)) / (1 + (c[3] * z1) + (c[4] * z2))).Magnitude;
    }

    // the decay (dB/s) the loop filters of one line give at a frequency
    private static double LoopRate(NectarKnobs k, double hz, int line = 0)
    {
        ReverbNectar.Loop l = ReverbNectar.Make(k, Rate, false).Loops[line];
        double g = l.Gain * (l.Low is null ? 1 : Mag(l.Low, hz));
        foreach (double[] s in l.Shelves) g *= Mag(s, hz);
        return -20 * Math.Log10(g) / ((double)l.Length / Rate);
    }

    [Theory]
    [InlineData(0.1, 0, 0)]
    [InlineData(0.402, -0.214, 2.09)]
    [InlineData(1, -0.04, 4.35)]
    public void The_room_answers_after_the_measured_onset_with_a_negative_first_tap_and_the_right_side_later(double size, double tap, double rightLaterMs)
    {
        NectarKnobs k = Open with { Size = size };
        double[] l = Ir(k, 0.1), r = Ir(k, 0.1, true);
        int first = Array.FindIndex(l, v => v != 0), firstRight = Array.FindIndex(r, v => v != 0);
        Assert.Equal(1.72 + (11.57 * size), first * 1000.0 / Rate, 0.02);
        Assert.True(l[first] < 0, $"the first tap is {l[first]}");
        if (tap != 0) Assert.Equal(tap, l[first], 0.003);
        if (rightLaterMs != 0) Assert.Equal(rightLaterMs, (firstRight - first) * 1000.0 / Rate, 0.03);
        Assert.Equal(first + (int)Math.Round(250 * 0.2 * Rate / 1000), Array.FindIndex(Ir(k with { Predelay = 0.2 }, 0.2), v => v != 0));
    }

    [Theory]
    [InlineData(0.0079, 0.402)]
    [InlineData(0.05, 0.402)]
    [InlineData(0.086, 0.402)]
    [InlineData(0.15, 0.402)]
    [InlineData(0.2267, 0.402)]
    [InlineData(0.086, 0.1)]
    [InlineData(0.086, 1)]
    public void The_loop_gives_the_measured_decay_per_band(double decay, double size)
    {
        NectarKnobs k = Open with { Decay = decay, Size = size };
        double t0 = T0(decay, size);
        foreach (double hz in new[] { 400, 500, 1000, 2000, 4000, 8000, 16000 }) Assert.Equal(t0, 60 / LoopRate(k, hz), t0 * (hz == 400 ? 0.07 : 0.03));

        // the lows: exact from decay 0.05 up; a very short decay keeps its 400 Hz band and gives up some of the lows (the spec allows 25 % there)
        double lows = decay < 0.02 ? 0.25 : 0.03, low1 = Math.Sqrt((t0 * t0) + 2.56), low2 = Math.Sqrt((t0 * t0) + 0.64);
        Assert.Equal(low1, 60 / LoopRate(k, 100), low1 * lows);
        Assert.Equal(low2, 60 / LoopRate(k, 200), low2 * lows);
        Assert.Equal(LoopRate(k, 1000, 0), LoopRate(k, 1000, 7), LoopRate(k, 1000) * 1e-3);
    }

    [Theory]
    [InlineData(0.05, 0.402)]
    [InlineData(0.086, 0.402)]
    [InlineData(0.15, 0.402)]
    [InlineData(0.2267, 0.402)]
    [InlineData(0.086, 0.1)]
    [InlineData(0.086, 1)]
    [Trait("Speed", "Slow")]
    public void The_tail_falls_with_the_measured_T60_in_every_octave_from_500_Hz_up_within_7_percent(double decay, double size)
    {
        NectarKnobs k = Open with { Decay = decay, Size = size };
        double t0 = T0(decay, size), seconds = Math.Min(10, (t0 * 1.2) + 1), from = 0.1 + (0.2 * size);
        double[] l = Ir(k, seconds), r = Ir(k, seconds, true);
        foreach ((double lo, double hi) in new[] { (354.0, 707.0), (707.0, 1414.0), (1414.0, 2828.0), (2828.0, 5657.0), (5657.0, 11314.0) })
        {
            double measured = 60 / ((Rate60(l, lo, hi, from) + Rate60(r, lo, hi, from)) / 2);
            Assert.True(Math.Abs((measured / t0) - 1) <= 0.07, $"{lo}-{hi} Hz: T60 {measured:0.00} s against {t0:0.00} s");
        }

        double low = 60 / ((Rate60(l, 88, 141, from) + Rate60(r, 88, 141, from)) / 2), lowSpec = Math.Sqrt((t0 * t0) + 2.56);
        Assert.True(Math.Abs((low / lowSpec) - 1) <= 0.25, $"below 141 Hz: {low:0.00} s against {lowSpec:0.00} s");
    }

    [Theory]
    [InlineData(0, 58.6, 1202)]
    [InlineData(0.1, 50.1, 5229)]
    [InlineData(0.166, 43.4, 6850)]
    [InlineData(0.3, 37.8, 10851)]
    [InlineData(0.5, 28.2, 14215)]
    public void Damping_adds_the_measured_rate_at_the_highs(double damping, double a, double fd)
    {
        foreach (double hz in new[] { 1000.0, 2000, 4000, 8000 })
        {
            double extra = LoopRate(Open with { Damping = damping }, hz) - LoopRate(Open, hz), spec = a * hz * hz / ((hz * hz) + (fd * fd));
            Assert.True(Math.Abs(extra - spec) <= Math.Max(1.0, spec * 0.1), $"damping {damping} at {hz} Hz: {extra:0.0} dB/s against {spec:0.0}");
        }

        Assert.Equal(LoopRate(Open, 1000), LoopRate(Open with { Damping = 1 }, 1000), 9);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Damping_0_is_heard_in_the_tail_as_the_measured_extra_rate()
    {
        // a third of an octave of one impulse response has few modes: both sides together
        double[][] plain = [Ir(Open, 4), Ir(Open, 4, true)], dark = [Ir(Open with { Damping = 0 }, 4), Ir(Open with { Damping = 0 }, 4, true)];
        foreach ((double lo, double hi, double hz) in new[] { (891.0, 1122.0, 1000.0), (3564.0, 4490.0, 4000.0) })
        {
            double extra = (Rate60(dark[0], lo, hi, 0.1) + Rate60(dark[1], lo, hi, 0.1) - Rate60(plain[0], lo, hi, 0.1) - Rate60(plain[1], lo, hi, 0.1)) / 2;
            double spec = 58.6 * hz * hz / ((hz * hz) + (1202.0 * 1202));
            Assert.True(Math.Abs((extra / spec) - 1) <= 0.12, $"{hz} Hz: {extra:0.0} dB/s against {spec:0.0}");
        }
    }

    [Fact]
    public void Colour_below_half_takes_the_lows_sooner_and_half_is_neutral()
    {
        foreach (double hz in new[] { 250.0, 1000, 1776, 4000 })
        {
            double extra = LoopRate(Open with { Colour = 0 }, hz) - LoopRate(Open, hz), spec = 27.4 * 1776 * 1776 / ((hz * hz) + (1776.0 * 1776));
            Assert.True(Math.Abs(extra - spec) <= Math.Max(0.4, spec * 0.08), $"colour 0 at {hz} Hz: {extra:0.0} against {spec:0.0}");
        }

        Assert.Equal(Ir(Open, 0.5), Ir(Open with { Colour = 0.8 }, 0.5));
    }

    [Theory]
    [InlineData(0, 673)]
    [InlineData(0.1, 3756)]
    [InlineData(0.166, 5499)]
    [InlineData(0.3, 8486)]
    [InlineData(0.5, 11867)]
    public void The_starting_spectrum_is_low_passed_at_the_measured_point(double damping, double hz)
    {
        double a = ReverbNectar.Make(Open with { Damping = damping }, Rate, false).StartPole;
        Assert.Equal(-3.0103, 20 * Math.Log10(Mag([1 - a, 0, -a], hz)), 0.01);
        Assert.Equal(0, ReverbNectar.Make(Open, Rate, false).StartPole);
    }

    [Theory]
    [InlineData(0.1, 2602, 0.6933)]
    [InlineData(0.163, 4003, 0.5740)]
    [InlineData(0.3, 6901, 0.4017)]
    [InlineData(0.6, 13398, 0.2253)]
    public void The_high_cut_is_a_first_order_low_pass_with_the_measured_pole(double knob, double hz, double pole)
    {
        double a = ReverbNectar.Make(Open with { HighCut = knob }, Rate, false).HighCut;
        Assert.Equal(pole, a, 0.003);
        Assert.Equal(-3.0103, 20 * Math.Log10(Mag([1 - a, 0, -a], hz)), 0.1);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void The_cuts_are_in_hertz_at_every_rate_and_a_high_cut_of_1_is_off(int rate)
    {
        Assert.Equal(0, ReverbNectar.Make(Open, rate, false).HighCut);
        Assert.Equal(0, ReverbNectar.Make(Open with { HighCut = 0.99 }, rate, false).HighCut);
        double MagAt(double b0, double b1, double a1, double hz)
        {
            Complex z1 = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / rate);
            return ((b0 + (b1 * z1)) / (1 + (a1 * z1))).Magnitude;
        }

        foreach ((double knob, double hz) in new[] { (0.163, 3970.8), (0.6, 13410.0), (0.97, 21402.0) })
        {
            double a = ReverbNectar.Make(Open with { HighCut = knob }, rate, false).HighCut;
            Assert.Equal(-3.0103, 20 * Math.Log10(MagAt(1 - a, 0, -a, hz)), 0.05);
        }

        foreach ((double knob, double hz) in new[] { (0.05, 168.45), (0.75, 2246.75) })
        {
            double a = ReverbNectar.Make(Open with { LowCut = knob }, rate, false).LowCut, g = (1 + a) / 2;
            Assert.Equal(-3.0103, 20 * Math.Log10(MagAt(g, -g, -a, hz)), 0.05);
        }
    }

    [Theory]
    [InlineData(0.05, 168)]
    [InlineData(0.2297, 703)]
    [InlineData(0.4719, 1424)]
    [InlineData(0.75, 2246)]
    public void The_low_cut_is_a_first_order_high_pass_at_the_measured_point(double knob, double hz)
    {
        double a = ReverbNectar.Make(Open with { LowCut = knob }, Rate, false).LowCut, g = (1 + a) / 2;
        Assert.Equal(-3.0103, 20 * Math.Log10(Mag([g, -g, -a], hz)), 0.05);
    }

    [Theory]
    [InlineData(0.086, 0.402)]
    [InlineData(0.2267, 0.402)]
    [InlineData(0.02, 0.402)]
    [InlineData(0.086, 0.1)]
    [InlineData(0.086, 1)]
    [InlineData(0.2267, 0.7)]
    public void The_energy_follows_the_T60_from_the_measured_starting_power(double decay, double size)
    {
        double t0 = T0(decay, size), e = Ir(Open with { Decay = decay, Size = size }, (t0 * 2) + 1).Sum(v => v * v);
        double spec = -32.3 - (4.9 * Math.Log10(size / 0.402)) + (10 * Math.Log10(Rate * t0 / 13.8));
        Assert.True(Math.Abs((10 * Math.Log10(e)) - spec) <= 1.0, $"energy {10 * Math.Log10(e):0.0} dB against {spec:0.0} dB");
    }

    [Fact]
    public void Diffusion_sets_the_early_part()
    {
        double full = ReverbNectar.Make(Open, Rate, false).Early, half = ReverbNectar.Make(Open with { Diffusion = 0.5 }, Rate, false).Early;
        Assert.Equal(-13, 20 * Math.Log10(half / full), 0.1);
        double[] none = Ir(Open with { Diffusion = 0 }, 0.2);
        Assert.Equal(49.6, Array.FindIndex(none, v => v != 0) * 1000.0 / Rate, 0.1);
    }

    [Fact]
    public void The_reverb_is_linear_deterministic_and_its_sides_do_not_correlate()
    {
        double[] x = new double[Rate * 2];
        for (int i = 0; i < x.Length; i += 4410) x[i] = 1 - (i % 3 * 0.4);
        NectarKnobs k = new();
        double[] y = ReverbNectar.Wet(k, x, Rate, false), quiet = ReverbNectar.Wet(k, [.. x.Select(v => v * 0.1122)], Rate, false);
        double peak = y.Max(Math.Abs);
        for (int i = 0; i < y.Length; i++) Assert.True(Math.Abs((y[i] * 0.1122) - quiet[i]) <= peak * 1e-12);
        Assert.Equal(y, ReverbNectar.Wet(k, x, Rate, false));
        double[] l = Ir(k, 3), r = Ir(k, 3, true);
        double lr = l.Zip(r, (a, b) => a * b).Sum(), ll = l.Sum(v => v * v), rr = r.Sum(v => v * v);
        Assert.True(Math.Abs(lr / Math.Sqrt(ll * rr)) < 0.05, $"correlation {lr / Math.Sqrt(ll * rr):0.000}");
        Assert.True(Math.Abs(10 * Math.Log10(ll / rr)) < 0.5, $"left against right {10 * Math.Log10(ll / rr):0.00} dB");
    }

    // the same numbers are in web/lib/test/clientside-reverb-nectar.test.mjs: the twin computes the same doubles
    [Theory]
    [InlineData(false, false, 2.0050383608146811, -0.0038683821173280640)]
    [InlineData(false, true, 1.0812810875872079, 0.0049965735728760528)]
    [InlineData(true, false, 0.70136234576249157, -0.018920783260018944)]
    [InlineData(true, true, 2.2237601621795404, -0.0095114511161588696)]
    public void The_twin_gives_the_same_doubles(bool large, bool right, double weighted, double at12345)
    {
        double[] x = new double[22050];
        for (int i = 0; i < x.Length; i += 1001) x[i] = ((i % 5) - 2) * 0.25;
        NectarKnobs k = large ? new(0.1, 0.8, 0.02, 0.7, 0.9, 0.4, 0.1, 0.4, 1, 1) : new(0.05, 0.4, 0.03, 0.33, 0.8, 0.3, 0.05, 0.2, 1, 1);
        double[] y = ReverbNectar.Wet(k, x, Rate, right);
        double sum = 0;
        for (int i = 0; i < y.Length; i++) sum += y[i] * ((i % 7) + 1);
        Assert.Equal(weighted, sum);
        Assert.Equal(at12345, y[12345]);
    }

    // a band pass (Q 1.4) run twice, as in the measurement
    private static double[] Band(double[] x, double hz)
    {
        double w0 = 2 * Math.PI * hz / Rate, al = Math.Sin(w0) / (2 * 1.4), a0 = 1 + al, b0 = al / a0, b2 = -al / a0, a1 = -2 * Math.Cos(w0) / a0, a2 = (1 - al) / a0;
        double[] y = (double[])x.Clone();
        for (int pass = 0; pass < 2; pass++)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < y.Length; i++)
            {
                double v = (b0 * y[i]) + (b2 * x2) - (a1 * y1) - (a2 * y2);
                x2 = x1;
                x1 = y[i];
                y2 = y1;
                y1 = v;
                y[i] = v;
            }
        }

        return y;
    }

    private static double WindowDb(double[] y, double fromMs, double toMs)
    {
        int a = (int)Math.Round(fromMs * Rate / 1000), b = (int)Math.Round(toMs * Rate / 1000);
        double e = 0;
        for (int i = a; i < b; i++) e += y[i] * y[i];
        return 10 * Math.Log10(e / (b - a));
    }

    // measured at size 0.8 (low cut 0.1, predelay 0.1, decay 0.2, damping 0.5; bands 262-2093 Hz, both sides): 40-80 ms after the input -1.4 dB and
    // 100-400 ms +2.5 dB re 300-600 ms. Without the early fill 40-80 ms is near -9 dB: the lines answer late
    [Fact]
    public void Above_size_0402_the_early_fill_gives_the_measured_level_before_the_first_pass()
    {
        NectarKnobs k = new(LowCut: 0.1, HighCut: 1, Predelay: 0.1, Size: 0.8, Diffusion: 1, Colour: 0.5, Decay: 0.2, Damping: 0.5);
        List<double> early = [], body = [];
        foreach (bool right in new[] { false, true })
        {
            double[] h = Ir(k, 1, right);
            foreach (double hz in new[] { 262.0, 523, 1046, 2093 })
            {
                double[] y = Band(h, hz);
                double tail = WindowDb(y, 300, 600);
                early.Add(WindowDb(y, 40, 80) - tail);
                body.Add(WindowDb(y, 100, 400) - tail);
            }
        }

        Assert.True(Math.Abs(early.Average() - -1.4) <= 2, $"40-80 ms {early.Average():0.0} dB, measured -1.4 dB");
        Assert.True(Math.Abs(body.Average() - 2.5) <= 1, $"100-400 ms {body.Average():0.0} dB, measured 2.5 dB");
    }

    // the decay (dB/s) of a band: a straight line through the 50 ms levels from 300 ms to 2.3 s
    private static double BandDecay(double[] y)
    {
        List<(double T, double Db)> p = [];
        for (int t = 300; t < 2300; t += 50) p.Add((t / 1000.0, WindowDb(y, t, t + 50)));
        return -Fit(p).Slope;
    }

    // measured at size 0.8 with clicks (low cut 0.1, predelay 0.1, decay 0.2, damping 0.5, both sides): 8 kHz decays at 14.4 dB/s and 12 kHz at 17.0,
    // and at 300-600 ms they are 1.8 and 3.1 dB under 1 kHz (each against the same band of the input). The damping rates and the low pass on the
    // starting spectrum measured at 0.402 gave 16.1 and 20.7 dB/s and 3.3 and 6.3 dB
    [Fact]
    public void Above_size_0402_the_highs_decay_and_start_as_measured()
    {
        NectarKnobs k = new(LowCut: 0.1, HighCut: 1, Predelay: 0.1, Size: 0.8, Diffusion: 1, Colour: 0.5, Decay: 0.2, Damping: 0.5);
        double[] x = Impulse(3);
        var decay = new Dictionary<double, double>();
        var level = new Dictionary<double, double>();
        foreach (bool right in new[] { false, true })
        {
            double[] h = ReverbNectar.Wet(k, x, Rate, right);
            foreach (double hz in new[] { 1000.0, 8000, 12000 })
            {
                double[] y = Band(h, hz), input = Band(x, hz);
                decay[hz] = decay.GetValueOrDefault(hz) + (BandDecay(y) / 2);
                level[hz] = level.GetValueOrDefault(hz) + ((WindowDb(y, 300, 600) - (10 * Math.Log10(input.Sum(v => v * v)))) / 2);
            }
        }

        Assert.True(Math.Abs((decay[8000] / 14.4) - 1) <= 0.07, $"8 kHz {decay[8000]:0.0} dB/s, measured 14.4");
        Assert.True(Math.Abs((decay[12000] / 17.0) - 1) <= 0.07, $"12 kHz {decay[12000]:0.0} dB/s, measured 17.0");
        Assert.True(Math.Abs(level[8000] - level[1000] - -1.8) <= 1.5, $"8 kHz {level[8000] - level[1000]:0.0} dB re 1 kHz, measured -1.8");
        Assert.True(Math.Abs(level[12000] - level[1000] - -3.1) <= 1.5, $"12 kHz {level[12000] - level[1000]:0.0} dB re 1 kHz, measured -3.1");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.402, false)]
    [InlineData(0.403, true)]
    [InlineData(1, true)]
    public void The_early_fill_is_only_there_above_size_0402(double size, bool filled)
    {
        foreach (bool right in new[] { false, true }) Assert.Equal(filled, ReverbNectar.Make(Open with { Size = size }, Rate, right).Fill.Length > 0);
    }

    [Fact]
    public void Extreme_knobs_stay_finite_and_die_away()
    {
        foreach (NectarKnobs k in new[] { new NectarKnobs(1, 0, 1, 0, 0, 0, 0, 0, 1, 1), new NectarKnobs(0, 1, 0, 1, 1, 1, 1, 1, 1, 1), new NectarKnobs(Size: 0) })
        {
            foreach (int rate in new[] { 8000, 96000 })
            {
                double[] y = ReverbNectar.Wet(k, Impulse(0.5).Concat(new double[rate * 3]).ToArray(), rate, true);
                Assert.All(y, v => Assert.True(double.IsFinite(v)));
                Assert.True(y.Skip(y.Length - 100).Max(Math.Abs) < y.Max(Math.Abs), $"{k} at {rate} Hz does not die away");
            }
        }
    }

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static async Task<StereoBuffer> Render(string body, short[] left, short[] right, int firstBar, int bars)
    {
        BlockNode block = Parse(Song(body)).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], Rate, Rate, firstBar, bars, new HashSet<int>(Enumerable.Range(1, 8)),
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    private const string Nectar = "  room { model nectar }\n  nectar { size 0.33  decay 0.05  damping 0.2  colour 0.3  low-cut 0.05  high-cut 0.4  wet 0.6  dry 0.8 }\n";

    [Fact]
    public async Task The_block_mixes_dry_and_wet_linearly_and_a_range_build_gives_the_bars_of_the_full_build()
    {
        short[] l = new short[Rate * 3], r = new short[Rate * 3];
        for (int i = Rate * 2; i < l.Length; i++)
        {
            l[i] = (short)((i % 211) * 40 * (i % 3 == 0 ? 1 : -1));
            r[i] = (short)((i % 97) * 50);
        }

        StereoBuffer full = await Render(Nectar, l, r, 1, 3), again = await Render(Nectar, l, r, 1, 3);
        Assert.Equal(full.Left, again.Left);
        StereoBuffer range = await Render(Nectar, l[(2 * Rate)..], r[(2 * Rate)..], 3, 1);
        Assert.Equal(full.Left[(2 * Rate)..], range.Left);
        Assert.Equal(full.Right[(2 * Rate)..], range.Right);
        Assert.Equal((short)Math.Round(l[2 * Rate] * 0.8), full.Left[2 * Rate]);

        NectarKnobs k = new(0.05, 0.4, 0, 0.33, 1, 0.3, 0.05, 0.2, 0.8, 0.6);
        double[] wet = ReverbNectar.Wet(k, [.. l.Select(v => (double)v)], Rate, false);
        for (int i = 0; i < l.Length; i += 997) Assert.Equal(FixedAudio.Clip((long)Math.Round((l[i] * 0.8) + (wet[i] * 0.6))), full.Left[i]);
    }

    [Fact]
    public async Task The_right_input_feeds_the_right_tail_and_the_left_side_stays_its_own()
    {
        short[] l = new short[Rate], r = new short[Rate];
        for (int i = 100; i < 400; i++) r[i] = (short)((i % 37) * 300 * (i % 2 == 0 ? 1 : -1));

        StereoBuffer both = await Render(Nectar, l, r, 1, 1);
        Assert.All(both.Left, v => Assert.Equal(0, v));

        NectarKnobs k = new(0.05, 0.4, 0, 0.33, 1, 0.3, 0.05, 0.2, 0.8, 0.6);
        double[] wet = ReverbNectar.Wet(k, [.. r.Select(v => (double)v)], Rate, true);
        for (int i = 0; i < r.Length; i += 193) Assert.Equal(FixedAudio.Clip((long)Math.Round((r[i] * 0.8) + (wet[i] * 0.6))), both.Right[i]);
        Assert.Contains(both.Right[(Rate / 2)..], v => v != 0);
    }

    [Fact]
    public async Task The_ample_model_is_the_room_of_before()
    {
        short[] l = new short[Rate], r = new short[Rate];
        l[0] = r[0] = 10000;
        StereoBuffer plain = await Render("  room { time 1 s }\n", l, r, 1, 1), named = await Render("  room { time 1 s  model ample }\n", l, r, 1, 1);
        Assert.Equal(plain.Left, named.Left);
        Assert.Equal(plain.Right, named.Right);
    }

    [Fact]
    public void The_language_takes_the_nectar_section_only_with_the_model_and_names_what_the_model_does_not_read()
    {
        static IEnumerable<Diagnostic> Errors(string body) => Parse(Song(body)).Diagnostics.Where(d => d.Severity == Severity.Error);
        static IEnumerable<Diagnostic> Ignored(string body) => Parse(Song(body)).Diagnostics.Where(d => d.Severity == Severity.Warning && d.Code == "AMP2106");
        Assert.Empty(Errors(Nectar));
        Assert.Empty(Errors("  room { model nectar }\n"));
        Assert.Contains(Ignored("  nectar { decay 0.1 }\n  room { time 1 s }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Ignored("  mix 30 %\n" + Nectar), d => d.Code == "AMP2106" && d.Message.Contains("mix", StringComparison.Ordinal));
        Assert.Contains(Ignored("  size 40 %\n" + Nectar), d => d.Code == "AMP2106");
        Assert.Contains(Ignored("  room { model nectar  time 2 s }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Ignored("  room { model nectar }\n  tone { low-cut 100 Hz }\n"), d => d.Code == "AMP2106");
        BlockNode outside = Parse(Song("  room { model nectar }\n  nectar { decay 1.5 }\n")).Blocks.Single(b => b.Name == "v");
        AmpleException e = Assert.Throws<AmpleException>(() => SynthPatchReader.ReadReverb("v", outside.Sections, EngineRig.Spec.Templates["reverb"].Sections));
        Assert.Contains("decay 1.5 is outside 0 to 1", e.Message, StringComparison.Ordinal);
    }

    private const string Moving =
        "  room { model nectar }\n  nectar { size 0.402  decay 0.2267  damping 0.166  high-cut 0.163  low-cut 0.4953  wet 1  dry 0"
        + "  modulation-rate 0.7 Hz  modulation-depth 1.2 ms }\n";

    private static double[] Held(double hz, double seconds, double tail)
    {
        double[] x = new double[(int)((seconds + tail) * Rate)];
        for (int i = 0; i < seconds * Rate; i++) x[i] = 0.3 * Math.Sin(2 * Math.PI * hz * i / Rate);
        return x;
    }

    [Fact]
    public void Without_a_rate_or_a_depth_the_lines_stand_still_bit_for_bit()
    {
        NectarKnobs song = new(LowCut: 0.4953, HighCut: 0.163, Decay: 0.2267, Damping: 0.166);
        double[] x = Held(698.5, 0.5, 1.5);
        foreach (bool right in new[] { false, true })
        {
            double[] still = ReverbNectar.Wet(song, x, Rate, right);
            Assert.Equal(still, ReverbNectar.Wet(song with { ModulationRate = 0.7 }, x, Rate, right, 12345));
            Assert.Equal(still, ReverbNectar.Wet(song with { ModulationDepth = 1.2 }, x, Rate, right, 12345));
        }
    }

    [Fact]
    public void Moving_lines_change_the_tail_of_a_held_note_and_ring_less_on_its_pitch()
    {
        NectarKnobs still = new(LowCut: 0.4953, HighCut: 0.163, Decay: 0.2267, Damping: 0.166, Wet: 1, Dry: 0);
        NectarKnobs moving = still with { ModulationRate = 0.7, ModulationDepth = 1.2 };
        double[] x = Held(698.5, 2, 4);
        double[] a = ReverbNectar.Wet(still, x, Rate, false), b = ReverbNectar.Wet(moving, x, Rate, false);
        Assert.Equal(a[..(Rate / 50)], b[..(Rate / 50)]);
        Assert.NotEqual(a, b);

        // the share of the tail (3 to 5 s) within 3 Hz of the note: a still network keeps more of it on the pitch
        static double Share(double[] y)
        {
            int from = 3 * Rate, n = 2 * Rate;
            double[] w = new double[n];
            double all = 0;
            for (int i = 0; i < n; i++)
            {
                w[i] = y[from + i] * (0.5 - (0.5 * Math.Cos(2 * Math.PI * i / n)));
                all += w[i] * w[i];
            }

            // the bins within 3 Hz of the note (0.5 Hz apart), one-sided, against all the power (Parseval: n x the sum of squares, half on each side)
            double near = 0;
            for (int k = (int)((698.5 - 3) * n / Rate); k <= (int)((698.5 + 3) * n / Rate); k++)
            {
                Complex sum = Complex.Zero;
                for (int t = 0; t < n; t++) sum += w[t] * Complex.FromPolarCoordinates(1, -2 * Math.PI * k * t / n);
                near += sum.Magnitude * sum.Magnitude;
            }

            return near / (n * all / 2);
        }

        Assert.True(Share(b) < Share(a) - 0.05, $"still {Share(a):F3}, moving {Share(b):F3}");
    }

    [Fact]
    public async Task Moving_lines_run_on_the_song_clock_so_a_range_build_gives_the_bars_of_the_full_build()
    {
        short[] l = new short[Rate * 3], r = new short[Rate * 3];
        for (int i = Rate * 2; i < l.Length; i++)
        {
            l[i] = (short)((i % 211) * 40 * (i % 3 == 0 ? 1 : -1));
            r[i] = (short)((i % 97) * 50);
        }

        StereoBuffer full = await Render(Moving, l, r, 1, 3), range = await Render(Moving, l[(2 * Rate)..], r[(2 * Rate)..], 3, 1);
        Assert.Equal(full.Left[(2 * Rate)..], range.Left);
        Assert.Equal(full.Right[(2 * Rate)..], range.Right);
        Assert.DoesNotContain(Parse(Song(Moving)).Diagnostics, d => d.Severity == Severity.Error);
    }

    private const string Tank =
        "  room { model nectar }\n  nectar { size 0.402  decay 0.2267  damping 0.166  high-cut 0.163  low-cut 0.4953  wet 1  dry 0"
        + "  modulation-rate 1 Hz  modulation-depth 1 ms  shape tank }\n";

    // kit H: a click (one sample) into the measured room with diffusion 0, decay 0.5, damping 1, at sizes 0.2, 0.402 and 0.8: the first echoes per side
    [Theory]
    [InlineData(0.2, new[] { 1520, 2317, 3337, 4296 }, new[] { 1419, 2557, 3616, 4395 })]
    [InlineData(0.402, new[] { 2317, 3570, 5173, 6680, 8501, 10032, 11916, 13539, 15109, 16395, 18219, 19723, 21571, 23138, 25078 }, new[] { 2160, 3946, 5612, 6837 })]
    [InlineData(0.8, new[] { 3911, 6076, 8844, 11449 }, new[] { 3640, 6725, 9604, 11718 })]
    public void The_tank_answers_a_click_at_the_measured_echo_times(double size, int[] left, int[] right)
    {
        NectarKnobs k = new(Size: size, Diffusion: 0, Decay: 0.5, Damping: 1, Wet: 1, Dry: 0, Shape: "tank");
        double[] x = new double[Rate];
        x[0] = 0.5;
        foreach ((bool side, int[] want) in new[] { (false, left), (true, right) })
        {
            double[] y = ReverbNectar.Wet(k, x, Rate, side);
            double peak = y.Max(Math.Abs);
            List<int> echoes = [];
            for (int i = 1; i < y.Length - 1 && echoes.Count < want.Length; i++)
            {
                if (Math.Abs(y[i]) > 0.3 * peak && Math.Abs(y[i]) >= Math.Abs(y[i - 1]) && Math.Abs(y[i]) >= Math.Abs(y[i + 1])) echoes.Add(i);
            }

            Assert.Equal(want.Length, echoes.Count);
            for (int j = 0; j < want.Length; j++) Assert.InRange(echoes[j], want[j] - 4, want[j] + 4);
        }
    }

    [Fact]
    public void The_lines_shape_is_the_default_and_the_tank_is_another_room()
    {
        NectarKnobs lines = new(LowCut: 0.4953, HighCut: 0.163, Decay: 0.2267, Damping: 0.166);
        double[] x = Held(698.5, 0.5, 1.5);
        Assert.Equal(ReverbNectar.Wet(lines, x, Rate, false), ReverbNectar.Wet(lines with { Shape = "lines" }, x, Rate, false));
        Assert.NotEqual(ReverbNectar.Wet(lines, x, Rate, false), ReverbNectar.Wet(lines with { Shape = "tank" }, x, Rate, false));
    }

    [Fact]
    public async Task The_tank_runs_on_the_song_clock_so_a_range_build_gives_the_bars_of_the_full_build()
    {
        short[] l = new short[Rate * 3], r = new short[Rate * 3];
        for (int i = Rate * 2; i < l.Length; i++)
        {
            l[i] = (short)((i % 211) * 40 * (i % 3 == 0 ? 1 : -1));
            r[i] = (short)((i % 97) * 50);
        }

        StereoBuffer full = await Render(Tank, l, r, 1, 3), range = await Render(Tank, l[(2 * Rate)..], r[(2 * Rate)..], 3, 1);
        Assert.Equal(full.Left[(2 * Rate)..], range.Left);
        Assert.Equal(full.Right[(2 * Rate)..], range.Right);
        Assert.DoesNotContain(Parse(Song(Tank)).Diagnostics, d => d.Severity == Severity.Error);
    }
}
