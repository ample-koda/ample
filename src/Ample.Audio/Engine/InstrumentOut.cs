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

    /// <summary>A sum at the 16-bit scale as float samples: <c>sum / 32768f</c>.</summary>
    /// <param name="sum">The sum.</param>
    /// <param name="length">How many samples (the array may be longer).</param>
    /// <returns>The float samples.</returns>
    internal static float[] ToFloat(long[] sum, int length)
    {
        float[] x = new float[length];
        for (int i = 0; i < length; i++) x[i] = sum[i] / 32768f;
        return x;
    }

    /// <summary>A sum of doubles at the 16-bit scale as float samples: <c>(float)(sum / 32768.0)</c>.</summary>
    /// <param name="sum">The sum.</param>
    /// <param name="length">How many samples.</param>
    /// <returns>The float samples.</returns>
    internal static float[] ToFloat(double[] sum, int length)
    {
        float[] x = new float[length];
        for (int i = 0; i < length; i++) x[i] = (float)(sum[i] / 32768.0);
        return x;
    }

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
        if (floating) return FloatTake.Encode(ToFloat(left, length), right is null ? null : ToFloat(right, length), rate);
        short[] Limited(long[] samples)
        {
            short[] limited = new short[length];
            for (int i = 0; i < length; i++) limited[i] = FixedAudio.Limit(samples[i], limiter == "soft");
            return limited;
        }

        short[] pcm = Limited(left);
        return right is null ? Wav.Encode(pcm, rate, cancellationToken) : StereoWav.Encode(new StereoBuffer(pcm, Limited(right)), rate);
    }

    /// <summary>The take of a double sum at the 16-bit scale in float mode (no limit, no clip).</summary>
    /// <param name="left">The left sum.</param>
    /// <param name="right">The right sum, or null for mono.</param>
    /// <param name="length">How many samples.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The float take.</returns>
    internal static byte[] Float(double[] left, double[]? right, int length, int rate) =>
        FloatTake.Encode(ToFloat(left, length), right is null ? null : ToFloat(right, length), rate);

    /// <summary>Digital silence of a block: a float take in float mode, else a 16-bit take.</summary>
    /// <param name="length">How many samples.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="floating">Whether the block writes a float take.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The WAV bytes.</returns>
    internal static byte[] Silence(int length, int rate, bool floating, CancellationToken cancellationToken = default) =>
        floating ? FloatTake.Encode(new float[length], null, rate) : Wav.Encode(new short[length], rate, cancellationToken);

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
        float[] Side(IReadOnlyList<ToneHit> hits)
        {
            double[] sum = new double[length];
            ToneHit.AddInto(sum, hits, stop);
            float[] x = new float[length];
            for (int i = 0; i < length; i++) x[i] = Gained(sum[i], gain);
            return x;
        }

        float[] l = Side(left);
        return FloatTake.Encode(l, right is null ? null : Side(right), rate);
    }

    /// <summary>One float sample of a sum: <c>(float)(sum * gain / 32768 / 32768)</c> with a gain, else <c>sum / 32768f</c>.</summary>
    /// <param name="sum">The sum at the 16-bit scale.</param>
    /// <param name="gain">The Q15 gain, or 0 for none.</param>
    /// <returns>The float sample.</returns>
    internal static float Gained(double sum, int gain) => gain == 0 ? (float)(sum / 32768.0) : (float)(sum * gain / 32768.0 / 32768.0);
}
