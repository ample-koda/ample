using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// A WAV file at the rate of a song, as <c>import-audio</c> reads it from ample 4 on (<see cref="FileRead"/>): one or two channels, each by itself; 8, 16, 24 or 32 bits or floats, also with an
/// extensible header. At the rate of the song a sample is what the file says. At another rate it goes through <see cref="SincTaps"/>, whose places are whole numbers, so nothing drifts. Only the
/// stretch that is asked for is worked out. The browser twin is <c>web/lib/sound-file.mjs</c>: the same operations in the same order, so the same bits.
/// </summary>
internal sealed class SoundFileReader
{
    /// <summary>The zero crossings on each side: with <see cref="Passband"/> 0.05 dB down at 20 kHz in a song at 44.1 kHz, and 60 dB from its half on.</summary>
    internal const int Crossings = 48;

    /// <summary>Where the filter is 6 dB down, as a part of the half of the lower rate.</summary>
    internal const double Passband = 0.95;

    // the taps that are kept: 64 MB. Every usual pair of rates needs far less (147 phases from 48 to 44.1 kHz)
    private const long MostTaps = 1L << 23;
    private const int Block = 4096;

    /// <summary>
    /// The part of the file that repeats, in frames of the song: the filter then hears, beyond an end of it, what is played there. Without a crossfade that is the other end of the loop, around as
    /// often as a short loop needs. With one it is the file itself, for a pass goes on under the crossfade; beyond the end of the file it is the next pass.
    /// </summary>
    /// <param name="From">The first frame, counted from the start of the file.</param>
    /// <param name="To">The frame after the last one.</param>
    /// <param name="Fade">The crossfade of the join.</param>
    internal readonly record struct Loop(int From, int To, int Fade);

    private readonly byte[] wav;
    private readonly FloatWavReader.Head head;
    private readonly long frames;
    private readonly SincTaps? taps;
    private readonly (int First, double[] Taps)[]? phases;

    private SoundFileReader(byte[] wav, FloatWavReader.Head head, int rate)
    {
        this.wav = wav;
        this.head = head;
        frames = head.DataLength / (head.Bits / 8 * head.Channels);
        if (head.Rate == rate)
        {
            Length = (int)frames;
            return;
        }

        long length = frames * rate / head.Rate;
        if (length > SampleSet.MaxResampledFrames)
        {
            throw new InvalidDataException("the sample would be longer than " + SampleSet.MaxResampledFrames + " frames after the change of its rate");
        }

        Length = (int)Math.Max(Math.Min(1, frames), length);
        taps = new SincTaps(head.Rate, rate, Crossings, Passband);
        if (taps.Up * (2 * taps.Reach) <= MostTaps) phases = new (int, double[])[taps.Up];
    }

    /// <summary>Gets the frames of the whole file at the rate of the song.</summary>
    public int Length { get; }

    /// <summary>Gets the channels: 1 or 2.</summary>
    public int Channels => head.Channels;

    /// <summary>Gets the bits of a sample in the file.</summary>
    public int Bits => head.Bits;

    /// <summary>Gets a value indicating whether the file has the rate of the song.</summary>
    public bool AtRate => taps is null;

    /// <summary>Opens a WAV.</summary>
    /// <param name="wav">The file.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <returns>The reader.</returns>
    /// <exception cref="InvalidDataException">It cannot be played; the message says why.</exception>
    public static SoundFileReader Open(byte[] wav, int rate)
    {
        if (FloatWavReader.HeadOf(wav) is not { } head) throw new InvalidDataException("not a WAV file");
        if (head.Channels > 2)
        {
            throw new InvalidDataException(FormattableString.Invariant($"it has {head.Channels} channels, and only a file with one or two channels can be played; mix it to stereo first"));
        }

        if (head.Channels < 1 || head.Rate is < SampleSet.MinWavRate or > SampleSet.MaxWavRate || !(head.IsFloat || (head.Format == 1 && head.Bits is 8 or 16 or 24 or 32)))
        {
            throw new InvalidDataException("only PCM (8, 16, 24, 32 bit) or 32-bit float WAV with one or two channels can be played");
        }

        return new SoundFileReader(wav, head, rate);
    }

