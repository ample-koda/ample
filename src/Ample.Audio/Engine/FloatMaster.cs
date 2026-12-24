using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The master of a float mix (ample 2): the look-ahead limiter in float, then one rounding to 16 bits with TPDF dither (<see cref="FloatTake.Dither"/>).
/// The same steps as the 16-bit limiter (<c>AudioEffects.Limit</c>), with float gains: only additions, multiplications, divisions, minimum and maximum, so the browser
/// twin (<c>web/lib/float-take.mjs</c>) gives the same samples.
/// </summary>
public static class FloatMaster
{
    /// <summary>Limits a float mix to a ceiling and rounds it once to 16-bit WAV bytes.</summary>
    /// <param name="mix">The float take of the mix.</param>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel (-100 is -1 dB), -2400 to 0.</param>
    /// <param name="seed">The seed of the dither (the master seed of the song).</param>
    /// <param name="firstFrame">The frame of the song where the mix starts.</param>
    /// <returns>The 16-bit master take.</returns>
    public static byte[] Render(byte[] mix, int ceilingCentiDb, ulong seed, long firstFrame)
    {
        (float[] left, float[] right, bool stereo, int rate) = FloatTake.Decode(mix);
        float[][] limited = stereo ? Limit(ceilingCentiDb, rate, left, right) : Limit(ceilingCentiDb, rate, left);
        if (!stereo) return Wav.Encode(FloatTake.Dither(limited[0], seed, 0, firstFrame), rate);
        (short[] l, short[] r) = FloatTake.DitherPair(limited[0], limited[1], seed, firstFrame);
        return StereoWav.Encode(new StereoBuffer(l, r), rate);
    }

    /// <summary>
    /// Limits a mix to a ceiling and keeps it float (ample 3): the same limiter as <see cref="Render"/>, but no rounding to 16 bits and no dither, so the master take
    /// is a float take. The 16-bit step, with dither, happens in the 16-bit export (<see cref="FloatExport"/>) and in the player. A 16-bit mix is read as samples / 32768.
    /// </summary>
    /// <param name="mix">The take of the mix.</param>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel (-100 is -1 dB), -2400 to 0.</param>
    /// <returns>The float master take.</returns>
    public static byte[] RenderFloat(byte[] mix, int ceilingCentiDb)
    {
        // the mix is read where it lies and the limited samples go straight into the take: no float arrays in between (plan D step 10)
        FloatTake.FloatView view = new(mix);
        bool stereo = view.Stereo;
        double[] prefix = GainPrefix(ceilingCentiDb, view.SampleRate, view.Frames, i =>
            stereo ? Math.Max(Math.Abs((double)view.Left(i)), Math.Abs((double)view.Right(i))) : Math.Abs((double)view.Left(i)));
        int look = LookFrames(view.SampleRate);
        byte[] take = FloatTake.Header(view.Frames, stereo, view.SampleRate);
        for (int k = 0; k < view.Frames; k++)
        {
            double gain = (prefix[k + look + 1] - prefix[k + 1]) / look;
            FloatTake.Write(take, k, 0, stereo, (float)(view.Left(k) * gain));
            if (stereo) FloatTake.Write(take, k, 1, true, (float)(view.Right(k) * gain));
        }

        return take;
    }

    /// <summary>The ceiling of the float limiter as the 16-bit limiter has it (a Q15 gain of full scale), so the two agree on where the ceiling is.</summary>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel.</param>
    /// <returns>The ceiling (1.0 is full scale).</returns>
    public static double Ceiling(int ceilingCentiDb) => ((long)FixedAudio.GainFromCentiDb(Math.Clamp(ceilingCentiDb, -2400, 0)) * 32767 >> 15) / 32768.0;

    /// <summary>The look-ahead of the float limiter: 5 ms.</summary>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The frames.</returns>
    public static int LookFrames(int rate) => Math.Max(1, Fine.Samples(500, rate));

    /// <summary>The release of the float limiter: 100 ms.</summary>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The frames.</returns>
    public static int ReleaseFrames(int rate) => Math.Max(1, Fine.Samples(10000, rate));

    /// <summary>The look-ahead limiter of the master in float: 5 ms look-ahead, 100 ms release, the gain is the minimum over the look-ahead, then its running mean.</summary>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="channels">The channels (all of the same length).</param>
    /// <returns>The limited channels.</returns>
    internal static float[][] Limit(int ceilingCentiDb, int rate, params float[][] channels)
    {
        int look = LookFrames(rate);
        int length = channels[0].Length;
        double[] prefix = GainPrefix(ceilingCentiDb, rate, length, i =>
        {
            double level = 0;
            foreach (float[] channel in channels) level = Math.Max(level, Math.Abs((double)channel[i]));
            return level;
        });
        float[][] y = [.. channels.Select(_ => new float[length])];
        for (int k = 0; k < length; k++)
        {
            double gain = (prefix[k + look + 1] - prefix[k + 1]) / look;
            for (int c = 0; c < channels.Length; c++) y[c][k] = (float)(channels[c][k] * gain);
        }

        return y;
    }

    /// <summary>
    /// The running sums of the limiter's gain (the gain of frame k is <c>(prefix[k + look + 1] - prefix[k + 1]) / look</c>): the minimum over the look-ahead
    /// of what each frame needs, then summed. The sums are written over the array of what each frame needs, which is no longer read by then (plan D step 10).
    /// </summary>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="length">The frames.</param>
    /// <param name="levelAt">The loudest channel at a frame, as a magnitude.</param>
    /// <returns>The sums, <c>length + look + 1</c> long.</returns>
    private static double[] GainPrefix(int ceilingCentiDb, int rate, int length, Func<int, double> levelAt)
    {
        double ceiling = Ceiling(ceilingCentiDb);
        int look = LookFrames(rate);
        int release = ReleaseFrames(rate);
        int total = length + look;
        double[] need = new double[total + 1], floor = new double[total];
        int[] queue = new int[total];
        double previous = 1;
        for (int i = 0; i < total; i++)
        {
            double level = i < length ? levelAt(i) : 0;
            double wanted = level > ceiling ? ceiling / level : 1;
            previous = wanted < previous ? wanted : Math.Min(wanted, previous + ((1 - previous) / release));
            need[i] = previous;
        }

        // the minimum over the last look + 1 values (monotonic queue), then a running mean over the last look values
        int head = 0, tail = 0;
        for (int i = 0; i < total; i++)
        {
            while (tail > head && need[queue[tail - 1]] >= need[i]) tail--;
            queue[tail++] = i;
            while (queue[head] < i - look) head++;
            floor[i] = need[queue[head]];
        }

        double[] prefix = need;   // need[i] is not read again: the sums take its place
        prefix[0] = 0;
        for (int i = 0; i < total; i++) prefix[i + 1] = prefix[i] + floor[i];
        return prefix;
    }
}
