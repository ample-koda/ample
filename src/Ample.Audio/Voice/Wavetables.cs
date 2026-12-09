using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>
/// Band-limited wavetables (plan instrument-depth M1, D4): AMPLE's own tables and tables from a project WAV (one cycle of any length, or several frames of
/// <see cref="Oscillators.TableSize"/> samples), each kept as 11 levels with at most 1, 2, 4 ... 1024 harmonics, so a high note never aliases. Made with a radix-2
/// FFT whose sines come from <see cref="EngineMath"/>; JavaScript twin: <c>wavetable</c> in web/lib/voice-oscillators.mjs.
/// </summary>
public sealed class Wavetable
{
    /// <summary>The number of levels (1 to 1024 harmonics).</summary>
    public const int Levels = 11;

    private readonly double[][][] levels;   // [level][frame][sample]

    private Wavetable(double[][][] levels) => this.levels = levels;

    /// <summary>Gets the number of frames.</summary>
    public int Frames => levels[0].Length;

    /// <summary>The frame of a level.</summary>
    /// <param name="level">0 (1 harmonic) to 10 (1024 harmonics).</param>
    /// <param name="frame">The frame.</param>
    /// <returns>The samples.</returns>
    public double[] Frame(int level, int frame) => levels[Math.Clamp(level, 0, Levels - 1)][frame];

    /// <summary>The level for a frequency: the most harmonics that stay below half the sample rate.</summary>
    /// <param name="hz">The frequency.</param>
    /// <param name="sampleRate">The sample rate (times the oversampling).</param>
    /// <returns>The level.</returns>
    public static int LevelFor(double hz, double sampleRate)
    {
        double harmonics = sampleRate / 2 / Math.Max(hz, 1e-9);
        int level = 0;
        while (level + 1 < Levels && (1 << (level + 1)) <= harmonics) level++;
        return level;
    }

    /// <summary>A table from the harmonics of its frames: amplitude and phase (radians) of harmonic h at index h (index 0 is unused).</summary>
    /// <param name="spectra">Per frame, the amplitude (Re) and phase (Im) of the harmonics as (sine amplitude, cosine amplitude).</param>
    /// <returns>The table.</returns>
    public static Wavetable FromHarmonics(IReadOnlyList<(double[] Sine, double[] Cosine)> spectra)
    {
        ArgumentNullException.ThrowIfNull(spectra);
        int n = Oscillators.TableSize;
        double[][][] levels = new double[Levels][][];
        for (int l = 0; l < Levels; l++) levels[l] = new double[spectra.Count][];
        for (int f = 0; f < spectra.Count; f++)
        {
            (double[] sine, double[] cosine) = spectra[f];
            double peak = 0;
            for (int l = Levels - 1; l >= 0; l--)
            {
                int cap = Math.Min(1 << l, (n / 2) - 1);
                double[] re = new double[n], im = new double[n];
                for (int h = 1; h <= cap && h < sine.Length; h++)
                {
                    // x(t) = sum s_h sin(2 pi h t) + c_h cos(2 pi h t): X[h] = (c_h - i s_h) n / 2, X[n-h] the conjugate
                    re[h] = cosine[h] * n / 2;
                    im[h] = -sine[h] * n / 2;
                    re[n - h] = re[h];
                    im[n - h] = -im[h];
                }

                Fft.Transform(re, im, inverse: true);
                if (l == Levels - 1)
                {
                    for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(re[i]));
                }

                double scale = peak > 0 ? 1 / peak : 1;
                for (int i = 0; i < n; i++) re[i] *= scale;
                levels[l][f] = re;
            }
        }

