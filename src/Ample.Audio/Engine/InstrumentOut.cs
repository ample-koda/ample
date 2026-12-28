using System.Buffers.Binary;

namespace Ample.Audio.Engine;

/// <summary>
/// The one end point of the instruments that sum 16-bit scale integers (samplers, drums, bass, piano, gm, midi, sequencer, speech, ...): in ample 3
/// (<see cref="FloatTake.Makes(string, bool, FloatMode)"/> says float for the block type) the sum is written as a float take, the sum divided by 32768, with no limiter, no
/// clip and no rounding; otherwise the exact old bytes (<see cref="FixedAudio.Limit"/> and <c>Wav.Encode</c> or <c>StereoWav.Encode</c>).
/// JavaScript twin: <c>web/lib/instrument-out.mjs</c>.
/// </summary>
internal static class InstrumentOut
{
    /// <summary>Whether a block of this type writes a float take in this request.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="r">The request.</param>
    /// <returns>True for a float take.</returns>
    internal static bool Floats(string type, RenderRequest r) => FloatTake.Makes(type, false, r.FloatMode);

    /// <summary>The take of an instrument whose sum is made of integers at the 16-bit scale.</summary>
    /// <param name="left">The left sum (or the only one).</param>
    /// <param name="right">The right sum, or null for a mono take.</param>
    /// <param name="length">How many samples (the arrays may be longer).</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="limiter">"soft" for the soft knee of the 16-bit take, else a hard clip (16-bit take only).</param>
    /// <param name="floating">Whether the block writes a float take.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The WAV bytes.</returns>
    internal static byte[] Encode(long[] left, long[]? right, int length, int rate, string limiter, bool floating, CancellationToken cancellationToken = default)
    {
        // the samples go straight into the bytes of the take: no arrays of the song in between (MEM-3)
        bool stereo = right is not null, soft = limiter == "soft";
        byte[] take = floating ? FloatTake.Header(length, stereo, rate) : stereo ? StereoWav.Header(length, rate) : Wav.Header(length, rate);
        int stride = stereo ? 4 : 2;
        for (int i = 0; i < length; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (floating)
            {
                FloatTake.Write(take, i, 0, stereo, left[i] / 32768f);
                if (right is not null) FloatTake.Write(take, i, 1, true, right[i] / 32768f);
                continue;
            }

            BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(44 + (i * stride)), FixedAudio.Limit(left[i], soft));
            if (right is not null) BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(46 + (i * stride)), FixedAudio.Limit(right[i], soft));
        }

        return take;
    }

    /// <summary>The take of a double sum at the 16-bit scale in float mode (no limit, no clip).</summary>
    /// <param name="left">The left sum.</param>
    /// <param name="right">The right sum, or null for mono.</param>
    /// <param name="length">How many samples.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The float take.</returns>
    internal static byte[] Float(double[] left, double[]? right, int length, int rate)
    {
        byte[] take = FloatTake.Header(length, right is not null, rate);
        for (int i = 0; i < length; i++)
        {
            FloatTake.Write(take, i, 0, right is not null, (float)(left[i] / 32768.0));
            if (right is not null) FloatTake.Write(take, i, 1, true, (float)(right[i] / 32768.0));
        }

        return take;
    }

    /// <summary>Digital silence of a block: a float take in float mode, else a 16-bit take.</summary>
    /// <param name="length">How many samples.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="floating">Whether the block writes a float take.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The WAV bytes.</returns>
    internal static byte[] Silence(int length, int rate, bool floating, CancellationToken cancellationToken = default) =>
        floating ? FloatTake.Header(length, false, rate) : Wav.Encode(new short[length], rate, cancellationToken);

    /// <summary>The take of the hits of a built-in instrument in float mode: the hits added without a clip, full scale 32768, as a float take.</summary>
    /// <param name="length">How many samples.</param>
    /// <param name="left">The hits of the left side (or the only side).</param>
    /// <param name="right">The hits of the right side, or null for mono.</param>
    /// <param name="gain">The Q15 gain of the take (32768 is 0 dB), or 0 for none.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="stop">Stops the render.</param>
    /// <returns>The float take.</returns>
    internal static byte[] Hits(int length, IReadOnlyList<ToneHit> left, IReadOnlyList<ToneHit>? right, int gain, int rate, CancellationToken stop)
    {
        byte[] take = FloatTake.Header(length, right is not null, rate);
        void Side(IReadOnlyList<ToneHit> hits, int channel)
        {
            double[] sum = new double[length];
            ToneHit.AddInto(sum, hits, stop);
            for (int i = 0; i < length; i++) FloatTake.Write(take, i, channel, right is not null, Gained(sum[i], gain));
        }

        Side(left, 0);
        if (right is not null) Side(right, 1);
        return take;
    }

    /// <summary>One float sample of a sum: <c>(float)(sum * gain / 32768 / 32768)</c> with a gain, else <c>sum / 32768f</c>.</summary>
    /// <param name="sum">The sum at the 16-bit scale.</param>
    /// <param name="gain">The Q15 gain, or 0 for none.</param>
    /// <returns>The float sample.</returns>
    internal static float Gained(double sum, int gain) => gain == 0 ? (float)(sum / 32768.0) : (float)(sum * gain / 32768.0 / 32768.0);
}
