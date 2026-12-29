using System.Numerics;
using System.Runtime.InteropServices;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// Float samples in the integer buffers of a chain (ample 2 and later): each float is written as its bit pattern, so buffers that only copy samples carry them
/// as they are. The live chain (Fuse, Pulse) and the segment planner use this one place to read them as floats, to round them to the 16-bit step a 16-bit block
/// reads (<see cref="FloatTake.Round"/>), or to widen 16-bit samples into the floats the build decodes them to.
/// </summary>
public static class FloatLane
{
    /// <summary>The samples as floats (the same memory).</summary>
    /// <param name="samples">The float bit patterns.</param>
    /// <returns>The floats.</returns>
    public static Span<float> As(Span<int> samples) => MemoryMarshal.Cast<int, float>(samples);

    /// <summary>Turns float bit patterns into 16-bit steps in place: <see cref="FloatTake.Round"/> of every sample, with vectors.</summary>
    /// <param name="samples">The samples.</param>
    public static void Round(Span<int> samples)
    {
        int i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            // a float times 32768 is exact, and so are the whole part and what is left of it: no rounding but the one that is asked for
            Vector<float> scale = new(32768f), half = new(0.5f), top = new(32767f), low = new(-32768f), one = Vector<float>.One, sign = new(-0f);
            for (; i <= samples.Length - Vector<int>.Count; i += Vector<int>.Count)
            {
                Span<int> at = samples.Slice(i, Vector<int>.Count);
                Vector<float> x = Vector.AsVectorSingle(new Vector<int>(at)), v = x * scale;
                v = Vector.ConditionalSelect(Vector.GreaterThan(v, top), top, v);
                v = Vector.ConditionalSelect(Vector.LessThan(v, low), low, v);
                v = Vector.ConditionalSelect(Vector.Equals(x, x), v, Vector<float>.Zero);   // not a number is 0
                Vector<float> whole = Vector.Truncate(v);
                Vector<float> away = Vector.ConditionalSelect(Vector.GreaterThanOrEqual(Vector.Abs(v - whole), half), one | (v & sign), Vector<float>.Zero);
                Vector.ConvertToInt32(whole + away).CopyTo(at);
            }
        }

        for (; i < samples.Length; i++) samples[i] = FloatTake.Round(BitConverter.Int32BitsToSingle(samples[i]));
    }

    /// <summary>Turns 16-bit samples into float bit patterns in place (sample / 32768, exact).</summary>
    /// <param name="samples">The samples.</param>
    public static void Widen(Span<int> samples)
    {
        int i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            Vector<float> step = new(1f / 32768f);   // a power of two: times it is the same as divided by 32768
            for (; i <= samples.Length - Vector<int>.Count; i += Vector<int>.Count)
            {
                Span<int> at = samples.Slice(i, Vector<int>.Count);
                Vector.AsVectorInt32(Vector.ConvertToSingle(new Vector<int>(at)) * step).CopyTo(at);
            }
        }

        for (; i < samples.Length; i++) samples[i] = BitConverter.SingleToInt32Bits(samples[i] / 32768f);
    }

    /// <summary>Writes float samples of a take as bit patterns, interleaved for two channels; frames outside the take are silence.</summary>
    /// <param name="mix">The take, one array per channel (a mono take once).</param>
    /// <param name="firstFrame">The take frame of the first output frame (below 0 is silence).</param>
    /// <param name="buffer">The interleaved output for <c>frames</c> frames of two channels.</param>
    public static void Fill(float[][] mix, long firstFrame, Span<int> buffer)
    {
        int frames = buffer.Length / 2;
        for (int f = 0; f < frames; f++)
        {
            long at = firstFrame + f;
            for (int c = 0; c < 2; c++)
            {
                float[] channel = mix[Math.Min(c, mix.Length - 1)];
                buffer[(2 * f) + c] = BitConverter.SingleToInt32Bits(at >= 0 && at < channel.Length ? channel[at] : 0f);
            }
        }
    }
}