    /// <summary>Opens a WAV, or gives null when it cannot be played.</summary>
    /// <param name="wav">The file.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <returns>The reader, or null.</returns>
    public static SoundFileReader? TryOpen(byte[] wav, int rate)
    {
        try
        {
            return Open(wav, rate);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>A stretch of one channel as floats (1.0 is full scale).</summary>
    /// <param name="channel">The channel, 0 or 1.</param>
    /// <param name="start">The first frame, at the rate of the song.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="loop">The part that repeats, or null.</param>
    /// <param name="stop">Ends the work.</param>
    /// <returns>The samples.</returns>
    public float[] Floats(int channel, int start, int end, Loop? loop = null, CancellationToken stop = default)
    {
        float[] result = new float[end - start];
        Fill(channel, start, result.Length, (i, v) => result[i] = v, loop, stop);
        return result;
    }

    /// <summary>A stretch of one channel in 16 bits: a 16-bit file at the rate of the song as it is, everything else rounded as a float take is.</summary>
    /// <param name="channel">The channel, 0 or 1.</param>
    /// <param name="start">The first frame, at the rate of the song.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="loop">The part that repeats, or null.</param>
    /// <param name="stop">Ends the work.</param>
    /// <returns>The samples.</returns>
    public short[] Shorts(int channel, int start, int end, Loop? loop = null, CancellationToken stop = default)
    {
        short[] result = new short[end - start];
        Fill(channel, start, result.Length, (i, v) => result[i] = FloatTake.Round(v), loop, stop);
        return result;
    }

    private void Fill(int channel, int start, int count, Action<int, float> put, Loop? loop, CancellationToken stop)
    {
        if (taps is null)
        {
            for (int i = 0; i < count; i++) put(i, At(channel, start + i));
            return;
        }

        // what lies before and after the part that repeats is played once: there the filter hears the file
        int first = loop is { } part ? Math.Clamp(part.From - start, 0, count) : count, last = loop is { } same ? Math.Clamp(same.To - start, first, count) : count;
        Resample(channel, start, 0, first, put, null, stop);
        Resample(channel, start, first, last, put, loop is { } joined ? JoinOf(joined) : null, stop);
        Resample(channel, start, last, count, put, null, stop);
    }

    // a loop in frames of the file: a whole file keeps its last frame, also where the song has no whole frame for it
    private Join JoinOf(Loop loop)
    {
        long InFile(long frame) => ((2 * frame * taps!.Down) + taps.Up) / (2L * taps.Up);
        long from = Math.Min(InFile(loop.From), frames - 1), to = loop.To >= Length ? frames : Math.Clamp(InFile(loop.To), from + 1, frames);
        return new Join(from, to, loop.Fade > 0 ? Math.Max(1, to - from - InFile(loop.Fade)) : to - from, loop.Fade > 0);
    }

    private readonly record struct Join(long From, long To, long Period, bool Crossfaded)
    {
        // the frame that is heard where the filter asks for one beyond the end of a pass
        public long Heard(long frame, long frames)
        {
            (long low, long high) = Crossfaded ? (0, frames) : (From, To);
            if (frame < low) return frame + ((low - frame + Period - 1) / Period * Period);
            return frame >= high ? frame - ((frame - high + Period) / Period * Period) : frame;
        }
    }

    private void Resample(int channel, int start, int begin, int count, Action<int, float> put, Join? join, CancellationToken stop)
    {
        double[] near = [];
        for (int from = begin; from < count; from += Block)
        {
            stop.ThrowIfCancellationRequested();
            int to = Math.Min(count, from + Block), reach = (int)Math.Ceiling(taps!.Reach) + 1;
            long first = ((long)(start + from) * taps.Down / taps.Up) - reach, last = ((long)(start + to - 1) * taps.Down / taps.Up) + reach + 4;
            int wanted = (int)(last - first + 1);
            if (near.Length < wanted) near = new double[wanted];
            for (int k = 0; k < wanted; k++)
            {
                long frame = join is { } heard ? heard.Heard(first + k, frames) : first + k;
                float v = frame >= 0 && frame < frames ? At(channel, frame) : 0;
                near[k] = float.IsFinite(v) ? v : 0;   // one broken sample would silence everything within the reach
            }

            for (int i = from; i < to; i++)
            {
                long place = (long)(start + i) * taps.Down;
                (int low, double[] row) = Row((int)(place % taps.Up));
                put(i, (float)Dot(near.AsSpan((int)((place / taps.Up) + low - first), row.Length), row));
            }
        }
    }

    private float At(int channel, long frame) => FloatWavReader.Sample(wav, head.DataAt + (int)(((frame * head.Channels) + channel) * (head.Bits / 8)), head.Bits, head.IsFloat);

    // the taps of a phase: their sum is 1, so a steady level stays what it is at every phase, and their number is a multiple of four
    private (int First, double[] Taps) Row(int phase)
    {
        if (phases is not null && phases[phase].Taps is not null) return phases[phase];
        (int first, double[] row) = taps!.Phase(phase);
        double sum = 0;
        foreach (double tap in row) sum += tap;
        double[] whole = new double[(row.Length + 3) / 4 * 4];
        for (int i = 0; i < row.Length; i++) whole[i] = row[i] / sum;
        if (phases is not null) phases[phase] = (first, whole);
        return (first, whole);
    }

    // four sums side by side, as the browser twin adds them; a product and a sum apart, never fused, so the same bits on every machine
    private static double Dot(ReadOnlySpan<double> x, ReadOnlySpan<double> taps)
    {
        Vector256<double> sum = Vector256<double>.Zero;
        ref double a = ref MemoryMarshal.GetReference(x);
        ref double b = ref MemoryMarshal.GetReference(taps);
        for (nuint i = 0; i < (nuint)taps.Length; i += 4) sum += Vector256.LoadUnsafe(ref a, i) * Vector256.LoadUnsafe(ref b, i);
        return sum.GetElement(0) + sum.GetElement(1) + (sum.GetElement(2) + sum.GetElement(3));
    }
}
