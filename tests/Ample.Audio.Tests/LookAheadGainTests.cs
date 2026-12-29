using System.Numerics;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The look-ahead limiters keep rings of the look-ahead (MEM-3): each gain is the number the arrays as long as the song gave, to the last bit, and a master
/// allocates its take and no copy of the song.
/// </summary>
public sealed class LookAheadGainTests
{
    // the gains as they were made before MEM-3: the minimum of every frame, the running sums, and then the means, in arrays of length + look
    private static T[] Reference<T>(T[] need, int length, int look)
        where T : struct, INumber<T>
    {
        int total = length + look;
        T[] floor = new T[total], prefix = new T[total + 1], gain = new T[length];
        int[] queue = new int[total];
        int head = 0, tail = 0;
        for (int i = 0; i < total; i++)
        {
            while (tail > head && need[queue[tail - 1]] >= need[i]) tail--;
            queue[tail++] = i;
            while (queue[head] < i - look) head++;
            floor[i] = need[queue[head]];
        }

        for (int i = 0; i < total; i++) prefix[i + 1] = prefix[i] + floor[i];
        for (int k = 0; k < length; k++) gain[k] = (prefix[k + look + 1] - prefix[k + 1]) / T.CreateChecked(look);
        return gain;
    }

    private static T[] Rings<T>(T[] need, int length, int look)
        where T : struct, INumber<T>
    {
        LookAheadGain<T> gains = new(look);
        T[] gain = new T[length];
        for (int i = 0; i < length + look; i++)
        {
            T next = gains.Next(need[i]);
            if (i >= look) gain[i - look] = next;
        }

        return gain;
    }

    // what frames need: flat, falling, rising, equal values in a row and noise, so the queue is empty, full and wraps
    private static double[] Needs(int total, int shape)
    {
        System.Random random = new(shape + 1);
        double[] need = new double[total];
        for (int i = 0; i < total; i++)
        {
            need[i] = shape switch
            {
                0 => 1,
                1 => 1.0 / (1 + (i % 700)),
                2 => (1 + (i % 700)) / 701.0,
                3 => (i / 5 % 3) switch { 0 => 0.25, 1 => 0.7, _ => 1.0 / 3 },
                _ => random.NextDouble(),
            };
        }

        return need;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(221)]
    [InlineData(882)]
    public void A_gain_is_the_one_of_the_whole_song_arrays(int look)
    {
        foreach (int length in new[] { 0, 1, 2, look - 1, look, look + 1, look + 2, (3 * look) + 1, 5003 })
        {
            for (int shape = 0; shape < 5; shape++)
            {
                double[] need = Needs(length + look, shape);
                long[] q15 = [.. need.Select(v => (long)(v * 32768))];
                Assert.True(Reference(need, length, look).AsSpan().SequenceEqual(Rings(need, length, look)), $"double: look {look}, {length} frames, shape {shape}");
                Assert.True(Reference(q15, length, look).AsSpan().SequenceEqual(Rings(q15, length, look)), $"long: look {look}, {length} frames, shape {shape}");
            }
        }
    }

    [Theory]
    [InlineData("ample 1", true)]
    [InlineData("ample 1", false)]
    [InlineData("ample 2", true)]
    [InlineData("ample 2", false)]
    [InlineData("ample 4", true)]
    [InlineData("ample 4", false)]
    public void A_master_allocates_its_take_and_no_copy_of_the_song(string version, bool stereo)
    {
        const int Frames = 1_000_000;
        float[] x = new float[Frames];
        for (int i = 0; i < Frames; i++) x[i] = (i % 200 / 100f) - 1;
        short[] whole = [.. x.Select(v => (short)(v * 32000))];
        byte[] mix = version != "ample 1" ? FloatTake.Encode(x, stereo ? x : null, 44100)
            : stereo ? StereoWav.Encode(new StereoBuffer(whole, whole), 44100) : Wav.Encode(whole, 44100);
        byte[] Master() => version switch
        {
            "ample 1" => AudioEffects.LimitAudio(mix, -600),
            "ample 2" => FloatMaster.Render(mix, -600, 7, 0),
            _ => FloatMaster.RenderFloat(mix, -600),
        };
        Master();
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] take = Master();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // before MEM-3: 20 bytes a frame of needs, minimums, sums and queue in ample 2 and 4, and the decoded copies on top of that
        Assert.True(allocated < take.Length + 100_000, $"{allocated} bytes allocated for a take of {take.Length}");
    }
}
