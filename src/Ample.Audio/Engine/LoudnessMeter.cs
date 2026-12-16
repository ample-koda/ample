namespace Ample.Audio.Engine;

/// <summary>
/// The measurements of <see cref="Loudness"/> over sound that arrives in pieces, so a long song is never held in memory: integrated loudness, highest short-term
/// loudness, true peak and sample peak. The numbers are the same bits as the whole-array functions give: the same operations in the same order.
/// </summary>
public sealed class LoudnessMeter
{
    private const int Taps = 12;

    private readonly int rate, block, hop, window, shortHop;
    private readonly Channel[] channels;
    private readonly List<double> energies = [];
    private double best;
    private long length;
    private double samplePeak;

    private sealed class Channel
    {
        public Loudness.Filter Shelf, High;
        public readonly Queue<(long Start, double Sum)> Blocks = new();     // the 400 ms blocks that are still open, oldest first
        public readonly Queue<double> Prefixes = new();                     // the running sum at each short-term window start
        public double Prefix;
        public readonly List<double> BlockEnergies = [];                    // finished blocks that wait for the other channels
        public readonly List<double> WindowSums = [];
        public readonly double[] Recent = new double[Taps];                   // for the true peak: the last samples, by position modulo Taps
        public double TruePeak;
    }

    /// <summary>Creates a meter.</summary>
    /// <param name="channelCount">How many channels (equally weighted).</param>
    /// <param name="sampleRate">The sample rate.</param>
    public LoudnessMeter(int channelCount, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channelCount, 1);
        rate = sampleRate;
        block = sampleRate * 400 / 1000;
        hop = sampleRate * 100 / 1000;
        window = sampleRate * 3;
        shortHop = sampleRate / 10;
        channels = new Channel[channelCount];
        for (int c = 0; c < channelCount; c++)
        {
            (Loudness.Filter shelf, Loudness.Filter high) = Loudness.KFilters(sampleRate, SampleMath.Legacy);   // legacy: a live readout, never a sample
            channels[c] = new Channel { Shelf = shelf, High = high };
        }
    }

    /// <summary>Adds the next frames.</summary>
    /// <param name="frames">One array per channel.</param>
    /// <param name="count">How many samples of each array count.</param>
    public void Add(IReadOnlyList<short[]> frames, int count)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count != channels.Length) throw new ArgumentException("One array per channel.", nameof(frames));
        for (int c = 0; c < channels.Length; c++)
        {
            double[] wide = new double[count];
            for (int i = 0; i < count; i++) wide[i] = frames[c][i];
            Add(channels[c], wide);
        }

        length += count;
        Combine();
    }

    /// <summary>Adds the next frames of a float take (1.0 is full scale): measured as they are, without a step to 16 bits.</summary>
    /// <param name="frames">One array per channel.</param>
    /// <param name="count">How many samples of each array count.</param>
    public void Add(IReadOnlyList<float[]> frames, int count)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count != channels.Length) throw new ArgumentException("One array per channel.", nameof(frames));
        for (int c = 0; c < channels.Length; c++)
        {
            double[] wide = new double[count];
            for (int i = 0; i < count; i++) wide[i] = frames[c][i] * 32768.0;
            Add(channels[c], wide);
        }

        length += count;
        Combine();
    }

    private void Add(Channel channel, ReadOnlySpan<double> x)
    {
        double[][] phases = Loudness.TruePeakPhases;
        for (int i = 0; i < x.Length; i++)
        {
            long n = length + i;
            double sample = x[i];
            samplePeak = Math.Max(samplePeak, Math.Abs(sample));
            channel.Recent[n % Taps] = sample;
            channel.TruePeak = Math.Max(channel.TruePeak, Math.Abs(sample) * (1 / 32768d));
            foreach (double[] h in phases) channel.TruePeak = Math.Max(channel.TruePeak, Math.Abs(Filtered(channel, h, n, 0) * (1 / 32768d)));

            if (hop <= 0 || shortHop <= 0) continue;
            double v = channel.High.Next(channel.Shelf.Next(sample / 32768d));
            double square = v * v;

            if (block > 0)
            {
                if (n % hop == 0) channel.Blocks.Enqueue((n, 0));
                for (int open = channel.Blocks.Count; open > 0; open--)
                {
                    (long start, double sum) = channel.Blocks.Dequeue();
                    sum += square;
                    if (n - start + 1 == block) channel.BlockEnergies.Add(sum / block);
                    else channel.Blocks.Enqueue((start, sum));
                }
            }

            if (n % shortHop == 0) channel.Prefixes.Enqueue(channel.Prefix);
            channel.Prefix += square;
            if (n + 1 >= window && (n + 1 - window) % shortHop == 0) channel.WindowSums.Add((channel.Prefix - channel.Prefixes.Dequeue()) / window);
        }
    }

    // the interpolating filter at position n, the first "skip" taps being past the last sample
    private static double Filtered(Channel channel, double[] h, long n, int skip)
    {
        double v = 0;
        for (int j = skip; j < Taps && j <= n; j++) v += h[j] * channel.Recent[(n - j) % Taps];
        return v;
    }

    // sums over the channels, in channel order, as soon as every channel has finished the same block or window
    private void Combine()
    {
        for (int k = 0; k < channels[0].BlockEnergies.Count; k++)
        {
            double sum = 0;
            foreach (Channel channel in channels) sum += channel.BlockEnergies[k];
            energies.Add(sum);
        }

        for (int k = 0; k < channels[0].WindowSums.Count; k++)
        {
            double z = 0;
            foreach (Channel channel in channels) z += channel.WindowSums[k];
            best = Math.Max(best, z);
        }

        foreach (Channel channel in channels)
        {
            channel.BlockEnergies.Clear();
            channel.WindowSums.Clear();
        }
    }

    /// <summary>The integrated loudness in LUFS, or null when the sound is too short or below the gate.</summary>
    public double? IntegratedLufs => length < block || block <= 0 || hop <= 0 ? null : Loudness.Gated(energies, SampleMath.Legacy);   // legacy: a readout

    /// <summary>The highest short-term loudness, or null when the sound is shorter than 3 s or silent.</summary>
    // sample-math-ok: a meter reading for the Studio, never in a sample
    public double? ShortTermMaxLufs => length < window || shortHop <= 0 || best <= 0 ? null : -0.691 + (10 * Math.Log10(best));

    /// <summary>The highest sample, as 0..32768.</summary>
    public int SamplePeak => (int)Math.Round(samplePeak);

    /// <summary>The highest sample as it was added (a float take keeps its fractions), as 0..32768 or more.</summary>
    public double SamplePeakExact => samplePeak;

    /// <summary>The true peak in dBTP of the sound added so far, its filter tail included; minus infinity for silence.</summary>
    public double TruePeakDb
    {
        get
        {
            double peak = 0;
            foreach (Channel channel in channels)
            {
                peak = Math.Max(peak, channel.TruePeak);
                for (long n = length; n < length + Taps - 1; n++)
                {
                    int past = (int)(n - length + 1);
                    foreach (double[] h in Loudness.TruePeakPhases) peak = Math.Max(peak, Math.Abs(Filtered(channel, h, n, past) * (1 / 32768d)));
                }
            }

            // sample-math-ok: a meter reading for the Studio, never in a sample
            return peak > 0 ? 20 * Math.Log10(peak) : double.NegativeInfinity;
        }
    }

    /// <summary>The sample rate of the meter.</summary>
    public int SampleRate => rate;
}
