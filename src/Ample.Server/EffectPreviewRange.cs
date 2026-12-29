using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>Cuts a WAV (mono or stereo, 16 bit) to a range in milliseconds: the audio that a preview of an effect works on; lead is how many seconds it begins before the range.</summary>
internal static class EffectPreviewRange
{
    /// <exception cref="AmpleException">AMP5530 when the take is no WAV file that can be read.</exception>
    public static byte[] Cut(byte[] wav, int fromMs, int toMs, double lead = 0)
    {
        ArgumentNullException.ThrowIfNull(wav);
        try
        {
            return CutWav(wav, fromMs, toMs, lead);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException)
        {
            throw new AmpleException("AMP5530", "The take is not a supported WAV file.", ex);
        }
    }

    private static byte[] CutWav(byte[] wav, int fromMs, int toMs, double lead)
    {
        if (FloatTake.Is(wav))
        {
            // a float take stays float: the effect preview works on the samples as they are
            (float[] fl, float[] fr, bool floatStereo, int floatRate) = FloatTake.Decode(wav);
            (int from0, int to0) = Bounds(fl.Length, floatRate, fromMs, toMs, lead);
            return FloatTake.Encode(fl[from0..to0], floatStereo ? fr[from0..to0] : null, floatRate);
        }

        if (wav.Length >= 44 && System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) == 2)
        {
            (StereoBuffer channels, int stereoRate) = StereoWav.Decode(wav);
            (int first, int last) = Bounds(channels.Left.Length, stereoRate, fromMs, toMs, lead);
            return StereoWav.Encode(new StereoBuffer(channels.Left[first..last], channels.Right[first..last]), stereoRate);
        }

        (short[] samples, int rate) = Wav.Decode(wav);
        (int from, int to) = Bounds(samples.Length, rate, fromMs, toMs, lead);
        return Wav.Encode(samples.AsSpan(from, to - from), rate);
    }

    /// <summary>The first sample of a range and the one after its last, inside a take. The rate is a number of the file: one that no sound has is refused (SA-14).</summary>
    /// <exception cref="AmpleException">AMP5530 for a sample rate that cannot be.</exception>
    internal static (int First, int Last) Bounds(int length, int rate, int fromMs, int toMs, double lead = 0)
    {
        if (rate is < 1000 or > 768_000) throw new AmpleException("AMP5530", "The take is not a supported WAV file: its sample rate cannot be right.");
        int first = (int)Math.Min(length, (long)Math.Max(0, fromMs) * rate / 1000);
        first = (int)Math.Max(0, first - Math.Round(lead * rate));   // the seconds from the bar line before the range
        int last = (int)Math.Min(length, (long)Math.Max(fromMs, toMs) * rate / 1000);
        return (first, Math.Max(first, last));
    }
}
