using System.Runtime.Intrinsics;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The fast paths of the twins that cost the most in a song: the same operations in the same order for every sample as the plain loop beside the twin, so the same bits.
/// They run where nothing moves (no ramp of a retune, no curve on the mix); the plain loop does the rest and is the reference of the tests. Both read and write the
/// same fields in the same form, so one can go on where the other stopped, also from a saved state. No fused multiply-add: it rounds once where the plain loop rounds twice.
/// </summary>
public static partial class StreamingEffects
{
    /// <summary>Makes a twin play with its plain loop only: the reference a test compares the fast path with.</summary>
    /// <param name="twin">The twin.</param>
    /// <returns>True when the twin has a fast path that is now off.</returns>
    internal static bool PlainOnly(IStreamingEffect twin)
    {
        if (twin is OffRateStream wrapped) return PlainOnly(wrapped.Inner);
        if (twin is not IFastPath fast) return false;
        fast.Plain = true;
        return true;
    }

    // a twin with a fast path beside its plain loop
    private interface IFastPath
    {
        bool Plain { get; set; }
    }

    // the triangle of the engine (AudioEffects.Triangle) for a phase that goes up by one: the same whole numbers without a division per sample
    private struct TriangleWalk
    {
        private readonly int period;
        private readonly long half, step, rest;
        private long value, over;   // value * half + over is the number the engine divides
        private int phase;

        public TriangleWalk(int phase, int period)
        {
            this.period = period;
            this.phase = phase;
            half = Math.Max(1, period / 2);
            (step, rest) = Math.DivRem(32767L, half);
            Start();
        }

        public readonly int Value => (int)value;

        public void Next()
        {
            phase++;
            if (phase == period) phase = 0;
            if (phase == 0 || phase == half)
            {
                Start();
                return;
            }

            if (phase < half)
            {
                value += step;
                over += rest;
                if (over < half) return;
                over -= half;
                value++;
                return;
            }

            value -= step;
            over -= rest;
            if (over >= 0) return;
            over += half;
            value--;
        }

        private void Start() => (value, over) = Math.DivRem((phase < half ? phase : period - phase) * 32767L, half);
    }

    private sealed partial class ModDelayStream : IFastPath
    {
        public bool Plain { get; set; }

        // how many frames of a buffer the plain loop does: the ramp of a retune, the frames before 0, and all of them with a curve on the mix
        private int PlainFrames(int frames, long first) =>
            Plain || MixCurve is not null || Moves ? frames : (int)Math.Min(frames, Math.Max(mixRamp.Left, first < 0 ? -first : 0));

        private void FastFloat(Span<float> interleaved, int frames, long first)
        {
            double dry = 10000 - mix, wet = mix, back = feedback;
            for (int ch = 0; ch < channels; ch++)
            {
                double[] x0 = xsF[ch], w0 = wsF[ch], source = feedback > 0 ? w0 : x0;
                int slot = Wrap(first, size);
                TriangleWalk swing = new(Wrap(first + (rightAhead && ch == 1 ? (long)period / 4 : 0), period), period);
                for (int f = 0, at = ch; f < frames; f++, at += channels)
                {
                    long i = first + f;
                    double x = interleaved[at] * 32768.0, delayed = 0;
                    long position = (i * 256) - DelayOf(swing.Value);
                    x0[slot] = x;
                    if (position >= 0)
                    {
                        int frac = (int)(position & 255), from = SlotOf(slot, i - (position >> 8)), next = from + 1 == size ? 0 : from + 1;
                        delayed = ((source[from] * (256 - frac)) + (source[next] * frac)) / 256.0;
                    }

                    w0[slot] = x + (delayed * back / 10000.0);
                    interleaved[at] = (float)(((x * dry / 10000.0) + (delayed * wet / 10000.0)) / 32768.0);
                    if (++slot == size) slot = 0;
                    swing.Next();
                }
            }
        }

