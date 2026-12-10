using System.Runtime.InteropServices;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Playback;

/// <summary>
/// Float samples in the integer buffers of the live chain (ample 2): an input that was asked for floats (<see cref="IFuseInput.GiveFloat"/>) writes each float
/// as its bit pattern, so rings and wrappers that only copy samples carry them as they are. One place turns them into floats, rounds them to the 16-bit step
/// a 16-bit block reads (<see cref="FloatTake.Round"/>, as the build's decoders), or turns 16-bit samples into the floats the build decodes them to.
/// </summary>
public static class FloatBits
{
    /// <summary>The samples as floats (the same memory).</summary>
    /// <param name="samples">The float bit patterns.</param>
    /// <returns>The floats.</returns>
    public static Span<float> As(Span<int> samples) => MemoryMarshal.Cast<int, float>(samples);

    /// <summary>Turns float bit patterns into 16-bit steps in place, as a block that reads 16 bits reads a float take.</summary>
    /// <param name="samples">The samples.</param>
    public static void Round(Span<int> samples)
    {
        for (int i = 0; i < samples.Length; i++) samples[i] = FloatTake.Round(BitConverter.Int32BitsToSingle(samples[i]));
    }

    /// <summary>Turns 16-bit samples into float bit patterns in place (sample / 32768, exact), as the build decodes a 16-bit take to floats.</summary>
    /// <param name="samples">The samples.</param>
    public static void Widen(Span<int> samples)
    {
        for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.SingleToInt32Bits(samples[i] / 32768f);
    }
}
