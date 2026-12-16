using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The pitch wheel of the live notes of a streaming instrument (the on-screen keyboard's wheel, a MIDI keyboard's wheel): any thread sets the bend in semitones,
/// the audio thread reads it once per buffer, moves towards it smoothly (about 15 ms, so a jump of the wheel does not click) and gives the pitch ratio of each
/// frame of the buffer as a straight line from the ratio at its start to the ratio at its end. Only live notes bend; the notes of the take play as Build made them.
/// No allocation; the ratio is not part of any take, so the platform's <c>Math.Pow</c> is fine here.
/// </summary>
public sealed class LiveBend
{
    private const double SmoothSeconds = 0.015;
    private long target;   // the bits of the double the writer asked for
    private double now;
    private double ratioStart = 1;
    private double ratioEnd = 1;
    private int frames = 1;

    /// <summary>Gets a value indicating whether live notes bend in this buffer (or the wheel was moved and has not come back to the middle yet).</summary>
    public bool Active { get; private set; }

    /// <summary>Gets the bend the writer last asked for, in semitones.</summary>
    public double Target => BitConverter.Int64BitsToDouble(Interlocked.Read(ref target));

    /// <summary>Asks for a bend (any thread).</summary>
    /// <param name="semitones">Semitones, -24 to 24; 0 is the middle.</param>
    public void Set(double semitones) =>
        Interlocked.Exchange(ref target, BitConverter.DoubleToInt64Bits(double.IsFinite(semitones) ? Math.Clamp(semitones, -24, 24) : 0));

    /// <summary>Starts a buffer (the audio thread): the bend moves towards the target over the frames of this buffer.</summary>
    /// <param name="count">The frames of the buffer.</param>
    /// <param name="rate">The rate.</param>
    public void Begin(int count, int rate)
    {
        double wanted = Target;
        frames = Math.Max(1, count);
        ratioStart = ratioEnd;
        // a bend from a live key is never a take, so there are no bits of ample 1 or 2 to keep: the engine's own maths (#2515)
        double step = 1 - EngineMath.Exp(-frames / Math.Max(1.0, SmoothSeconds * Math.Max(1, rate)));
        now += (wanted - now) * step;
        if (Math.Abs(wanted - now) < 1e-4) now = wanted;
        ratioEnd = now == 0 ? 1 : EngineMath.Exp2(now / 12);
        Active = now != 0 || ratioStart != 1;
    }

    /// <summary>The pitch ratio at a frame of the buffer (1 when nothing bends).</summary>
    /// <param name="frame">The frame, 0 to the count of <see cref="Begin"/>.</param>
    /// <returns>The ratio.</returns>
    public double Ratio(int frame) => ratioStart + ((ratioEnd - ratioStart) * Math.Clamp(frame + 1, 0, frames) / frames);
}

/// <summary>
/// A voice stepped at a pitch ratio (the live notes of a bent instrument): the voice's own steps are taken faster or slower and the output is read between the last
/// two steps (linear), as a tape that runs faster sounds higher. One per place of a live note; no allocation.
/// </summary>
public struct BentStepper
{
    private double frac;
    private int previous;
    private int current;

    /// <summary>Gets the last sample the voice gave.</summary>
    public readonly int Last => current;

    /// <summary>Starts for a new voice (or when the bend begins): the voice's last sample is where it reads from.</summary>
    /// <param name="last">The last sample the voice gave, 0 for a new voice.</param>
    public void Reset(int last)
    {
        frac = 0;
        previous = last;
        current = last;
    }

    /// <summary>Notes the sample of a voice stepped at its own pitch (no bend), so a bend that starts reads on from it.</summary>
    /// <param name="sample">The sample.</param>
    public void Plain(int sample)
    {
        frac = 0;
        previous = sample;
        current = sample;
    }

    /// <summary>The next output at a ratio: steps the voice as many times as the ratio needs and reads between its last two samples.</summary>
    /// <param name="ratio">The pitch ratio (0.25 to 4).</param>
    /// <param name="step">Steps the voice once and gives its sample.</param>
    /// <param name="state">The voice (passed on, so no closure is made).</param>
    /// <typeparam name="T">The voice type.</typeparam>
    /// <returns>The sample.</returns>
    public int Next<T>(double ratio, Func<T, int> step, T state)
    {
        ArgumentNullException.ThrowIfNull(step);
        frac += Math.Clamp(ratio, 0.25, 4);
        while (frac >= 1)
        {
            previous = current;
            current = step(state);
            frac -= 1;
        }

        return previous + (int)((current - previous) * frac);
    }
}

/// <summary>A stereo voice (or a note of several voices) stepped at a pitch ratio, as <see cref="BentStepper"/> for two channels. No allocation.</summary>
public struct BentStereo
{
    private double frac;
    private long previousLeft, previousRight, currentLeft, currentRight;

    /// <summary>Starts for a new note.</summary>
    public void Reset()
    {
        frac = 0;
        previousLeft = previousRight = currentLeft = currentRight = 0;
    }

    /// <summary>Notes a frame stepped at its own pitch (no bend).</summary>
    /// <param name="left">The left sample.</param>
    /// <param name="right">The right sample.</param>
    public void Plain(long left, long right)
    {
        frac = 0;
        previousLeft = currentLeft = left;
        previousRight = currentRight = right;
    }

    /// <summary>The next frame at a ratio.</summary>
    /// <param name="ratio">The pitch ratio (0.25 to 4).</param>
    /// <param name="step">Steps the note one frame and gives it.</param>
    /// <param name="state">The note.</param>
    /// <typeparam name="T">The note type.</typeparam>
    /// <returns>The frame.</returns>
    public (long Left, long Right) Next<T>(double ratio, Func<T, (long Left, long Right)> step, T state)
    {
        ArgumentNullException.ThrowIfNull(step);
        frac += Math.Clamp(ratio, 0.25, 4);
        while (frac >= 1)
        {
            previousLeft = currentLeft;
            previousRight = currentRight;
            (currentLeft, currentRight) = step(state);
            frac -= 1;
        }

        return (previousLeft + (long)((currentLeft - previousLeft) * frac), previousRight + (long)((currentRight - previousRight) * frac));
    }
}
