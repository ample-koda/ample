namespace Ample.Audio.Engine;

/// <summary>
/// A source block whose take is a function of the frame (W23: silence, click, ambience, import-audio): Build writes its take with <see cref="At"/> frame by
/// frame, and the streaming twin asks the same function at the frame the song is at, so both give the same samples. No allocation in <see cref="At"/>.
/// </summary>
internal interface IFrameSource
{
    /// <summary>Gets the channels of the take (1 or 2).</summary>
    int Channels { get; }

    /// <summary>Gets the length of the take in frames.</summary>
    long Length { get; }

    /// <summary>The sample of the take at a frame and channel.</summary>
    /// <param name="frame">The frame, from 0 to <see cref="Length"/>.</param>
    /// <param name="channel">The channel, from 0 to <see cref="Channels"/>.</param>
    /// <returns>The sample.</returns>
    short At(long frame, int channel);
}

/// <summary>A frame source that also gives the sample as a float (ample 3): the same function without the integer step and the clip, at the scale where 1.0 is full scale.</summary>
internal interface IFloatFrameSource : IFrameSource
{
    /// <summary>The sample of the take at a frame and channel, as a float.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The sample (1.0 is full scale).</returns>
    float FloatAt(long frame, int channel);
}

/// <summary>The silence block's take (W23): nothing, for its length.</summary>
/// <param name="length">The length in frames.</param>
internal sealed class SilenceTake(long length) : IFloatFrameSource
{
    /// <inheritdoc />
    public int Channels => 1;

    /// <inheritdoc />
    public long Length { get; } = Math.Max(0, length);

    /// <inheritdoc />
    public short At(long frame, int channel) => 0;

    /// <inheritdoc />
    public float FloatAt(long frame, int channel) => 0;
}

/// <summary>
/// The click block's take (W23): an integer square burst with a linear fade at every click. A frame belongs to the last click that started at or before it
/// (Build wrote the clicks one after the other, a later one over an earlier one; every burst is as long), so a binary search finds it.
/// </summary>
internal sealed class ClickTake : IFloatFrameSource
{
    private readonly long[] starts;
    private readonly bool[] accents;
    private readonly int burst;
    private readonly int rate;

    /// <summary>Initializes a new instance of the <see cref="ClickTake"/> class: the clicks of the request.</summary>
    /// <param name="r">The request.</param>
    public ClickTake(RenderRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        bool accent = !ControlBlocks.Text(r, "accent").Trim().Equals("off", StringComparison.OrdinalIgnoreCase);
        int perBeat = int.TryParse(ControlBlocks.Text(r, "per_beat").Trim(), out int p) && p is 1 or 2 or 4 ? p : 1;
        Length = Math.Max(0, (long)r.BarCount * r.SamplesPerBar);
        double perBar = r.BeatsPerBar * perBeat;   // clicks in a bar: 4 in 4/4, 3 in 3/4, 3.5 in 7/8 (one every beat, the last one cut at the bar line)
        int step = Math.Max(1, (int)(r.SamplesPerBar / perBar));
        int inBar = (int)Math.Ceiling(perBar);
        List<long> at = [];
        List<bool> loud = [];
        for (int bar = 1; r.Span is { } span && bar <= span.Bars; bar++)
        {
            // later tempos or meters: a click where the clock has the beat, in every bar as many as its meter has
            for (int j = 0; j < (int)Math.Ceiling((r.BeatsOf(bar) * perBeat) - 1e-9); j++)
            {
                at.Add(span.Clock.FrameOf(bar, j * 1_000_000L / perBeat));
                loud.Add(accent && j == 0);
            }
        }

        for (int bar = 0; bar < (r.Span is null ? r.BarCount : 0); bar++)
        {
            for (int j = 0; j < inBar; j++)
            {
                at.Add(((long)bar * r.SamplesPerBar) + (long)(j * r.SamplesPerBar / perBar));
                loud.Add(accent && j == 0);
            }
        }

        starts = [.. at];
        accents = [.. loud];
        rate = r.SampleRate;
        burst = r.Span is null ? Math.Min(Math.Max(1, rate * 25 / 1000), step) : Shortest(at, Math.Max(1, rate * 25 / 1000));
    }

