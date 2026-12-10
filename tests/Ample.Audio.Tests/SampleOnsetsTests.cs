using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The transients of <c>slices { mode transients }</c> (twin: web/lib/test/sample-onsets.test.mjs, the same sound and the same starts).
/// </summary>
public sealed class SampleOnsetsTests
{
    // 8000 Hz, one second: square bursts that fall to silence in 800 samples at 1000 (loud), 2600, 2800 (on the tail of 2600), and a steady tone
    // from 4800 with a burst of the same level on it at 5600 (the energy rises about 3.8 times there)
    internal static short[] Sound()
    {
        int[] x = new int[8000];
        static int Sq(int i) => ((i >> 2) & 1) == 1 ? 1 : -1;
        void Burst(int at, int level)
        {
            for (int t = 0; t < 800 && at + t < x.Length; t++) x[at + t] += Sq(t) * level * (800 - t) / 800;
        }

        for (int i = 4800; i < x.Length; i++) x[i] = Sq(i) * 1000;
        Burst(1000, 8000);
        Burst(2600, 4000);
        Burst(2800, 6000);
        Burst(5600, 1000);
        return [.. x.Select(v => (short)v)];
    }

    [Fact]
    public void Each_hit_after_silence_starts_a_part_and_a_hit_on_a_tone_only_when_the_sensitivity_allows_its_rise()
    {
        Assert.Equal([1000, 2600, 4800, 5600], SampleOnsets.Find(Sound(), 8000, 50, 400, 36));
        Assert.Equal([1000, 2600, 4800], SampleOnsets.Find(Sound(), 8000, 0, 400, 36));
    }

    [Fact]
    public void The_gap_keeps_two_starts_apart_and_a_smaller_gap_lets_the_hit_on_the_tail_through()
    {
        Assert.Equal([1000, 2600, 2800, 4800, 5600], SampleOnsets.Find(Sound(), 8000, 50, 80, 36));
    }

    [Fact]
    public void Count_keeps_the_strongest_rises_and_a_start_closer_to_0_than_the_gap_is_no_start()
    {
        Assert.Equal([1000, 2600], SampleOnsets.Find(Sound(), 8000, 50, 400, 3));
        Assert.Equal([2600, 4800], SampleOnsets.Find(Sound(), 8000, 50, 1200, 36));
        Assert.Empty(SampleOnsets.Find(new short[100], 8000, 50, 400, 36));
    }

    [Fact]
    public void A_steady_low_saw_with_a_cycle_of_13_ms_has_no_hits()
    {
        short[] saw = [.. Enumerable.Range(0, 8000).Select(i => (short)(((i * 37 % 4000) - 2000) * 8))];
        Assert.Empty(SampleOnsets.Find(saw, 8000, 50, 80, 36));
    }
}
