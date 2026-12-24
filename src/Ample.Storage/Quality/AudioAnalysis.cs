using System.Buffers.Binary;
using System.Text;
using Ample.Audio.Engine;

namespace Ample.Storage.Quality;

/// <summary>What was measured on one audio take.</summary>
/// <param name="SampleRate">Samples per second.</param>
/// <param name="Seconds">Length.</param>
/// <param name="PeakDb">Sample peak in dBFS.</param>
/// <param name="TruePeakDb">Reconstructed peak (4x oversampled) in dBTP.</param>
/// <param name="ClippedRuns">How many runs of three or more full-scale samples.</param>
/// <param name="DcOffset">Mean value, -1..1.</param>
/// <param name="Lufs">Integrated loudness (ITU-R BS.1770-4, gated), or null when the take is too short or silent.</param>
/// <param name="LongestSilenceSeconds">The longest quiet stretch between sound (lead-in and tail excluded).</param>
public sealed record AudioMetrics(int SampleRate, double Seconds, double PeakDb, double TruePeakDb, int ClippedRuns, double DcOffset, double? Lufs, double LongestSilenceSeconds);

/// <summary>Loudness after EBU R128 (ITU-R BS.1770-4 with the loudness range of EBU Tech 3342).</summary>
/// <param name="IntegratedLufs">Gated programme loudness, or null when too short or silent.</param>
/// <param name="MomentaryMaxLufs">Highest 400 ms loudness.</param>
/// <param name="ShortTermMaxLufs">Highest 3 s loudness.</param>
/// <param name="LoudnessRange">Loudness range in LU (10th to 95th percentile of the gated short-term values), or null when shorter than 3 s.</param>
/// <param name="TruePeakDb">Reconstructed peak in dBTP.</param>
public sealed record LoudnessProfile(double? IntegratedLufs, double? MomentaryMaxLufs, double? ShortTermMaxLufs, double? LoudnessRange, double TruePeakDb);

/// <summary>
/// Plain audio measurements, written for clarity: the same numbers on every machine up to floating point rounding. A stereo take is measured per channel (peaks,
/// clipping and DC of the worse channel, loudness as BS.1770 sums the channel energies), as the master readout of the command line does (605-A, 2026-11-28).
/// </summary>
public static class AudioAnalysis
{
    /// <summary>Reads 16-bit PCM WAV (1 or 2 channels, mixed down to mono) as floats in -1..1: for analyses of pitch, tempo and the like.</summary>
    /// <exception cref="InvalidDataException">The data is not 16-bit PCM WAV.</exception>
    public static (float[] Samples, int SampleRate) ReadWav(ReadOnlySpan<byte> bytes)
    {
        (float[][] channels, int rate) = ReadChannels(bytes);
        return (Mix(channels), rate);
    }

    /// <summary>The mono mixdown of channels (their mean).</summary>
    public static float[] Mix(IReadOnlyList<float[]> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (channels.Count == 1) return channels[0];
        float[] samples = new float[channels.Min(c => c.Length)];
        for (int i = 0; i < samples.Length; i++)
        {
            float sum = 0;
            foreach (float[] c in channels) sum += c[i];
            samples[i] = sum / channels.Count;
        }

        return samples;
    }

    // the rates a measurement takes: its windows are parts of a second, so a rate of a damaged file makes one of no samples or of billions (SA-14)
    private const int MinRate = 1000, MaxRate = 768_000;

