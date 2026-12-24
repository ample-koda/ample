using System.Buffers.Binary;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The float takes read in place and written without arrays in between (plan D step 10): each new path gives exactly the bytes and values of the copy it
/// replaced, for float and 16-bit takes, mono and stereo.
/// </summary>
public sealed class FloatInPlaceTests
{
    private static readonly int[] Lengths = [0, 1, 7, 4410];

    private static float[] Noise(int length, int seed, double scale)
    {
        System.Random random = new(seed);
        float[] x = new float[length];
        for (int i = 0; i < length; i++) x[i] = (float)(((random.NextDouble() * 2) - 1) * scale);
        if (length > 3)
        {
            x[1] = -0f;
            x[2] = 1e-42f;   // a subnormal
            x[3] = -2.5f;    // over full scale
        }

        return x;
    }

    private static IEnumerable<(string Name, byte[] Wav)> Takes(int length)
    {
        float[] l = Noise(length, 1, 1.4), r = Noise(length, 2, 0.7);
        yield return ("float stereo", FloatTake.Encode(l, r, 44100));
        yield return ("float mono", FloatTake.Encode(l, null, 44100));
        short[] sl = [.. l.Select(v => (short)Math.Clamp(v * 30000, short.MinValue, short.MaxValue))];
        short[] sr = [.. r.Select(v => (short)Math.Clamp(v * 30000, short.MinValue, short.MaxValue))];
        yield return ("16-bit stereo", StereoWav.Encode(new StereoBuffer(sl, sr), 44100));
        yield return ("16-bit mono", Wav.Encode(sl, 44100));
    }

    /// <summary>A float take with a chunk before its data chunk, as other encoders write it.</summary>
    private static byte[] WithChunkBeforeData(byte[] canonical)
    {
        byte[] extra = [(byte)'L', (byte)'I', (byte)'S', (byte)'T', 4, 0, 0, 0, 1, 2, 3, 4];
        byte[] wav = [.. canonical[..36], .. extra, .. canonical[36..]];
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        return wav;
    }

    [Fact]
    public void A_view_reads_every_frame_as_decode_does()
    {
        foreach (int length in Lengths)
        {
            foreach ((string name, byte[] wav) in Takes(length).Append(("float with a chunk first", WithChunkBeforeData(FloatTake.Encode(Noise(length, 3, 1), Noise(length, 4, 1), 48000)))))
            {
                (float[] left, float[] right, bool stereo, int rate) = FloatTake.Decode(wav);
                FloatTake.FloatView view = new(wav);
                Assert.True(left.Length == view.Frames, name);
                Assert.True(stereo == view.Stereo && rate == view.SampleRate, name);
                for (int i = 0; i < left.Length; i++)
                {
                    Assert.True(BitConverter.SingleToInt32Bits(left[i]) == BitConverter.SingleToInt32Bits(view.Left(i)), $"{name}: left {i}");
                    Assert.True(BitConverter.SingleToInt32Bits(right[i]) == BitConverter.SingleToInt32Bits(view.Right(i)), $"{name}: right {i}");
                }
            }
        }
    }

    [Fact]
    public void Decode_scaled_is_decode_times_32768_and_encode_scaled_is_encode_of_the_value_over_32768()
    {
        foreach (int length in Lengths)
        {
            foreach ((string name, byte[] wav) in Takes(length))
            {
                (float[] left, float[] right, bool stereo, int rate) = FloatTake.Decode(wav);
                (double[] sl, double[] sr, bool scaledStereo, int scaledRate) = FloatTake.DecodeScaled(wav);
                Assert.True(stereo == scaledStereo && rate == scaledRate, name);
                Assert.Equal(left.Select(v => v * 32768.0), sl);
                Assert.Equal(right.Select(v => v * 32768.0), sr);

                // the effects hand back doubles in this scale; values a little off the float grid and far over full scale round the same way
                double[] dl = [.. sl.Select((v, i) => (v * 1.000000123) + (i % 3))], dr = [.. sr.Select(v => -v * 7.3)];
                float[] Back(double[] x) => [.. x.Select(v => (float)(v / 32768.0))];
                Assert.Equal(FloatTake.Encode(Back(dl), stereo ? Back(dr) : null, rate), FloatTake.EncodeScaled(dl, stereo ? dr : null, rate));
            }
        }
    }