    private static int Shortest(List<long> at, int burst)
    {
        for (int i = 1; i < at.Count; i++) burst = (int)Math.Clamp(at[i] - at[i - 1], 1, burst);
        return burst;
    }

    /// <inheritdoc />
    public int Channels => 1;

    /// <inheritdoc />
    public long Length { get; }

    /// <summary>The click at a frame in float (ample 3): the same burst, its level not cut to whole steps, at the 16-bit scale (full scale 32768).</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The sample at the 16-bit scale, not rounded.</returns>
    public double AtExact(long frame)
    {
        int found = Array.BinarySearch(starts, frame);
        int index = found >= 0 ? found : ~found - 1;
        if (index < 0 || frame >= Length) return 0;
        int k = (int)(frame - starts[index]);
        if (k >= burst) return 0;
        bool accent = accents[index];
        int period = Math.Max(2, rate / (accent ? 1500 : 1000));
        double peak = accent ? 16000 : 9000;
        double amplitude = peak * (burst - k) / burst;
        return (k / (period / 2)) % 2 == 0 ? amplitude : -amplitude;
    }

    /// <inheritdoc />
    public float FloatAt(long frame, int channel)
    {
        int found = Array.BinarySearch(starts, frame);
        int index = found >= 0 ? found : ~found - 1;
        if (index < 0 || frame >= Length) return 0;
        int k = (int)(frame - starts[index]);
        if (k >= burst) return 0;
        bool accent = accents[index];
        int period = Math.Max(2, rate / (accent ? 1500 : 1000));
        int peak = accent ? 16000 : 9000;
        double amplitude = (double)peak * (burst - k) / burst;   // the burst falls linearly, no integer step
        return (float)(((k / (period / 2)) % 2 == 0 ? amplitude : -amplitude) / 32768.0);
    }

    /// <inheritdoc />
    public short At(long frame, int channel)
    {
        int found = Array.BinarySearch(starts, frame);
        int index = found >= 0 ? found : ~found - 1;
        if (index < 0 || frame >= Length) return 0;
        int k = (int)(frame - starts[index]);
        if (k >= burst) return 0;
        bool accent = accents[index];
        int period = Math.Max(2, rate / (accent ? 1500 : 1000));
        int peak = accent ? 16000 : 9000;
        int amplitude = (int)((long)peak * (burst - k) / burst);
        return (short)((k / (period / 2)) % 2 == 0 ? amplitude : -amplitude);
    }
}

/// <summary>Writes the take of a frame source (W23): Build's way of making it, frame by frame through the same function the twin asks.</summary>
internal static class FrameSources
{
    /// <summary>The take of a float source as a float WAV file (ample 3), frame by frame through <see cref="IFloatFrameSource.FloatAt"/>.</summary>
    /// <param name="source">The source.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="cancellationToken">Stops a long take.</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] EncodeFloat(IFloatFrameSource source, int rate, CancellationToken cancellationToken)
    {
        float[] Channel(int channel)
        {
            float[] samples = new float[source.Length];
            for (long i = 0; i < samples.Length; i++)
            {
                if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
                samples[i] = source.FloatAt(i, channel);
            }

            return samples;
        }

        float[] left = Channel(0);
        return FloatTake.Encode(left, source.Channels == 1 ? null : Channel(1), rate);
    }

    /// <summary>The take of a source as a WAV file (mono, or stereo for two channels).</summary>
    /// <param name="source">The source.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="cancellationToken">Stops a long take.</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] Encode(IFrameSource source, int rate, CancellationToken cancellationToken)
    {
        short[] left = Channel(source, 0, cancellationToken);
        if (source.Channels == 1) return Wav.Encode(left, rate, cancellationToken);
        return StereoWav.Encode(new StereoBuffer(left, Channel(source, 1, cancellationToken)), rate);
    }

    /// <summary>One channel of the take of a source.</summary>
    /// <param name="source">The source.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="cancellationToken">Stops a long take.</param>
    /// <returns>The samples.</returns>
    public static short[] Channel(IFrameSource source, int channel, CancellationToken cancellationToken)
    {
        short[] samples = new short[source.Length];
        for (long i = 0; i < samples.Length; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            samples[i] = source.At(i, channel);
        }

        return samples;
    }
}