        private void FastSteps(Span<int> interleaved, int frames, long first)
        {
            long dry = 10000 - mix, wet = mix, back = feedback;
            for (int ch = 0; ch < channels; ch++)
            {
                int[] x0 = xs[ch], w0 = ws[ch], source = feedback > 0 ? w0 : x0;
                int slot = Wrap(first, size);
                TriangleWalk swing = new(Wrap(first + (rightAhead && ch == 1 ? (long)period / 4 : 0), period), period);
                for (int f = 0, at = ch; f < frames; f++, at += channels)
                {
                    long i = first + f, position = (i * 256) - DelayOf(swing.Value), delayed = 0;
                    int x = interleaved[at];
                    x0[slot] = x;
                    if (position >= 0)
                    {
                        int frac = (int)(position & 255), from = SlotOf(slot, i - (position >> 8)), next = from + 1 == size ? 0 : from + 1;
                        delayed = ((source[from] * (long)(256 - frac)) + (source[next] * (long)frac)) >> 8;
                    }

                    w0[slot] = (int)(x + (delayed * back / 10000));
                    interleaved[at] = FixedAudio.Clip((int)((x * dry / 10000) + (delayed * wet / 10000)));
                    if (++slot == size) slot = 0;
                    swing.Next();
                }
            }
        }

        private long DelayOf(int triangle) => Math.Max(2 * 256, (baseSamples * 256) + (((triangle - 16384L) * depth * 256) >> 14));

        // the slot of the frame that lies `behind` frames before the one of this slot; more than one ring back only with an LFO of a few frames
        private int SlotOf(int slot, long behind)
        {
            long at = slot - behind;
            while (at < 0) at += size;
            return (int)at;
        }
    }

    private sealed partial class ReverbStream : IFastPath
    {
        // the most frames of one round: no ring is as short as this at a song rate, and what a round reads from a ring was written before it
        private const int Round = 128;

        public bool Plain { get; set; }

        private int PlainFrames(int frames) => Plain || MixCurve is not null || combs[0].Length != 8 ? frames : Math.Min(frames, mixRamp.Left);

        // the frames that every ring still has before its end, so a round never goes round one
        private static int ToTheEnds<T>(T[][] rings, int[] at, int n)
        {
            for (int k = 0; k < rings.Length; k++) n = Math.Min(n, rings[k].Length - at[k]);
            return n;
        }

        private static void MoveOn<T>(T[][] rings, int[] at, int n)
        {
            for (int k = 0; k < rings.Length; k++) at[k] = at[k] + n == rings[k].Length ? 0 : at[k] + n;
        }

        private void FastFloat(Span<float> interleaved, int frames, int ch)
        {
            double gainD = gain / 32768.0, feedbackD = feedback / 32768.0, damping = Damping / 32768.0, k0 = lowCoefficient / 32768.0, mx = mix;
            Span<double> dry = stackalloc double[Round], feed = stackalloc double[Round], sum = stackalloc double[Round];
            double[][] rings = combsF[ch], alls = passesF[ch];
            double[] store = storesF[ch];
            for (int done = 0, n; done < frames; done += n)
            {
                n = ToTheEnds(alls, passAt[ch], ToTheEnds(rings, combAt[ch], Math.Min(Round, frames - done)));
                Span<float> part = interleaved[(done * channels)..];
                double low = lowF[ch];
                for (int f = 0; f < n; f++)
                {
                    double x = part[(f * channels) + ch] * 32768.0;
                    dry[f] = x;
                    low = Vanishing.Settled(low + (k0 * (x - low)));
                    feed[f] = (x - low) * gainD;
                }

                lowF[ch] = low;
                Span<double> wet = sum[..n];
                wet.Clear();
                for (int k = 0; k < rings.Length; k++) Add(wet, rings[k].AsSpan(combAt[ch][k], n));
                for (int k = 0; k < rings.Length; k += 4)
                {
                    Combs(
                        feed[..n], rings[k].AsSpan(combAt[ch][k], n), rings[k + 1].AsSpan(combAt[ch][k + 1], n), rings[k + 2].AsSpan(combAt[ch][k + 2], n),
                        rings[k + 3].AsSpan(combAt[ch][k + 3], n), store.AsSpan(k, 4), damping, feedbackD);
                }

                for (int k = 0; k < alls.Length; k++) AllPass(wet, alls[k].AsSpan(passAt[ch][k], n));
                MoveOn(rings, combAt[ch], n);
                MoveOn(alls, passAt[ch], n);
                for (int f = 0; f < n; f++) part[(f * channels) + ch] = (float)((dry[f] + (wet[f] * mx / 10000.0)) / 32768.0);
            }
        }

