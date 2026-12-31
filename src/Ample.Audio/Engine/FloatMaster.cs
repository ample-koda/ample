using System.Buffers.Binary;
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
    /// <param name="truePeak">Whether the ceiling holds the peaks between the samples too (<c>true-peak on</c>).</param>
    /// <returns>The 16-bit master take.</returns>
    public static byte[] Render(byte[] mix, int ceilingCentiDb, ulong seed, long firstFrame, bool truePeak = false)
    {
        // limited, dithered and written frame by frame: no float and 16-bit arrays of the song in between (MEM-3)
        FloatTake.FloatView view = new(mix);
        bool stereo = view.Stereo;
        byte[] take = stereo ? StereoWav.Header(view.Frames, view.SampleRate) : Wav.Header(view.Frames, view.SampleRate);
        uint key = FloatTake.DitherKey(seed);
        Func<int, double> levelAt = LevelAt(mix, truePeak);
        Gains(ceilingCentiDb, view.SampleRate, view.Frames, levelAt, (k, gain) =>
        {
            float left = (float)(view.Left(k) * gain);
            short l = FloatTake.DitherSample(left, key, 0, firstFrame + k);
            if (!stereo)
            {
                BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(44 + (k * 2)), l);
                return;
            }

            // equal sides get the noise of the left side, as FloatTake.DitherPair
            float right = (float)(view.Right(k) * gain);
            BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(44 + (k * 4)), l);
            BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(46 + (k * 4)), right == left ? l : FloatTake.DitherSample(right, key, 1, firstFrame + k));
        }, past: truePeak);
        return take;
    }

    /// <summary>
    /// Limits a mix to a ceiling and keeps it float (ample 3): the same limiter as <see cref="Render"/>, but no rounding to 16 bits and no dither, so the master take
    /// is a float take. The 16-bit step, with dither, happens in the 16-bit export (<see cref="FloatExport"/>) and in the player. A 16-bit mix is read as samples / 32768.
    /// </summary>
    /// <param name="mix">The take of the mix.</param>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel (-100 is -1 dB), -2400 to 0.</param>
    /// <param name="truePeak">Whether the ceiling holds the peaks between the samples too (<c>true-peak on</c>).</param>
    /// <returns>The float master take.</returns>
    public static byte[] RenderFloat(byte[] mix, int ceilingCentiDb, bool truePeak = false)
    {
        // the mix is read where it lies and the limited samples go straight into the take: no float arrays in between (plan D step 10)
        FloatTake.FloatView view = new(mix);
        bool stereo = view.Stereo;
        byte[] take = FloatTake.Header(view.Frames, stereo, view.SampleRate);
        Func<int, double> levelAt = LevelAt(mix, truePeak);
        Gains(ceilingCentiDb, view.SampleRate, view.Frames, levelAt, (k, gain) =>
        {
            FloatTake.Write(take, k, 0, stereo, (float)(view.Left(k) * gain));
            if (stereo) FloatTake.Write(take, k, 1, true, (float)(view.Right(k) * gain));
        }, past: truePeak);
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
    internal static float[][] Limit(int ceilingCentiDb, int rate, params float[][] channels) => Limit(ceilingCentiDb, rate, false, channels);

    /// <summary>The limiter of <see cref="Limit(int, int, float[][])"/>, whose ceiling can hold the peaks between the samples too.</summary>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="truePeak">Whether those peaks count.</param>
    /// <param name="channels">The channels (all of the same length).</param>
    /// <returns>The limited channels.</returns>
    internal static float[][] Limit(int ceilingCentiDb, int rate, bool truePeak, params float[][] channels)
    {
        int length = channels[0].Length;
        float[][] y = [.. channels.Select(_ => new float[length])];
        Func<int, double>? peaks = truePeak ? TruePeaks(channels.Length, (c, i) => i < length ? channels[c][i] : 0) : null;
        Gains(ceilingCentiDb, rate, length, i =>
        {
            if (peaks is not null) return peaks(i);
            double level = 0;
            foreach (float[] channel in channels) level = Math.Max(level, Math.Abs((double)channel[i]));
            return level;
        }, (k, gain) =>
        {
            for (int c = 0; c < channels.Length; c++) y[c][k] = (float)(channels[c][k] * gain);
        }, past: truePeak);
        return y;
    }

    /// <summary>The true peak of every frame, asked in order from 0 on (also past the end, where the sound is silent): the detector of the limiter block at four times the rate.</summary>
    /// <param name="channels">The channels.</param>
    /// <param name="sampleAt">The sample of a channel at a frame.</param>
    /// <returns>The level of a frame, the louder of the channels.</returns>
    internal static Func<int, double> TruePeaks(int channels, Func<int, int, double> sampleAt)
    {
        TruePeak.Follower follower = new(channels, TruePeakFactor, TruePeak.LongTaps);
        int next = 0;
        return frame =>
        {
            double level = -1;
            for (; next <= frame + follower.Late; next++)
            {
                for (int c = 0; c < channels; c++) follower.Take(c, sampleAt(c, next));
                level = follower.Next();
            }

            return level;
        };
    }

    /// <summary>How many times as fast the detector of the master's true peak runs.</summary>
    internal const int TruePeakFactor = 4;

    // the level of a frame of a take: its loudest sample, or its true peak
    private static Func<int, double> LevelAt(byte[] mix, bool truePeak)
    {
        FloatTake.FloatView view = new(mix);
        bool stereo = view.Stereo;
        return truePeak
            ? TruePeaks(stereo ? 2 : 1, (c, i) => i >= view.Frames ? 0 : c == 0 ? view.Left(i) : view.Right(i))
            : i => Level(view, stereo, i);
    }

    private static double Level(in FloatTake.FloatView view, bool stereo, int frame) =>
        stereo ? Math.Max(Math.Abs((double)view.Left(frame)), Math.Abs((double)view.Right(frame))) : Math.Abs((double)view.Left(frame));

    /// <summary>
    /// The gain of the limiter for every frame, in order: the minimum over the look-ahead of what each frame needs, then the running mean
    /// (<see cref="LookAheadGain{T}"/>). The level of a frame is read before the frame <c>look</c> earlier is written.
    /// </summary>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a decibel.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="length">The frames.</param>
    /// <param name="levelAt">The loudest channel at a frame, as a magnitude.</param>
    /// <param name="write">Takes each frame with its gain.</param>
    /// <param name="past">Whether <paramref name="levelAt"/> knows the frames after the end too.</param>
    private static void Gains(int ceilingCentiDb, int rate, int length, Func<int, double> levelAt, Action<int, double> write, bool past = false)
    {
        double ceiling = Ceiling(ceilingCentiDb);
        int look = LookFrames(rate);
        int release = ReleaseFrames(rate);
        LookAheadGain<double> gains = new(look);
        double previous = 1;
        for (int i = 0; i < length + look; i++)
        {
            double level = i < length || past ? levelAt(i) : 0;
            double wanted = level > ceiling ? ceiling / level : 1;
            previous = wanted < previous ? wanted : Math.Min(wanted, previous + ((1 - previous) / release));
            double gain = gains.Next(previous);
            if (i >= look) write(i - look, gain);
        }
    }
}
