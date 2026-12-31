using System.Buffers.Binary;
using System.Text;

namespace Ample.Audio.Engine;

/// <summary>The sample format of an export.</summary>
public enum ExportDepth
{
    /// <summary>16-bit PCM.</summary>
    Pcm16 = 16,

    /// <summary>24-bit PCM.</summary>
    Pcm24 = 24,

    /// <summary>32-bit float.</summary>
    FloatingPoint32 = 32,
}

/// <summary>
/// The real export of a float master (plan/float-ample4, step 2): the float mix before the 16-bit step of <see cref="FloatMaster"/>, limited or not,
/// written as 16-bit, 24-bit or 32-bit float with TPDF dither at the last step only. A separate take with its own key, so the 16-bit master and its
/// hashes stay as they are. With the limiter off and no dither, 32-bit float is the float mix itself, sample for sample.
/// </summary>
public static class FloatExport
{
    /// <summary>Renders the export bytes of a float mix.</summary>
    /// <param name="mix">The float take of the master's input.</param>
    /// <param name="ceilingCentiDb">The ceiling of the limiter in hundredths of a decibel.</param>
    /// <param name="limiter">Whether the master limiter runs; off keeps values above 1.0 (only with <see cref="ExportDepth.FloatingPoint32"/>).</param>
    /// <param name="depth">The sample format.</param>
    /// <param name="dither">Whether the last step adds TPDF dither (ignored for float).</param>
    /// <param name="seed">The seed of the dither.</param>
    /// <param name="firstFrame">The frame of the song where the mix starts.</param>
    /// <param name="truePeak">Whether the ceiling of the limiter holds the peaks between the samples too (<c>true-peak on</c> of the master).</param>
    /// <returns>A WAV file.</returns>
    public static byte[] Render(byte[] mix, int ceilingCentiDb, bool limiter, ExportDepth depth, bool dither, ulong seed, long firstFrame, bool truePeak = false)
    {
        (float[] left, float[] right, bool stereo, int rate) = FloatTake.Decode(mix);
        if (limiter || depth != ExportDepth.FloatingPoint32)
        {
            // limiter off with an integer depth: the ceiling of 0 dB still keeps the values inside the range (only 32-bit float may leave it)
            float[][] limited = FloatMaster.Limit(limiter ? ceilingCentiDb : 0, rate, limiter && truePeak, stereo ? [left, right] : [left]);
            left = limited[0];
            right = stereo ? limited[1] : left;
        }

        return depth switch
        {
            ExportDepth.FloatingPoint32 => FloatTake.Encode(left, stereo ? right : null, rate),
            ExportDepth.Pcm24 => Pcm24(left, stereo ? right : null, rate, dither, seed, firstFrame),
            _ => Pcm16(left, stereo ? right : null, rate, dither, seed, firstFrame),
        };
    }

    private static byte[] Pcm16(float[] left, float[]? right, int rate, bool dither, ulong seed, long firstFrame)
    {
        if (dither)
        {
            if (right is null) return Wav.Encode(FloatTake.Dither(left, seed, 0, firstFrame), rate);
            (short[] l, short[] r) = FloatTake.DitherPair(left, right, seed, firstFrame);
            return StereoWav.Encode(new StereoBuffer(l, r), rate);
        }

        short[] a = [.. left.Select(FloatTake.Round)];
        if (right is null) return Wav.Encode(a, rate);
        return StereoWav.Encode(new StereoBuffer(a, [.. right.Select(FloatTake.Round)]), rate);
    }

    private static byte[] Pcm24(float[] left, float[]? right, int rate, bool dither, ulong seed, long firstFrame)
    {
        int channels = right is null ? 1 : 2, frames = left.Length, dataBytes = checked(frames * channels * 3);
        byte[] bytes = new byte[44 + dataBytes];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 36 + dataBytes);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28), rate * channels * 3);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(32), (short)(channels * 3));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(34), 24);
        Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), dataBytes);
        uint key = FloatTake.DitherKey(seed);
        for (int i = 0; i < frames; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                float x = c == 0 ? left[i] : right![i];
                int v = Sample24(x, key, c, firstFrame + i, dither);
                int at = 44 + (((i * channels) + c) * 3);
                bytes[at] = (byte)v;
                bytes[at + 1] = (byte)(v >> 8);
                bytes[at + 2] = (byte)(v >> 16);
            }
        }

        return bytes;
    }

    /// <summary>One 24-bit sample: the nearest step, or with dither the TPDF noise of <see cref="FloatTake.DitherSample"/> at the 24-bit step; digital silence stays 0.</summary>
    /// <param name="x">The float sample.</param>
    /// <param name="key">The dither key.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="frame">The frame of the song.</param>
    /// <param name="dither">Whether to dither.</param>
    /// <returns>The signed 24-bit value.</returns>
    internal static int Sample24(float x, uint key, int channel, long frame, bool dither)
    {
        if (x == 0) return 0;
        double d = 0.5;
        if (dither)
        {
            uint at = unchecked((uint)(frame * 4) + (uint)(channel * 2));
            d = (((FloatTake.Hash(unchecked(key + at)) + (double)FloatTake.Hash(unchecked(key + at + 1))) / 4294967296.0) - 1) + 0.5;
        }

        double v = Math.Floor((x * 8388608.0) + d);
        return v >= 8388607 ? 8388607 : v <= -8388608 ? -8388608 : (int)v;
    }
}
