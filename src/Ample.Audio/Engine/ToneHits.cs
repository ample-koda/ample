using Ample.Audio.Random;

namespace Ample.Audio.Engine;

/// <summary>
/// One hit of a built-in instrument that adds into a short buffer (bass, piano, drums, sampler; W18, W20, W21): its samples one at a time. Build adds the hits
/// into the take one after the other with a clip at every add; the streaming twin adds, at each sample, the hits that sound in the same order, so both
/// give the same integers (a saturating sum depends on the order of its adds).
/// </summary>
/// <param name="start">The sample of the take the first step lands on (before 0 the steps are not heard).</param>
/// <param name="total">How many steps the hit has.</param>
/// <param name="pitch">The pitch it was struck with (for a live note off).</param>
internal abstract class ToneHit(long start, int total, int pitch)
{
    private int i;

    /// <summary>Gets the sample of the take the hit starts at.</summary>
    public long Start { get; } = start;

    /// <summary>Gets how many samples the hit gives.</summary>
    public int Total { get; } = total;

    /// <summary>Gets the pitch.</summary>
    public int Pitch { get; } = pitch;

    /// <summary>Gets how many samples the hit has given.</summary>
    public int Steps => i;

    /// <summary>The next sample of the hit.</summary>
    /// <returns>The sample to add.</returns>
    public int Step() => Sample(i++);

    /// <summary>Puts the hit back to before its first sample (a loop of the streaming twin).</summary>
    public void Reset()
    {
        i = 0;
        Restart();
    }

    /// <summary>Adds hits into a take one after the other, each sample clipped at its add (the way the renderers always did).</summary>
    /// <param name="buffer">The take.</param>
    /// <param name="hits">The hits in the renderer's order.</param>
    public static void AddInto(short[] buffer, IReadOnlyList<ToneHit> hits)
    {
        foreach (ToneHit hit in hits) AddInto(buffer, hit);
    }

    /// <summary>Adds one hit into a take, each sample clipped at its add.</summary>
    /// <param name="buffer">The take.</param>
    /// <param name="hit">The hit.</param>
    public static void AddInto(short[] buffer, ToneHit hit)
    {
        for (int s = 0; s < hit.Total; s++)
        {
            long at = hit.Start + s;
            if (at >= buffer.Length) break;
            int v = hit.Step();
            if (at >= 0) buffer[at] = FixedAudio.Clip(buffer[at] + v);
        }
    }

    /// <summary>A sample to add, kept in the range of an int: beyond 2^20 the clipped sum is the same, so nothing that is heard changes.</summary>
    /// <param name="v">The sample.</param>
    /// <returns>The sample, bounded.</returns>
    protected static int Bound(long v) => (int)Math.Clamp(v, -(1L << 20), 1L << 20);

    /// <summary>The sample at step <paramref name="step"/> (steps come in order, from 0).</summary>
    /// <param name="step">The step.</param>
    /// <returns>The sample.</returns>
    protected abstract int Sample(int step);

    /// <summary>Puts the state of the hit back to its start.</summary>
    protected abstract void Restart();
}

/// <summary>One beat of the built-in bass: a square wave that falls to nothing over the beat, its phase going on from the beats before it in the bar.</summary>
internal sealed class BassHit(long start, int count, uint increment, uint startPhase, int beat, int loud, int pitch) : ToneHit(start, count, pitch)
{
    private readonly uint first = startPhase;
    private uint phase = startPhase;

    protected override int Sample(int step)
    {
        phase += increment;
        long env = 20000L * (beat - step) / beat * loud / 32768;
        return (int)(FixedAudio.Square(phase) * env / 20000);
    }

    protected override void Restart() => phase = first;
}

/// <summary>One note of the built-in piano: a triangle and a saw that fall to nothing over the note.</summary>
internal sealed class PianoHit(long start, int length, uint increment, int loud, int pitch) : ToneHit(start, length, pitch)
{
    private uint phase;

    protected override int Sample(int step)
    {
        phase += increment;
        long env = 9000L * (Total - step) / Total * loud / 32768;
        return (int)(((FixedAudio.Triangle(phase) + FixedAudio.Saw(phase)) / 2) * env / 32768);
    }

    protected override void Restart() => phase = 0;
}

/// <summary>
/// One hit of the built-in drums: a pitched hit that falls (kick, toms) or a burst of noise. A noise hit has its own copy of the block's noise stream, taken
/// at the place where the renderer reached this hit, so the hits can sound at the same time and still give the renderer's numbers.
/// </summary>
internal sealed class DrumHit(long start, int length, bool tonal, int amp, StableRng? noise, long high, long drop, int pitch) : ToneHit(start, length, pitch)
{
    private readonly StableRng? origin = noise?.Clone();
    private readonly StableRng? stream = noise?.Clone();
    private uint phase;

    protected override int Sample(int step)
    {
        int env = (int)((long)amp * (Total - step) / Total);
        if (tonal)
        {
            phase += (uint)(high - ((long)step * drop / Total));
            return (int)((long)FixedAudio.Triangle(phase) * env / 32768);
        }

        return (int)(((long)(stream!.Next() >> 48) - 32768) * env / 32768);
    }

    protected override void Restart()
    {
        phase = 0;
        if (stream is not null) stream.CopyFrom(origin!);
    }
}

/// <summary>One note of the sampler: the (pitch-shifted) file from its start, at the note's level, a held sample fading out at the end of the note.</summary>
internal sealed class SamplerHit(long start, short[] pitched, int length, long noteGain, bool hold, int fade, int pitch) : ToneHit(start, length, pitch)
{
    protected override int Sample(int step)
    {
        long v = (long)pitched[step] * noteGain >> 15;
        if (hold && step > Total - fade) v = v * (Total - step) / fade;
        return (int)v;
    }

    protected override void Restart()
    {
    }
}

/// <summary>
/// A recording mixed into a take at a level (the sample-set player's mix, W21): its first samples up to a length, the last <c>fade</c> of them
/// falling to nothing. Build and the streaming twin step the same samples.
/// </summary>
internal sealed class MixHit(long start, short[] sample, int gain, int maxLength, int fade, int pitch)
    : ToneHit(start, Math.Max(0, Math.Min(sample.Length, maxLength)), pitch)
{
    protected override int Sample(int step)
    {
        long v = (long)sample[step] * gain >> 15;
        if (fade > 0 && step > Total - fade) v = v * (Total - step) / fade;
        return Bound(v);
    }

    protected override void Restart()
    {
    }
}