        private static void Add(Span<double> sum, ReadOnlySpan<double> ring)
        {
            int f = 0;
            if (Vector256.IsHardwareAccelerated)
            {
                for (; f <= sum.Length - 4; f += 4) (Vector256.Create<double>(sum.Slice(f, 4)) + Vector256.Create(ring.Slice(f, 4))).CopyTo(sum[f..]);
            }

            for (; f < sum.Length; f++) sum[f] += ring[f];
        }

        // Vanishing.Settled for four numbers: a number that is as good as nothing, and a zero below zero, become 0
        private static Vector256<double> Settled(Vector256<double> v) =>
            Vector256.AndNot(v, Vector256.LessThan(Vector256.Abs(v), Vector256.Create(Vanishing.Limit)));

        // four damped combs side by side: each one waits for its own frame before, the four do not wait for each other
        private static void Combs(
            ReadOnlySpan<double> feed, Span<double> r0, Span<double> r1, Span<double> r2, Span<double> r3, Span<double> store, double damping, double feedback)
        {
            int n = feed.Length;
            r0 = r0[..n];
            r1 = r1[..n];
            r2 = r2[..n];
            r3 = r3[..n];
            if (Vector256.IsHardwareAccelerated)
            {
                Vector256<double> keep = Vector256.Create(1 - damping), damp = Vector256.Create(damping), back = Vector256.Create(feedback);
                Vector256<double> s = Vector256.Create<double>(store);
                for (int f = 0; f < n; f++)
                {
                    s = Settled((Vector256.Create(r0[f], r1[f], r2[f], r3[f]) * keep) + (s * damp));
                    Vector256<double> y = Vector256.Create(feed[f]) + (s * back);
                    Vector128<double> low = y.GetLower(), high = y.GetUpper();
                    r0[f] = low.ToScalar();
                    r1[f] = low.GetElement(1);
                    r2[f] = high.ToScalar();
                    r3[f] = high.GetElement(1);
                }

                s.CopyTo(store);
                return;
            }

            double a = store[0], b = store[1], c = store[2], d = store[3], rest = 1 - damping;
            for (int f = 0; f < n; f++)
            {
                double x = feed[f];
                a = Vanishing.Settled((r0[f] * rest) + (a * damping));
                b = Vanishing.Settled((r1[f] * rest) + (b * damping));
                c = Vanishing.Settled((r2[f] * rest) + (c * damping));
                d = Vanishing.Settled((r3[f] * rest) + (d * damping));
                r0[f] = x + (a * feedback);
                r1[f] = x + (b * feedback);
                r2[f] = x + (c * feedback);
                r3[f] = x + (d * feedback);
            }

            (store[0], store[1], store[2], store[3]) = (a, b, c, d);
        }

        private static void AllPass(Span<double> wet, Span<double> ring)
        {
            int f = 0;
            if (Vector256.IsHardwareAccelerated)
            {
                Vector256<double> half = Vector256.Create(0.5);
                for (; f <= wet.Length - 4; f += 4)
                {
                    Vector256<double> delayed = Vector256.Create<double>(ring.Slice(f, 4)), input = Vector256.Create<double>(wet.Slice(f, 4));
                    (delayed - input).CopyTo(wet[f..]);
                    Settled(input + (delayed * half)).CopyTo(ring[f..]);
                }
            }

            for (; f < wet.Length; f++)
            {
                double delayed = ring[f], input = wet[f];
                wet[f] = delayed - input;
                ring[f] = Vanishing.Settled(input + (delayed * 0.5));
            }
        }