        return new Wavetable(levels);
    }

    /// <summary>A table from the samples of a project WAV: several frames of <see cref="Oscillators.TableSize"/> samples, or one cycle of another length.</summary>
    /// <param name="samples">The samples (-1..1).</param>
    /// <returns>The table.</returns>
    public static Wavetable FromSamples(double[] samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        int n = Oscillators.TableSize;
        List<double[]> frames = [];
        if (samples.Length >= n && samples.Length % n == 0)
        {
            for (int at = 0; at < samples.Length && frames.Count < 256; at += n) frames.Add(samples[at..(at + n)]);
        }
        else
        {
            // one cycle of another length, stretched to a frame (linear, it is band-limited below anyway)
            double[] frame = new double[n];
            int len = Math.Max(1, samples.Length);
            for (int i = 0; i < n; i++)
            {
                double at = (double)i * len / n;
                int k = (int)at;
                double a = samples.Length == 0 ? 0 : samples[k % len], b = samples.Length == 0 ? 0 : samples[(k + 1) % len];
                frame[i] = a + ((b - a) * (at - k));
            }

            frames.Add(frame);
        }

        List<(double[], double[])> spectra = [];
        foreach (double[] frame in frames)
        {
            double[] re = [.. frame], im = new double[n];
            Fft.Transform(re, im, inverse: false);
            double[] sine = new double[n / 2], cosine = new double[n / 2];
            for (int h = 1; h < n / 2; h++)
            {
                cosine[h] = re[h] * 2 / n;
                sine[h] = -im[h] * 2 / n;
            }

            spectra.Add((sine, cosine));
        }

        return FromHarmonics(spectra);
    }

    private static readonly Dictionary<string, Wavetable> BuiltIn = new(StringComparer.Ordinal);

    /// <summary>A built-in table of AMPLE: basic (sine, triangle, saw, square) or pwm (pulses from 50 % to 5 %), made from their harmonics.</summary>
    /// <param name="name">basic or pwm.</param>
    /// <returns>The table.</returns>
    public static Wavetable Named(string name)
    {
        lock (BuiltIn)
        {
            if (BuiltIn.TryGetValue(name, out Wavetable? known)) return known;
            int n = Oscillators.TableSize / 2;
            (double[], double[]) Of(Func<int, double> amplitude)
            {
                double[] sine = new double[n], cosine = new double[n];
                for (int h = 1; h < n; h++) sine[h] = amplitude(h);
                return (sine, cosine);
            }

            List<(double[], double[])> spectra = name == "pwm"
                ? [.. Enumerable.Range(0, 8).Select(k =>
                {
                    double width = 0.5 - (k * 0.45 / 7);
                    // a pulse of this width: sin and cos parts of every harmonic
                    double[] sine = new double[n], cosine = new double[n];
                    for (int h = 1; h < n; h++)
                    {
                        (double s, double c) = EngineMath.SinCos(2 * Math.PI * h * width);
                        sine[h] = 2 / (h * Math.PI) * (1 - c);
                        cosine[h] = 2 / (h * Math.PI) * s;
                    }

                    return (sine, cosine);
                })]
                :
                [
                    Of(h => h == 1 ? 1 : 0),
                    Of(h => h % 2 == 1 ? ((h - 1) / 2 % 2 == 0 ? 1.0 : -1.0) * 8 / (Math.PI * Math.PI * h * h) : 0),
                    Of(h => 2 / (Math.PI * h)),
                    Of(h => h % 2 == 1 ? 4 / (Math.PI * h) : 0),
                ];
            return BuiltIn[name] = FromHarmonics(spectra);
        }
    }
}

/// <summary>A radix-2 FFT on separate real and imaginary arrays, with twiddles from <see cref="EngineMath"/> (the same on every machine). The inverse is scaled by 1/n.</summary>
public static class Fft
{
    /// <summary>Transforms in place.</summary>
    /// <param name="re">The real parts (length a power of two).</param>
    /// <param name="im">The imaginary parts.</param>
    /// <param name="inverse">The inverse transform.</param>
    public static void Transform(double[] re, double[] im, bool inverse)
    {
        ArgumentNullException.ThrowIfNull(re);
        ArgumentNullException.ThrowIfNull(im);
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len / 2;
            for (int k = 0; k < half; k++)
            {
                (double s, double c) = EngineMath.SinCos(2 * Math.PI * k / len * (inverse ? 1 : -1));
                for (int i = 0; i < n; i += len)
                {
                    int a = i + k, b = a + half;
                    double tr = (re[b] * c) - (im[b] * s), ti = (re[b] * s) + (im[b] * c);
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }

        if (inverse)
        {
            for (int i = 0; i < n; i++)
            {
                re[i] /= n;
                im[i] /= n;
            }
        }
    }
}
