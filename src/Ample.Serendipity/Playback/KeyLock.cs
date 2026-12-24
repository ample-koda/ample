using Ample.Audio.Streaming;

namespace Ample.Serendipity.Playback;

/// <summary>
/// Key lock of a deck (Z135, PF18): a pitch shift that keeps the duration, so a deck that plays faster for the tempo sync keeps its key. The deck sets
/// <see cref="Ratio"/> to one over its play speed; the sound is shifted by that ratio and the resampling of the deck's speed brings the pitch back.
/// <para>
/// How it works (a WSOLA splice on a delay line, as in a tape-head pitch shifter but with the splice placed by a correlation search): the input goes into a
/// short memory, and a read head moves through it at <see cref="Ratio"/> samples per sample, read with a cubic (Catmull-Rom) interpolation. A faster head
/// comes closer to the newest sound, a slower one falls behind; when the distance leaves its window the head jumps back (or forward) by 10 to 30 ms, to the
/// place in that range whose next 12 ms look most like what the head was about to read (a normalised cross-correlation), and the old and the new head are
/// crossfaded over those 12 ms. At a ratio of exactly 1 no splice happens and the output is the input delayed by <see cref="LatencyFrames"/>, sample for
/// sample, so a deck can keep the stage in its chain all the time and the latency never changes when the lock is switched.
/// </para>
/// Everything is allocated in the constructor; the audio thread only reads and writes the arrays.
/// </summary>
public sealed class KeyLock : IStreamingEffect
{
    /// <summary>The length of a crossfade and of the stretch the search compares, in seconds.</summary>
    public const double FadeSeconds = 0.012;

    /// <summary>The shortest jump of a splice, in seconds.</summary>
    public const double MinJumpSeconds = 0.010;

    /// <summary>The longest jump of a splice, in seconds.</summary>
    public const double MaxJumpSeconds = 0.030;

    /// <summary>The smallest and the largest ratio (an octave down, an octave up).</summary>
    public const double MinRatio = 0.5, MaxRatio = 2;

    private readonly int channels;
    private readonly int fade;
    private readonly int minJump;
    private readonly int maxJump;
    private readonly int low;
    private readonly int high;
    private readonly int center;
    private readonly long mask;
    private readonly double[] memory;   // interleaved, the channels as they came
    private readonly double[] mono;     // the sum of the channels, for the search
    private readonly double[] reference;
    private long written;
    private double head;
    private double oldHead;
    private int fading;
    private long ratioBits = BitConverter.DoubleToInt64Bits(1);
    private long splices;

    /// <summary>Initializes a new instance of the <see cref="KeyLock"/> class.</summary>
    /// <param name="sampleRate">The rate of the deck's chain.</param>
    /// <param name="channelCount">The channels.</param>
    public KeyLock(int sampleRate, int channelCount)
    {
        int rate = Math.Max(1000, sampleRate);
        channels = Math.Clamp(channelCount, 1, 8);
        fade = Math.Max(8, (int)Math.Round(rate * FadeSeconds));
        minJump = Math.Max(4, (int)Math.Round(rate * MinJumpSeconds));
        maxJump = Math.Max(minJump + 2, (int)Math.Round(rate * MaxJumpSeconds));
        low = (2 * fade) + 4;          // a head that reads at up to 2x still has 2 fades of sound before the newest frame
        high = low + maxJump;          // a forward jump of the longest kind still lands at or above low
        center = (low + high) / 2;
        long need = high + maxJump + (2L * fade) + 16, size = 1024;
        while (size < need) size *= 2;
        mask = size - 1;
        memory = new double[size * channels];
        mono = new double[size];
        reference = new double[(fade / 2) + 2];
        Reset();
    }

    /// <inheritdoc/>
    public string BlockType => "keylock";

    /// <inheritdoc/>
    public bool Exact => false;

    /// <summary>Gets the delay of the stage: the distance the read head keeps from the newest frame at a ratio of 1 (about 39 ms).</summary>
    public int LatencyFrames => center;