    /// <summary>Reads 16-bit PCM WAV (1 or 2 channels) as floats in -1..1, one array per channel: for the measurements of level and loudness.</summary>
    /// <exception cref="InvalidDataException">The data is not 16-bit PCM WAV.</exception>
    public static (float[][] Channels, int SampleRate) ReadChannels(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes[..4]) != "RIFF" || Encoding.ASCII.GetString(bytes.Slice(8, 4)) != "WAVE")
        {
            throw new InvalidDataException("This is not a WAV file.");
        }

        int pos = 12;
        int channels = 0;
        int rate = 0;
        int bits = 0;
        int format = 0;
        while (pos + 8 <= bytes.Length)
        {
            string id = Encoding.ASCII.GetString(bytes.Slice(pos, 4));
            int size = BinaryPrimitives.ReadInt32LittleEndian(bytes[(pos + 4)..]);
            int body = pos + 8;
            if (id == "fmt " && body + 16 <= bytes.Length)
            {
                format = BinaryPrimitives.ReadInt16LittleEndian(bytes[body..]);
                channels = BinaryPrimitives.ReadInt16LittleEndian(bytes[(body + 2)..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes[(body + 4)..]);
                bits = BinaryPrimitives.ReadInt16LittleEndian(bytes[(body + 14)..]);
            }
            else if (id == "data")
            {
                // 16-bit PCM, or the 32-bit float take of an ample 2 block
                bool isFloat = format == 3 && bits == 32;
                if (!(isFloat || (format == 1 && bits == 16)) || channels is < 1 or > 2 || rate <= 0)
                {
                    throw new InvalidDataException("Only 16-bit PCM or 32-bit float WAV with one or two channels can be measured.");
                }

                if (rate is < MinRate or > MaxRate) throw new InvalidDataException($"A sample rate of {rate} Hz cannot be measured.");
                int width = isFloat ? 4 : 2;
                int available = Math.Min(size < 0 ? int.MaxValue : size, bytes.Length - body);
                int frames = available / (width * channels);
                float[][] all = [.. Enumerable.Range(0, channels).Select(_ => new float[frames])];
                for (int i = 0; i < frames; i++)
                {
                    for (int c = 0; c < channels; c++)
                    {
                        int at = body + (((i * channels) + c) * width);
                        all[c][i] = isFloat ? BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]) : BinaryPrimitives.ReadInt16LittleEndian(bytes[at..]) / 32768f;
                    }
                }

                return (all, rate);
            }

            // a chunk that says it is negative or longer than the file: without this check a size of -8 was read for ever (a take of a project from somebody else)
            if (size < 0 || size > bytes.Length - body) throw new InvalidDataException("The WAV file has a damaged chunk.");
            pos = body + size + (size & 1);
        }

        throw new InvalidDataException("The WAV file has no audio data.");
    }

    /// <summary>Measures mono samples.</summary>
    public static AudioMetrics Measure(float[] samples, int sampleRate) => Measure([samples], sampleRate);

    /// <summary>Measures the channels of a take: peaks, clipping and DC of the worse channel, the loudness of all channels together, silence where every channel is quiet.</summary>
    public static AudioMetrics Measure(IReadOnlyList<float[]> channels, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (channels.Count == 0) throw new ArgumentException("There is no channel to measure.", nameof(channels));
        double seconds = channels[0].Length / (double)sampleRate;
        double peak = 0;
        double dc = 0;
        int clipped = 0;
        foreach (float[] samples in channels)
        {
            double sum = 0;
            int run = 0;
            foreach (float s in samples)
            {
                double a = Math.Abs(s);
                peak = Math.Max(peak, a);
                sum += s;
                if (a >= 0.9999)
                {
                    run++;
                    if (run == 3)
                    {
                        clipped++;
                    }
                }
                else
                {
                    run = 0;
                }
            }

            double own = samples.Length == 0 ? 0 : sum / samples.Length;
            if (Math.Abs(own) > Math.Abs(dc)) dc = own;
        }

        double truePeak = channels.Max(TruePeak);
        return new AudioMetrics(sampleRate, seconds, Db(peak), Db(truePeak), clipped, dc, Lufs(channels, sampleRate), LongestSilence(channels, sampleRate));
    }

    /// <summary>The full EBU R128 profile of mono samples.</summary>
    public static LoudnessProfile Profile(float[] samples, int sampleRate) => Profile([samples], sampleRate);

    /// <summary>The full EBU R128 profile of the channels of a take (BS.1770: the energies of the channels are summed).</summary>
    /// <param name="channels">The samples per channel.</param>
    /// <param name="sampleRate">Samples per second.</param>
    /// <param name="cancellationToken">Stops the measurement (looked at between its parts and once per block).</param>
    /// <returns>The profile.</returns>
    public static LoudnessProfile Profile(IReadOnlyList<float[]> channels, int sampleRate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (channels.Count == 0) throw new ArgumentException("There is no channel to measure.", nameof(channels));
        double[] Weighted(float[] c)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Loudness.KWeight([.. c.Select(v => (double)v)], sampleRate, Legacy);
        }

        double[][] weighted = [.. channels.Select(Weighted)];   // one K-weighting with the master readout (Z26)
        double[] momentary = BlockLoudness(weighted, (int)(0.4 * sampleRate), (int)(0.1 * sampleRate), cancellationToken);
        double[] shortTerm = BlockLoudness(weighted, 3 * sampleRate, sampleRate, cancellationToken);   // the loudness range steps a second; the highest short-term value steps 100 ms below
        double? range = null;
        if (shortTerm.Length > 0)
        {
            double[] gated = [.. shortTerm.Where(l => l > -70)];
            if (gated.Length > 0)
            {
                double relative = LoudnessOfMeanEnergy(gated) - 20;
                double[] kept = [.. gated.Where(l => l > relative).Order()];
                if (kept.Length > 0)
                {
                    range = kept[(int)Math.Min(kept.Length - 1, Math.Floor(0.95 * (kept.Length - 1) + 0.5))] - kept[(int)Math.Floor(0.10 * (kept.Length - 1) + 0.5)];
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new LoudnessProfile(
            Loudness.IntegratedLufsOfWeighted(weighted, sampleRate, Legacy), momentary.Length == 0 ? null : momentary.Max(), Loudness.ShortTermMaxLufsOfWeighted(weighted, sampleRate), range,
            Db(channels.Max(TruePeak)));
    }

    // the loudness of each block: the mean energies of the channels summed (BS.1770, every channel weight 1 for mono and stereo)
    private static double[] BlockLoudness(double[][] weighted, int block, int step, CancellationToken cancellationToken)
    {
        int length = weighted.Min(w => w.Length);
        if (block <= 0 || step <= 0 || length < block)
        {
            return [];
        }

        List<double> values = [];
        for (int start = 0; start + block <= length; start += step)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double sum = 0;
            foreach (double[] w in weighted)
            {
                for (int i = start; i < start + block; i++)
                {
                    sum += w[i] * w[i];
                }
            }

            values.Add(-0.691 + (10 * Math.Log10(Math.Max(sum / block, 1e-20))));
        }

        return [.. values];
    }

    private static double LoudnessOfMeanEnergy(double[] loudness) => -0.691 + (10 * Math.Log10(Math.Max(loudness.Average(l => Math.Pow(10, (l + 0.691) / 10)), 1e-20)));

    /// <summary>The decibel value of a linear amplitude (-infinity is reported as -200).</summary>
    public static double Db(double amplitude) => amplitude <= 1e-10 ? -200 : 20 * Math.Log10(amplitude);

    // one rule, one function (Z23): the true peak of the master readout (BS.1770 Annex 2, plan/agent-findings/native-remarks.md Z13)
    private static double TruePeak(float[] x) => Ample.Audio.Engine.Loudness.TruePeak(x);

    // legacy (#2707): the quality check measures a take and never makes a sample, so it keeps the platform's maths it always had
    private static SampleMath Legacy => SampleMath.Legacy;

    /// <summary>Integrated loudness after ITU-R BS.1770-4 for one channel: K-weighting, 400 ms blocks every 100 ms, absolute gate -70 LUFS, relative gate -10 LU.</summary>
    /// <remarks>One function with the master readout and the normalize block (<see cref="Loudness.IntegratedLufs(float[], int, SampleMath)"/>, Z26).</remarks>
    public static double? Lufs(float[] x, int rate) => Loudness.IntegratedLufs(x, rate, Legacy);

    /// <summary>Integrated loudness of the channels of a take (BS.1770-4: the energies of the channels are summed after K-weighting).</summary>
    public static double? Lufs(IReadOnlyList<float[]> channels, int rate)
    {
        ArgumentNullException.ThrowIfNull(channels);
        return channels.Count == 1 ? Loudness.IntegratedLufs(channels[0], rate, Legacy)
            : Loudness.IntegratedLufsOfWeighted([.. channels.Select(c => Loudness.KWeight([.. c.Select(v => (double)v)], rate, Legacy))], rate, Legacy);
    }

    private static double LongestSilence(IReadOnlyList<float[]> channels, int rate)
    {
        // 50 ms windows below -60 dBFS RMS in every channel count as silence; the stretches before the first and after the last sound do not count.
        int window = Math.Max(1, rate / 20);
        int length = channels.Min(c => c.Length);
        List<bool> quiet = [];
        for (int start = 0; start + window <= length; start += window)
        {
            bool all = true;
            foreach (float[] x in channels)
            {
                double sum = 0;
                for (int i = start; i < start + window; i++)
                {
                    sum += x[i] * x[i];
                }

                all &= Db(Math.Sqrt(sum / window)) < -60;
            }

            quiet.Add(all);
        }

        int first = quiet.IndexOf(false);
        int last = quiet.LastIndexOf(false);
        if (first < 0)
        {
            return 0;
        }

        int longest = 0;
        int current = 0;
        for (int i = first; i <= last; i++)
        {
            current = quiet[i] ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest * window / (double)rate;
    }
}
