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

    /// <summary>
    /// Refuses a block whose own settings give a length (chop, silence) over <see cref="MaxRenderSamples"/>, before its sound is made (security finding 207). The song around it
    /// can be one bar long, so <see cref="Check"/> says nothing about it.
    /// </summary>
    /// <param name="samples">The length as it was worked out, in a long.</param>
    /// <param name="block">The type of the block.</param>
    /// <param name="advice">What makes it shorter.</param>
    /// <returns>The length.</returns>
    /// <exception cref="AmpleException">AMP5531.</exception>
    public static int CheckLength(long samples, string block, string advice)
    {
        if (samples is >= 0 and <= MaxRenderSamples) return (int)samples;
        throw new AmpleException(
            "AMP5531",
            FormattableString.Invariant($"The {block} is too long to render: {samples} samples are more than {MaxRenderSamples} samples (about 100 minutes). {advice}"));
    }

    /// <summary>
    /// The longest recording in 32-bit float that a song can play as one import-audio block. The file is read into one array (just under 2 GB); a file of another rate than the
    /// song may give at most <see cref="SampleSet.MaxResampledFrames"/> frames (about 25 minutes); and the song with its tail has <see cref="MaxRenderSamples"/>.
    /// </summary>
    /// <param name="fileRate">The rate of the recording.</param>
    /// <param name="channels">The channels of the recording.</param>
    /// <param name="songRate">The rate of the song.</param>
    /// <returns>The seconds, a little on the safe side; 0 when a song cannot play the file at all (more than two channels).</returns>
    public static double LongestImportSeconds(int fileRate, int channels, int songRate)
    {
        if (channels is < 1 or > 2 || fileRate <= 0 || songRate <= 0) return 0;
        double read = (Array.MaxLength - 4096) / (4.0 * channels * fileRate);
        double render = (MaxRenderSamples / (double)songRate) - 60;   // room for the last bar and the tail of the master
        double resampled = fileRate == songRate ? double.MaxValue : SampleSet.MaxResampledFrames / (double)songRate;
        return Math.Max(0, Math.Min(read, Math.Min(render, resampled)) - 1);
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
