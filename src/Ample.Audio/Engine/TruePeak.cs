namespace Ample.Audio.Engine;

/// <summary>
/// The true-peak level of a sound: the highest value the sound reaches between its samples, found on a copy played 2, 4 or 8 times as fast (a windowed-sinc interpolator
/// of 32 taps; 16 for a limiter that says <see cref="Ample.Language.TruePeakFilter.Legacy"/>). One function for every block that needs it: the limiter 2.0 and the master.
/// </summary>
internal static class TruePeak
{
    /// <summary>The length of the kernel up to ample 3. It reads a peak of a bright sound up to 1.2 dB too low.</summary>
    internal const int ShortTaps = 16;

    /// <summary>The length of the kernel of ample 4 and of the master: within about 0.1 dB of what a true-peak meter reads.</summary>
    internal const int LongTaps = 32;

    /// <summary>How many samples after a sample its level needs: the half of the kernel of the interval after it.</summary>
    internal static int Ahead(int taps) => taps / 2;

    /// <summary>The factors that are allowed.</summary>
    internal static bool IsFactor(int factor) => factor is 2 or 4 or 8;

    /// <summary>
    /// For every sample, the largest absolute value of the sample itself and of the interpolated points in the half sample before and after it, so a gain that is held at
    /// both neighbours of an interval also covers the points in it.
    /// </summary>
    /// <param name="x">The sound.</param>
    /// <param name="factor">2, 4 or 8.</param>
    /// <param name="taps">The length of the kernel.</param>
    /// <returns>The level per sample, never below the sample's own absolute value.</returns>
    internal static double[] Levels(double[] x, int factor, int taps)
    {
        ArgumentNullException.ThrowIfNull(x);
        if (!IsFactor(factor)) throw new ArgumentOutOfRangeException(nameof(factor), "the factor is 2, 4 or 8");
        int length = x.Length, before = Ahead(taps) - 1;
        double[] level = new double[length];
        for (int i = 0; i < length; i++) level[i] = Math.Abs(x[i]);
        double[][] kernels = Kernels(factor, taps);
        for (int i = 0; i + 1 < length; i++)
        {
            for (int p = 1; p < factor; p++)
            {
                double[] h = kernels[p];
                double sum = 0;
                for (int m = 0; m < taps; m++)
                {
                    int at = i - before + m;
                    if (at >= 0 && at < length) sum += x[at] * h[m];
                }

                double v = Math.Abs(sum);
                if (v > level[i]) level[i] = v;
                if (v > level[i + 1]) level[i + 1] = v;
            }
        }

        return level;
    }

    // kernel p/factor of the way from sample i to sample i+1: with 16 taps they lie at i-7 .. i+8 under a Hann window of half width 8; scaled to a sum of 1
    internal static double[][] Kernels(int factor, int taps)
    {
        int half = Ahead(taps), before = half - 1;
        double[][] kernels = new double[factor][];
        for (int p = 1; p < factor; p++)
        {
            double[] h = new double[taps];
            double offset = (double)p / factor, total = 0;
            for (int m = 0; m < taps; m++)
            {
                double t = (m - before) - offset;
                double sinc = Math.Abs(t) < 1e-12 ? 1 : EngineMath.Sin(Math.PI * t) / (Math.PI * t);
                double window = Math.Abs(t) >= half ? 0 : 0.5 + (0.5 * EngineMath.Cos(Math.PI * t / half));
                h[m] = sinc * window;
                total += h[m];
            }

            for (int m = 0; m < taps; m++) h[m] /= total;
            kernels[p] = h;
        }

        return kernels;
    }

    /// <summary>
    /// The levels of <see cref="Levels"/> for a sound that comes frame by frame, the louder channel of each frame. The master uses it in the build and live, so both read the same
    /// values. The level of a frame is known <see cref="Late"/> frames later; past the end the caller gives silence.
    /// </summary>
    internal sealed class Follower
    {
        private readonly int taps, channels;
        private readonly double[][] kernels, window;   // each sample is written twice, so the last <taps> of them always lie in a row
        private readonly double[] between;             // the highest point of the interval before the frame whose level comes out
        private long pushed;

        /// <summary>Initializes a new instance of the <see cref="Follower"/> class.</summary>
        /// <param name="channels">The channels.</param>
        /// <param name="factor">2, 4 or 8.</param>
        /// <param name="taps">The length of the kernel.</param>
        internal Follower(int channels, int factor, int taps)
        {
            if (!IsFactor(factor)) throw new ArgumentOutOfRangeException(nameof(factor), "the factor is 2, 4 or 8");
            (this.taps, this.channels) = (taps, channels);
            kernels = Kernels(factor, taps);
            window = [.. Enumerable.Range(0, channels).Select(_ => new double[2 * taps])];
            between = new double[channels];
        }

        /// <summary>Gets how many frames later a level is known.</summary>
        internal int Late => Ahead(taps);

        /// <summary>Takes one sample of the next frame; call <see cref="Next"/> when every channel has its own.</summary>
        /// <param name="channel">The channel.</param>
        /// <param name="sample">The sample.</param>
        internal void Take(int channel, double sample)
        {
            int slot = (int)(pushed % taps);
            window[channel][slot] = window[channel][slot + taps] = sample;
        }

        /// <summary>Ends the frame and gives the level of the frame <see cref="Late"/> before it; negative while there is none.</summary>
        /// <returns>The level, the louder of the channels.</returns>
        internal double Next()
        {
            int oldest = (int)((pushed + 1) % taps);   // of the last <taps> samples: this frame is the newest
            bool ready = pushed++ >= Late;
            if (!ready) return -1;
            double level = 0;
            for (int c = 0; c < channels; c++)
            {
                ReadOnlySpan<double> x = window[c].AsSpan(oldest, taps);
                double highest = 0;
                for (int p = 1; p < kernels.Length; p++)
                {
                    double[] h = kernels[p];
                    double sum = 0;
                    for (int m = 0; m < x.Length; m++) sum += x[m] * h[m];
                    highest = Math.Max(highest, Math.Abs(sum));
                }

                level = Math.Max(level, Math.Max(Math.Abs(x[Late - 1]), Math.Max(between[c], highest)));
                between[c] = highest;
            }

            return level;
        }

        /// <summary>Forgets every sample.</summary>
        internal void Reset()
        {
            pushed = 0;
            Array.Clear(between);
            foreach (double[] w in window) Array.Clear(w);
        }

        /// <summary>Adds what the follower holds to a state.</summary>
        /// <param name="state">The state.</param>
        internal void Save(List<long> state)
        {
            state.Add(pushed);
            foreach (double v in window.SelectMany(w => w).Concat(between)) state.Add(BitConverter.DoubleToInt64Bits(v));
        }

        /// <summary>Reads back what <see cref="Save"/> wrote.</summary>
        /// <param name="state">The state.</param>
        /// <param name="at">Where it begins; moves past it.</param>
        internal void Restore(long[] state, ref int at)
        {
            pushed = state[at++];
            foreach (double[] w in window.Append(between))
            {
                for (int i = 0; i < w.Length; i++) w[i] = BitConverter.Int64BitsToDouble(state[at++]);
            }
        }
    }
}