        // the whole numbers of ample 1 and 2: 64-bit products and shifts, which a processor does not do faster in vectors, so four combs side by side in the plain registers
        private void FastSteps(Span<int> interleaved, int frames, int ch)
        {
            Span<long> feed = stackalloc long[Round], sum = stackalloc long[Round];
            long[][] rings = combs[ch], alls = passes[ch];
            for (int done = 0, n; done < frames; done += n)
            {
                n = ToTheEnds(alls, passAt[ch], ToTheEnds(rings, combAt[ch], Math.Min(Round, frames - done)));
                Span<int> part = interleaved[(done * channels)..];
                long lows = low[ch];
                for (int f = 0; f < n; f++)
                {
                    long raised = (long)part[(f * channels) + ch] << Fine;
                    lows += lowCoefficient * (raised - lows) >> 15;
                    feed[f] = (raised - lows) * gain >> 15;
                }

                low[ch] = lows;
                Span<long> wet = sum[..n];
                wet.Clear();
                for (int k = 0; k < rings.Length; k += 4)
                {
                    Combs(
                        wet, feed[..n], rings[k].AsSpan(combAt[ch][k], n), rings[k + 1].AsSpan(combAt[ch][k + 1], n), rings[k + 2].AsSpan(combAt[ch][k + 2], n),
                        rings[k + 3].AsSpan(combAt[ch][k + 3], n), stores[ch].AsSpan(k, 4), feedback);
                }

                for (int k = 0; k < alls.Length; k++) AllPass(wet, alls[k].AsSpan(passAt[ch][k], n));
                MoveOn(rings, combAt[ch], n);
                MoveOn(alls, passAt[ch], n);
                for (int f = 0; f < n; f++)
                {
                    int at = (f * channels) + ch;
                    part[at] = FixedAudio.Clip((int)Math.Clamp(part[at] + (AudioEffects.Rounded(wet[f], Fine) * mix / 10000), int.MinValue, int.MaxValue));
                }
            }
        }

        private static void Combs(
            Span<long> wet, ReadOnlySpan<long> feed, Span<long> r0, Span<long> r1, Span<long> r2, Span<long> r3, Span<long> store, long feedback)
        {
            int n = wet.Length;
            feed = feed[..n];
            r0 = r0[..n];
            r1 = r1[..n];
            r2 = r2[..n];
            r3 = r3[..n];
            long a = store[0], b = store[1], c = store[2], d = store[3];
            for (int f = 0; f < n; f++)
            {
                long x = feed[f], d0 = r0[f], d1 = r1[f], d2 = r2[f], d3 = r3[f];
                a = ((d0 * (32768 - Damping)) + (a * Damping)) >> 15;
                b = ((d1 * (32768 - Damping)) + (b * Damping)) >> 15;
                c = ((d2 * (32768 - Damping)) + (c * Damping)) >> 15;
                d = ((d3 * (32768 - Damping)) + (d * Damping)) >> 15;
                r0[f] = x + (a * feedback >> 15);
                r1[f] = x + (b * feedback >> 15);
                r2[f] = x + (c * feedback >> 15);
                r3[f] = x + (d * feedback >> 15);
                wet[f] += d0 + d1 + d2 + d3;
            }

            (store[0], store[1], store[2], store[3]) = (a, b, c, d);
        }

        private static void AllPass(Span<long> wet, Span<long> ring)
        {
            ring = ring[..wet.Length];
            for (int f = 0; f < wet.Length; f++)
            {
                long delayed = ring[f], input = wet[f];
                wet[f] = delayed - input;
                ring[f] = input + (delayed >> 1);
            }
        }
    }
}