    /// <summary>Gets or sets the pitch ratio (any thread): 1 passes the key as it is, 1 / speed keeps the key of a deck that plays at that speed.</summary>
    public double Ratio
    {
        get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref ratioBits));
        set => Interlocked.Exchange(ref ratioBits, BitConverter.DoubleToInt64Bits(double.IsFinite(value) ? Math.Clamp(value, MinRatio, MaxRatio) : 1));
    }

    /// <summary>Gets how many splices were made (a test and a diagnostic).</summary>
    public long Splices => Interlocked.Read(ref splices);

    /// <inheritdoc/>
    public void Process(Span<int> interleaved, int frames)
    {
        double p = Ratio;
        int c = channels;
        for (int f = 0; f < frames; f++)
        {
            long at = written & mask;
            double sum = 0;
            for (int k = 0; k < c; k++)
            {
                double v = interleaved[(f * c) + k];
                memory[(at * c) + k] = v;
                sum += v;
            }

            mono[at] = sum;
            written++;
            if (fading > 0)
            {
                double t = 1 - (fading / (double)fade);
                for (int k = 0; k < c; k++) interleaved[(f * c) + k] = ToInt(((1 - t) * Read(oldHead, k)) + (t * Read(head, k)));
                oldHead += p;
                fading--;
            }
            else
            {
                for (int k = 0; k < c; k++) interleaved[(f * c) + k] = ToInt(Read(head, k));
            }

            head += p;
            if (fading == 0) Steer(p);
        }
    }

    /// <inheritdoc/>
    public void Reset()
    {
        Array.Clear(memory);
        Array.Clear(mono);
        written = 0;
        head = -center;
        oldHead = head;
        fading = 0;
    }

    private void Steer(double p)
    {
        double distance = written - head;
        if (distance < 3 || distance > mask - maxJump - (2 * fade))
        {
            head = written - center;   // a ratio that changed too far within one fade: start again at the middle, a one-off jump
            return;
        }

        if (p > 1 && distance < low) Splice(back: true);
        else if (p < 1 && distance > high) Splice(back: false);
    }

    private void Splice(bool back)
    {
        long from = (long)Math.Floor(head);
        int best = BestJump(mono, mask, reference, from, back, minJump, maxJump);
        oldHead = head;
        head += back ? -best : best;
        fading = fade;
        Interlocked.Increment(ref splices);
    }

    /// <summary>The length of a jump of a splice: the place whose next frames look most like the ones after <paramref name="from"/> (the audio thread).</summary>
    /// <param name="mono">The sum of the channels, a ring.</param>
    /// <param name="mask">Its length less one, a power of two.</param>
    /// <param name="reference">Room for the frames that are compared (every second one), two more than that.</param>
    /// <param name="from">The frame that is read next.</param>
    /// <param name="back">Whether the jump goes back.</param>
    /// <param name="shortest">The shortest jump.</param>
    /// <param name="longest">The longest jump.</param>
    /// <returns>The frames.</returns>
    internal static int BestJump(double[] mono, long mask, double[] reference, long from, bool back, int shortest, int longest)
    {
        int points = reference.Length - 2;
        for (int i = 0; i < points; i++) reference[i] = mono[(from + (2 * i)) & mask];
        int best = Search(mono, mask, reference, from, back, shortest, longest, 2, points);
        return Search(mono, mask, reference, from, back, Math.Max(shortest, best - 2), Math.Min(longest, best + 2), 1, points);
    }

    private static int Search(double[] mono, long mask, double[] reference, long from, bool back, int first, int last, int step, int points)
    {
        int best = first;
        double score = double.NegativeInfinity;
        for (int jump = first; jump <= last; jump += step)
        {
            long start = back ? from - jump : from + jump;
            double cross = 0, energy = 1e-9;
            for (int i = 0; i < points; i++)
            {
                double v = mono[(start + (2 * i)) & mask];
                cross += reference[i] * v;
                energy += v * v;
            }

            double s = cross / Math.Sqrt(energy);
            if (s > score)
            {
                score = s;
                best = jump;
            }
        }

        return best;
    }

    private double Read(double position, int channel)
    {
        long i = (long)Math.Floor(position);
        double t = position - i;
        double p0 = memory[(((i - 1) & mask) * channels) + channel], p1 = memory[((i & mask) * channels) + channel];
        if (t == 0) return p1;
        double p2 = memory[(((i + 1) & mask) * channels) + channel], p3 = memory[(((i + 2) & mask) * channels) + channel];
        return p1 + (0.5 * t * (p2 - p0 + (t * ((2 * p0) - (5 * p1) + (4 * p2) - p3 + (t * ((3 * (p1 - p2)) + p3 - p0))))));
    }

    private static int ToInt(double v) => v >= int.MaxValue ? int.MaxValue : v <= int.MinValue ? int.MinValue : (int)Math.Round(v);
}
