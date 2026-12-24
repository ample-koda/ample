using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>
/// The size of what one render makes. Every renderer allocates <c>BarCount * SamplesPerBar</c> samples; with a slow tempo, a long meter and many bars
/// the product does not fit an int (tempo 20, meter 16/2 and 1024 bars gave a master that was silently 100 times too short, and about 480 bars asked for
/// a 4 GB buffer). It is checked once, where the request is made, so that the product is always a valid size afterwards (security finding 47).
/// </summary>
public static class RenderLimits
{
    /// <summary>The most samples one render of a block may be long: 2^28, about 100 minutes at 44.1 kHz.</summary>
    public const long MaxRenderSamples = 1L << 28;

    /// <summary>Refuses a render whose length in samples is not between 0 and <see cref="MaxRenderSamples"/>.</summary>
    /// <param name="samplesPerBar">The samples of one bar.</param>
    /// <param name="bars">The number of bars that are rendered.</param>
    public static void Check(int samplesPerBar, int bars)
    {
        if (samplesPerBar < 0 || bars < 0 || (long)samplesPerBar * bars > MaxRenderSamples)
        {
            throw new AmpleException(
                "AMP5531",
                $"The song is too long to render: {bars} bars of {samplesPerBar} samples are more than {MaxRenderSamples} samples (about 100 minutes). " +
                "Use a faster tempo or fewer bars.");
        }
    }

    /// <summary>The most bytes the sounds of one block may take together: 2 GiB.</summary>
    public const long MaxOutputBytes = 1L << 31;

    /// <summary>Refuses a render with several outputs that would not fit, before anything is allocated.</summary>
    /// <param name="frames">The frames of one output.</param>
    /// <param name="outputs">How many outputs there are.</param>
    /// <param name="bytesPerFrame">The bytes of a frame of one output (8 for stereo floats, 4 for stereo 16 bit).</param>
    /// <exception cref="AmpleException">AMP5815.</exception>
    public static void CheckOutputs(long frames, int outputs, int bytesPerFrame)
    {
        long one = Math.Max(0, frames) * bytesPerFrame;
        if (one <= Array.MaxLength - 64 && one * outputs <= MaxOutputBytes) return;
        throw new AmpleException(
            "AMP5815",
            FormattableString.Invariant($"{outputs} outputs of {frames} frames take {one * outputs / 1048576} MB; one block may give 2048 MB. ")
            + "Read fewer lanes of this block, give the others to a second tracker block, make the block shorter, or write takes 16.");
    }
}
