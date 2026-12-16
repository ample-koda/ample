using System.Numerics;

namespace Ample.Audio.Engine;

/// <summary>The noise floor of one channel per frequency band, learnt from its whole input (Z63: shared by the build and the live twin).</summary>
/// <param name="Noise">The floor of every band (N / 2 + 1 of them).</param>
/// <param name="FloatMagnitudes">Whether the cleaning reads a band's level as a float (the build's "memory" path keeps the levels as floats), else as a double.</param>
internal sealed record DenoiseProfile(double[] Noise, bool FloatMagnitudes);

/// <summary>The parameters of a denoise as the engine reads them (Z63: one reader for the build and the live twin).</summary>
/// <param name="Reduction">The most it takes away, in dB.</param>
/// <param name="Alpha">The over-subtraction (1 to 3).</param>
/// <param name="FromStart">Whether the noise is learnt from a marked stretch (noise start) instead of the quietest frames.</param>
/// <param name="LearnFrom">The first frame of that stretch.</param>
/// <param name="LearnFrames">How many frames it has.</param>
/// <param name="Optimize">The execution policy (auto, memory, speed); it never changes the sound.</param>
/// <param name="Exact">Whether the window is made with EngineMath (math exact, #2515).</param>
internal sealed record DenoiseSettings(double Reduction, double Alpha, bool FromStart, int LearnFrom, int LearnFrames, string Optimize, bool Exact = true)
{
    /// <summary>Gets the maths of the block for the window, the floor and the FFTs (#2707).</summary>
    internal SampleMath Maths => new(Exact);
}

/// <summary>Spectral noise reduction: the noise floor of every frequency band is estimated (from the quietest frames, or from the start of the sound) and taken away.</summary>
internal sealed class DenoiseRenderer : ExtraEffect
{
    /// <summary>The frame and the hop of the analysis.</summary>
    internal const int N = 2048, Hop = 512;

    /// <summary>The bands of a frame.</summary>
    internal const int Bins = (N / 2) + 1;

    /// <summary>The Hann window of a frame (analysis and synthesis).</summary>
    internal static readonly double[] Window = MakeWindow(SampleMath.Legacy);

    /// <summary>The same window made with EngineMath (math exact, ample 3; #2515).</summary>
    internal static readonly double[] ExactWindow = MakeWindow(SampleMath.Precise);

    /// <summary>The window for a block: exact or the platform maths of ample 1 and 2.</summary>
    /// <param name="exact">Whether the block uses math exact.</param>
    /// <returns>The window.</returns>
    internal static double[] WindowOf(bool exact) => exact ? ExactWindow : Window;

    public override string BlockType => "denoise";

