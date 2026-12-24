using System.Numerics;
using Ample.Audio.Random;
using Ample.Audio.Voice;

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

    /// <summary>The samples of one hit between two looks at the token: some tens of microseconds of work.</summary>
    public const int StopEvery = 4096;

    /// <summary>Gets how many samples the hit gives.</summary>
    public int Total { get; } = total;

    /// <summary>Gets the pitch.</summary>
    public int Pitch { get; } = pitch;

    /// <summary>Gets how many samples the hit has given.</summary>
    public int Steps => i;

    /// <summary>The next sample of the hit.</summary>
    /// <returns>The sample to add.</returns>
    public int Step() => Sample(i++);

    /// <summary>The next sample of the hit for a float take (ample 3): the same maths without the integer steps (no truncation, no rounding, no bound), at the 16-bit scale.</summary>
    /// <returns>The sample to add.</returns>
    public double StepWide() => SampleWide(i++);

    /// <summary>Adds the next samples of the hit onto a running sum, clipped at each add: the same as one <see cref="Step"/> and clip per sample.</summary>
    /// <param name="sum">The sums, one per sample; no longer than what the hit has left.</param>
    public virtual void AddTo(Span<int> sum)
    {
        for (int s = 0; s < sum.Length; s++) sum[s] = FixedAudio.Clip((long)sum[s] + Step());
    }

    /// <summary>Moves on past samples an override of <see cref="AddTo"/> has added itself.</summary>
    /// <param name="samples">How many.</param>
    protected void Passed(int samples) => i += samples;

    /// <summary>Puts the hit back to before its first sample (a loop of the streaming twin).</summary>
    public void Reset()
    {
        i = 0;
        Restart();
    }

    /// <summary>Adds hits into a take one after the other, each sample clipped at its add (the way the renderers always did).</summary>
    /// <param name="buffer">The take.</param>
    /// <param name="hits">The hits in the renderer's order.</param>
    /// <param name="stop">Stops the render: looked at before every hit and every <see cref="StopEvery"/> samples of one.</param>
    public static void AddInto(short[] buffer, IReadOnlyList<ToneHit> hits, CancellationToken stop)
    {
        foreach (ToneHit hit in hits) AddInto(buffer, hit, stop);
    }

    /// <summary>Adds one hit into a take, each sample clipped at its add.</summary>
    /// <param name="buffer">The take.</param>
    /// <param name="hit">The hit.</param>
    /// <param name="stop">Stops the render.</param>
    public static void AddInto(short[] buffer, ToneHit hit, CancellationToken stop)
    {
        for (int s = 0; s < hit.Total; s++)
        {
            if (s % StopEvery == 0) stop.ThrowIfCancellationRequested();
            long at = hit.Start + s;
            if (at >= buffer.Length) break;
            int v = hit.Step();
            if (at >= 0) buffer[at] = FixedAudio.Clip(buffer[at] + v);
        }
    }

    /// <summary>Adds hits into a float-mode sum (ample 3): the wide samples of <see cref="StepWide"/>, added without the clip of the 16-bit take.</summary>
    /// <param name="sum">The sum, one value per sample at the 16-bit scale (full scale is 32768).</param>
    /// <param name="hits">The hits in the renderer's order.</param>
    /// <param name="stop">Stops the render: looked at before every hit and every <see cref="StopEvery"/> samples of one.</param>
    public static void AddInto(double[] sum, IReadOnlyList<ToneHit> hits, CancellationToken stop)
    {
        foreach (ToneHit hit in hits) AddInto(sum, hit, stop);
    }

    /// <summary>Adds one hit into a float-mode sum (no clip at the add).</summary>
    /// <param name="sum">The sum.</param>
    /// <param name="hit">The hit.</param>
    /// <param name="stop">Stops the render.</param>
    public static void AddInto(double[] sum, ToneHit hit, CancellationToken stop)
    {
        for (int s = 0; s < hit.Total; s++)
        {
            if (s % StopEvery == 0) stop.ThrowIfCancellationRequested();
            long at = hit.Start + s;
            if (at >= sum.Length) break;
            double v = hit.StepWide();
            if (at >= 0) sum[at] += v;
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

    /// <summary>The sample at step <paramref name="step"/> for a float take; a hit with integer maths of its own (a filter state) keeps them.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The sample.</returns>
    protected virtual double SampleWide(int step) => Sample(step);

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

    protected override double SampleWide(int step)
    {
        phase += increment;
        double env = 20000.0 * (beat - step) / beat * loud / 32768;
        return FixedAudio.Square(phase) * env / 20000;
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

    protected override double SampleWide(int step)
    {
        phase += increment;
        double env = 9000.0 * (Total - step) / Total * loud / 32768;
        return (FixedAudio.Triangle(phase) + (double)FixedAudio.Saw(phase)) / 2 * env / 32768;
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

    protected override double SampleWide(int step)
    {
        double env = (double)amp * (Total - step) / Total;
        if (tonal)
        {
            phase += (uint)(high - ((long)step * drop / Total));
            return FixedAudio.Triangle(phase) * env / 32768;
        }

        return (((long)(stream!.Next() >> 48) - 32768) * env) / 32768;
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
    /// <summary>The same note with a playhead of its own, on the same samples (the base keeps how far a note has played, so two twins never share one).</summary>
    /// <returns>The copy; take it from a note that was never played.</returns>
    public SamplerHit Copy() => (SamplerHit)MemberwiseClone();

    /// <inheritdoc/>
    public override void AddTo(Span<int> sum)
    {
        // many samples at once, before the fade of a held note, when the product fits in an int (a gain of at most twice full scale)
        int at = Steps, plain = hold ? (int)Math.Clamp((long)Total - fade + 1 - at, 0, sum.Length) : sum.Length, s = 0;
        if (Vector.IsHardwareAccelerated && noteGain is >= 0 and <= 65535)
        {
            ReadOnlySpan<short> source = pitched.AsSpan(at, plain);
            Vector<int> gain = new((int)noteGain), low = new(short.MinValue), high = new(short.MaxValue);
            for (; s + Vector<short>.Count <= plain; s += Vector<short>.Count)
            {
                Vector.Widen(new Vector<short>(source.Slice(s, Vector<short>.Count)), out Vector<int> first, out Vector<int> second);
                Span<int> a = sum.Slice(s, Vector<int>.Count), b = sum.Slice(s + Vector<int>.Count, Vector<int>.Count);
                Vector.Min(Vector.Max(new Vector<int>(a) + Vector.ShiftRightArithmetic(first * gain, 15), low), high).CopyTo(a);
                Vector.Min(Vector.Max(new Vector<int>(b) + Vector.ShiftRightArithmetic(second * gain, 15), low), high).CopyTo(b);
            }
        }

        Passed(s);
        base.AddTo(sum[s..]);
    }

    protected override int Sample(int step)
    {
        long v = (long)pitched[step] * noteGain >> 15;
        if (hold && step > Total - fade) v = v * (Total - step) / fade;
        return (int)v;
    }

    protected override double SampleWide(int step)
    {
        double v = pitched[step] * (double)noteGain / 32768;
        if (hold && step > Total - fade) v = v * (Total - step) / fade;
        return v;
    }

    protected override void Restart()
    {
    }
}

/// <summary>A note of the sampler 2.0: the sample at the note's level, shaped by the envelope of the voice engine.</summary>
internal sealed class EnvelopeSamplerHit(long start, short[] pitched, long noteGain, EnvelopeSpec amp, long gate, int rate, int velocity, int pitch)
    : ToneHit(start, Length(pitched.Length, amp, gate, rate), pitch)
{
    // a held note ends after its release (key scaling can make that up to 4 times longer below middle C), never after the sample
    private static int Length(int samples, EnvelopeSpec amp, long gate, int rate) =>
        gate == long.MaxValue ? samples : (int)Math.Min(samples, gate + (long)Math.Ceiling(amp.Release * 4 * rate / 1000.0));

    protected override int Sample(int step) =>
        (int)Math.Round(((long)pitched[step] * noteGain >> 15) * Envelope.Level(amp, step, gate, rate, velocity, Pitch));

    protected override double SampleWide(int step) =>
        pitched[step] * (double)noteGain / 32768 * Envelope.Level(amp, step, gate, rate, velocity, Pitch);

    protected override void Restart()
    {
    }
}

/// <summary>A hit that a choke cuts: it falls to silence in a straight line from a place on, and ends.</summary>
internal sealed class ChokedHit(ToneHit inner, int cutAt, int fade) : ToneHit(inner.Start, (int)Math.Min(inner.Total, (long)cutAt + fade), inner.Pitch)
{
    protected override int Sample(int step)
    {
        int value = inner.Step();
        return step < cutAt ? value : (int)((long)value * (fade - (step - cutAt)) / fade);
    }

    protected override double SampleWide(int step)
    {
        double value = inner.StepWide();
        return step < cutAt ? value : value * (fade - (step - cutAt)) / fade;
    }

    protected override void Restart() => inner.Reset();
}

/// <summary>
/// A recording mixed into a take at a level (the sample-set player's mix, W21): its first samples up to a length, the last <c>fade</c> of them
/// falling to nothing. Build and the streaming twin step the same samples.
/// </summary>
internal sealed class MixHit(long start, short[] sample, int gain, int maxLength, int fade, int pitch)
    : ToneHit(start, Math.Max(0, Math.Min(sample.Length, maxLength)), pitch)
{
    /// <summary>Gets the sample and its gain (Q15) of a hit that nothing cuts; null for a cut one.</summary>
    public (short[] Sample, int Gain)? Whole => fade == 0 && Total == sample.Length ? (sample, gain) : null;

    protected override int Sample(int step)
    {
        long v = (long)sample[step] * gain >> 15;
        if (fade > 0 && step > Total - fade) v = v * (Total - step) / fade;
        return Bound(v);
    }

    protected override double SampleWide(int step)
    {
        double v = sample[step] * (double)gain / 32768;
        if (fade > 0 && step > Total - fade) v = v * (Total - step) / fade;
        return v;
    }

    protected override void Restart()
    {
    }
}