    [Fact]
    public void A_take_written_sample_by_sample_is_the_encoded_take()
    {
        foreach (int length in Lengths)
        {
            float[] l = Noise(length, 5, 1.2), r = Noise(length, 6, 0.3);
            byte[] stereo = FloatTake.Header(length, true, 44100), mono = FloatTake.Header(length, false, 22050);
            for (int i = 0; i < length; i++)
            {
                FloatTake.Write(stereo, i, 0, true, l[i]);
                FloatTake.Write(stereo, i, 1, true, r[i]);
                FloatTake.Write(mono, i, 0, false, l[i]);
            }

            Assert.Equal(FloatTake.Encode(l, r, 44100), stereo);
            Assert.Equal(FloatTake.Encode(l, null, 22050), mono);
        }
    }

    /// <summary>The float limiter as it was written before plan D step 10 (three arrays as long as the song, the take encoded from float arrays).</summary>
    private static byte[] ReferenceRenderFloat(byte[] mix, int ceilingCentiDb)
    {
        (float[] left, float[] right, bool stereo, int rate) = FloatTake.Decode(mix);
        float[][] channels = stereo ? [left, right] : [left];
        double ceiling = FloatMaster.Ceiling(ceilingCentiDb);
        int look = FloatMaster.LookFrames(rate), release = FloatMaster.ReleaseFrames(rate);
        int length = left.Length, total = length + look;
        double[] need = new double[total], floor = new double[total], prefix = new double[total + 1];
        int[] queue = new int[total];
        double previous = 1;
        for (int i = 0; i < total; i++)
        {
            double level = 0;
            if (i < length)
            {
                foreach (float[] channel in channels) level = Math.Max(level, Math.Abs((double)channel[i]));
            }

            double wanted = level > ceiling ? ceiling / level : 1;
            previous = wanted < previous ? wanted : Math.Min(wanted, previous + ((1 - previous) / release));
            need[i] = previous;
        }

        int head = 0, tail = 0;
        for (int i = 0; i < total; i++)
        {
            while (tail > head && need[queue[tail - 1]] >= need[i]) tail--;
            queue[tail++] = i;
            while (queue[head] < i - look) head++;
            floor[i] = need[queue[head]];
        }

        for (int i = 0; i < total; i++) prefix[i + 1] = prefix[i] + floor[i];
        float[][] y = [.. channels.Select(_ => new float[length])];
        for (int k = 0; k < length; k++)
        {
            double gain = (prefix[k + look + 1] - prefix[k + 1]) / look;
            for (int c = 0; c < channels.Length; c++) y[c][k] = (float)(channels[c][k] * gain);
        }

        return FloatTake.Encode(y[0], stereo ? y[1] : null, rate);
    }

    [Fact]
    public void The_float_master_limits_as_it_did_before_and_the_16_bit_master_too()
    {
        foreach (int length in Lengths.Append(44100))
        {
            foreach ((string name, byte[] wav) in Takes(length))
            {
                foreach (int ceiling in new[] { -100, -600, 0 })
                {
                    byte[] expected = ReferenceRenderFloat(wav, ceiling);
                    Assert.True(expected.AsSpan().SequenceEqual(FloatMaster.RenderFloat(wav, ceiling)), $"{name}, {length} frames, ceiling {ceiling}");
                }
            }
        }

        // the 16-bit master of ample 2 shares the gain: its limited samples are those of the float master, rounded with dither
        byte[] loud = FloatTake.Encode(Noise(4410, 9, 1.6), Noise(4410, 10, 1.6), 44100);
        (float[] limited, float[] limitedRight, _, _) = FloatTake.Decode(FloatMaster.RenderFloat(loud, -100));
        (short[] l, short[] r) = FloatTake.DitherPair(limited, limitedRight, 7, 0);
        Assert.Equal(StereoWav.Encode(new StereoBuffer(l, r), 44100), FloatMaster.Render(loud, -100, 7, 0));
    }
}