    public override string Version => "1";

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        DenoiseSettings s = SettingsOf(name => Text(r, name), rate);
        short[] l = Clean(left, s, cancellationToken);
        short[] rr = stereo ? Clean(right, s, cancellationToken) : l;
        return Out(Encode(l, rr, rate, stereo));
    }

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (float[] left, float[] right, int rate, bool stereo) = FloatInput(r);
        DenoiseSettings s = SettingsOf(name => Text(r, name), rate);
        float[] l = CleanFloat(left, s, cancellationToken);
        float[] rr = stereo ? CleanFloat(right, s, cancellationToken) : l;
        return Out(EncodeFloat(l, rr, rate, stereo));
    }

    // double at the 16-bit scale (x * 32768), no rounding and no clip, divided by 32768 on the way out; an input shorter than a frame passes unchanged
    private static float[] CleanFloat(float[] x, DenoiseSettings s, CancellationToken token)
    {
        if (x.Length < N) return x;
        double[] sums = CleanSums([.. x.Select(v => v * 32768.0)], s, token);
        float[] y = new float[x.Length];
        for (int i = 0; i < y.Length; i++) y[i] = (float)(sums[i] / 1.5 / 32768.0);
        return y;
    }

    /// <summary>Reads the parameters of a denoise (the build and the live twin).</summary>
    /// <param name="text">A parameter's text (the block's value, else the template default).</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The settings.</returns>
    internal static DenoiseSettings SettingsOf(Func<string, string> text, int rate)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        double Num(string name, double fallback) => NumberOf(T(name), fallback);
        double reduction = Math.Clamp(Num("reduction", 12), 0, 40);
        double alpha = 1 + (Math.Clamp(Num("sensitivity", 50), 0, 100) / 50);
        bool fromStart = T("noise") == "start";
        string optimize = T("optimize") is "memory" or "speed" ? T("optimize") : "auto";   // only changes which pass redoes the FFT, never the sound (see Clean)
        int learnFrames = Math.Max(1, (int)(Num("learn", 0.5) * rate / Hop));
        int learnFrom = Math.Max(0, (int)(Num("learn_from", 0) * rate / Hop));   // where the stretch that holds only noise starts
        return new DenoiseSettings(reduction, alpha, fromStart, learnFrom, learnFrames, optimize, SampleMath.Of(text).Exact);
    }

    // Above this many cached spectrum bytes, "auto" falls back to rescanning instead of caching: a typical short preview or voice take stays well
    // under it and gets the speed win for free, while a long song does not pay for a spectrum cache sized to its whole length.
    internal const long AutoSpectrumCacheBytes = 64L * 1024 * 1024;

    /// <summary>The noise profile of one channel, learnt from its whole input as the build learns it (the live twin measures it once on the input's take).</summary>
    /// <param name="x">The channel.</param>
    /// <param name="s">The settings.</param>
    /// <param name="token">Cancels.</param>
    /// <returns>The profile, or null for an input shorter than a frame (the build passes it on unchanged).</returns>
    internal static DenoiseProfile? ProfileOf(short[] x, DenoiseSettings s, CancellationToken token) =>
        x.Length < N ? null : Learn(Doubles(x), s, keepSpectra: false, out _, token);

    /// <summary><see cref="ProfileOf(short[], DenoiseSettings, CancellationToken)"/> of a float take (ample 3): learnt from the samples times 32768, nothing rounded.</summary>
    /// <param name="x">The channel (1.0 is full scale).</param>
    /// <param name="s">The settings.</param>
    /// <param name="token">Cancels.</param>
    /// <returns>The profile, or null for an input shorter than a frame.</returns>
    internal static DenoiseProfile? ProfileOf(float[] x, DenoiseSettings s, CancellationToken token) =>
        x.Length < N ? null : Learn([.. x.Select(v => v * 32768.0)], s, keepSpectra: false, out _, token);

    private static double[] Doubles(short[] x) => [.. x.Select(v => (double)v)];

    private static short[] Clean(short[] x, DenoiseSettings s, CancellationToken token)
    {
        if (x.Length < N)
        {
            return x;
        }

        double[] sums = CleanSums(Doubles(x), s, token);
        short[] y = new short[x.Length];
        for (int i = 0; i < y.Length; i++)
        {
            y[i] = Sample(sums[i]);
        }

        return y;
    }

    /// <summary>The overlap-added sums of the cleaned frames (a sample is the sum / 1.5), nothing rounded: the 16-bit path rounds them, the float path (ample 3) does not.</summary>
    private static double[] CleanSums(double[] x, DenoiseSettings s, CancellationToken token)
    {
        int length = x.Length;

        int frames = ((length + N - 1) / Hop) + 1;
        Complex[] buffer = new Complex[N];
        DenoiseProfile profile = Learn(x, s, keepSpectra: true, out Complex[]? spectra, token);
        double floor = Dsp.DbToLinear(-s.Reduction, s.Maths);
        double[] output = new double[length + (2 * N)];
        double[] previous = new double[Bins];
        Array.Fill(previous, 1.0);
        for (int f = 0; f < frames; f++)
        {
            token.ThrowIfCancellationRequested();
            if (spectra != null)
            {
                // the mirror assignment of CleanFrame fills buffer[bins..N) from these same bins, so copying only [0, bins) is enough
                Array.Copy(spectra, f * Bins, buffer, 0, Bins);
            }
            else
            {
                FillFrame(x, WindowOf(s.Exact), buffer, f);
                Dsp.Fft(buffer, false, s.Maths);
            }

            CleanFrame(buffer, profile, floor, s.Alpha, previous);
            Dsp.Fft(buffer, true, s.Maths);
            int at = (f * Hop) - N + Hop;
            for (int i = 0; i < N; i++)
            {
                int p = at + i;
                if (p >= 0 && p < length)
                {
                    output[p] += buffer[i].Real * WindowOf(s.Exact)[i];
                }
            }
        }

        return output[..length];
    }

    /// <summary>A cleaned sample from the sum of its frames (Hann analysis and synthesis at 75 % overlap sum to 1.5).</summary>
    /// <param name="sum">The overlap-added value.</param>
    /// <returns>The sample.</returns>
    internal static short Sample(double sum) => FixedAudio.Clip((long)Math.Round(sum / 1.5));

    /// <summary>
    /// Takes the noise away from the spectrum of one frame (the build and the live twin): each band's gain, falling slowly from the gain of the frame before
    /// (<paramref name="previous"/>, 1 at the start), and the mirrored half for the inverse transform.
    /// </summary>
    /// <param name="buffer">The spectrum of the frame (changed in place).</param>
    /// <param name="profile">The noise profile.</param>
    /// <param name="floor">The lowest gain.</param>
    /// <param name="alpha">The over-subtraction.</param>
    /// <param name="previous">The gains of the frame before (updated).</param>
    internal static void CleanFrame(Complex[] buffer, DenoiseProfile profile, double floor, double alpha, double[] previous)
    {
        double[] noise = profile.Noise;
        for (int k = 0; k < Bins; k++)
        {
            double m = profile.FloatMagnitudes ? (float)buffer[k].Magnitude : buffer[k].Magnitude;
            double g = m <= 1e-9 ? floor : Math.Max(floor, 1 - (alpha * noise[k] / m));
            g = Math.Max(g, previous[k] * 0.85);   // let the gain fall slowly, so the cleaned noise does not flutter
            previous[k] = g;
            buffer[k] *= g;
            if (k > 0 && k < N / 2)
            {
                buffer[N - k] = Complex.Conjugate(buffer[k]);
            }
        }
    }

    // The noise floor of every band. Over the whole sound (noise auto) this is one full-song FFT pass. The cleaning pass needs the complex spectrum
    // again (magnitude alone cannot be inverse-transformed). "memory" recomputes that spectrum with a second full-song FFT pass there (the lower-memory
    // default); "speed" keeps every frame's spectrum from this pass instead (bins*frames Complex values, four times the size of the float magnitudes)
    // so the cleaning pass only copies it back in; "auto" picks speed when that cache would stay under AutoSpectrumCacheBytes, memory otherwise.
    // All three produce the same cleaned sound: the same deterministic FFT run on the same input either way. Without keepSpectra (the live twin) the
    // levels are kept as floats, which gives the same floor (the floor is made of floats either way).
    private static DenoiseProfile Learn(double[] x, DenoiseSettings s, bool keepSpectra, out Complex[]? spectra, CancellationToken token)
    {
        int frames = ((x.Length + N - 1) / Hop) + 1;
        Complex[] buffer = new Complex[N];
        double[] noise = new double[Bins];
        spectra = null;
        if (s.FromStart)
        {
            int first = Math.Min(s.LearnFrom, frames - 1);
            int last = Math.Min(frames, first + s.LearnFrames);
            for (int f = first; f < last; f++)
            {
                token.ThrowIfCancellationRequested();
                FillFrame(x, WindowOf(s.Exact), buffer, f);
                Dsp.Fft(buffer, false, s.Maths);
                for (int k = 0; k < Bins; k++) noise[k] += (float)buffer[k].Magnitude;
            }

            for (int k = 0; k < Bins; k++) noise[k] /= Math.Max(1, last - first);
            return new DenoiseProfile(noise, FloatMagnitudes: false);
        }

        bool cacheSpectrum = s.Optimize switch
        {
            "speed" => true,
            "memory" => false,
            _ => (long)frames * Bins * 16 <= AutoSpectrumCacheBytes,
        };
        float[]? mags = null;
        if (cacheSpectrum && keepSpectra) spectra = new Complex[frames * Bins]; else mags = new float[frames * Bins];
        for (int f = 0; f < frames; f++)
        {
            token.ThrowIfCancellationRequested();
            FillFrame(x, WindowOf(s.Exact), buffer, f);
            Dsp.Fft(buffer, false, s.Maths);
            int offset = f * Bins;
            for (int k = 0; k < Bins; k++)
            {
                if (spectra != null) spectra[offset + k] = buffer[k];
                else mags![offset + k] = (float)buffer[k].Magnitude;
            }
        }

        float[] column = new float[frames];
        int rank = (int)(frames * 0.15);
        for (int k = 0; k < Bins; k++)
        {
            token.ThrowIfCancellationRequested();
            for (int f = 0; f < frames; f++) column[f] = spectra != null ? (float)spectra[(f * Bins) + k].Magnitude : mags![(f * Bins) + k];
            noise[k] = SelectOrderStatistic(column, frames, rank, token);
        }

        return new DenoiseProfile(noise, FloatMagnitudes: !cacheSpectrum);
    }

    private static double[] MakeWindow(SampleMath m)
    {
        double[] window = new double[N];
        for (int i = 0; i < N; i++)
        {
            window[i] = 0.5 - (0.5 * m.Cos(2 * Math.PI * i / N));
        }

        return window;
    }

    private static void FillFrame(double[] samples, double[] window, Complex[] buffer, int frame)
    {
        int at = (frame * Hop) - N + Hop;
        for (int i = 0; i < N; i++)
        {
            int p = at + i;
            buffer[i] = p >= 0 && p < samples.Length ? samples[p] * window[i] : 0;
        }
    }

    private static float SelectOrderStatistic(float[] values, int count, int rank, CancellationToken token)
    {
        int left = 0, right = count - 1, depth = 2 * BitOperations.Log2((uint)count);
        while (left < right)
        {
            token.ThrowIfCancellationRequested();
            if (depth-- == 0)
            {
                Array.Sort(values, left, right - left + 1);
                return values[rank];
            }

            int middle = left + ((right - left) / 2);
            float pivot = Median(values[left], values[middle], values[right]);
            int lower = left, current = left, upper = right;
            while (current <= upper)
            {
                if (values[current] < pivot)
                {
                    (values[lower], values[current]) = (values[current], values[lower]);
                    lower++;
                    current++;
                }
                else if (values[current] > pivot)
                {
                    (values[current], values[upper]) = (values[upper], values[current]);
                    upper--;
                }
                else current++;
            }

            if (rank < lower) right = lower - 1;
            else if (rank > upper) left = upper + 1;
            else return values[rank];
        }

        return values[rank];
    }

    private static float Median(float a, float b, float c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return b;
    }
}
