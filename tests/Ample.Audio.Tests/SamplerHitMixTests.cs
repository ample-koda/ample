using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>A sampler note added a stretch at a time, with vector instructions, gives the sums that one step and clip per sample gives.</summary>
public sealed class SamplerHitMixTests
{
    [Theory]
    [InlineData(0L, false)]
    [InlineData(1L, false)]
    [InlineData(32767L, true)]
    [InlineData(65535L, false)]
    [InlineData(65535L, true)]
    [InlineData(65536L, false)]
    [InlineData(260000L, true)]
    public void A_stretch_is_the_same_as_sample_by_sample_at_the_extremes(long gain, bool hold)
    {
        const int Length = 5000;
        short[] file = [.. Enumerable.Range(0, Length).Select(i => (i % 5) switch { 0 => short.MinValue, 1 => short.MaxValue, 2 => (short)-1, 3 => (short)(i * 7919), _ => (short)1 })];
        SamplerHit stepped = new(0, file, Length, gain, hold, 700, 60), stretched = new(0, file, Length, gain, hold, 700, 60);
        int[] sizes = [1, 3, 15, 16, 17, 31, 33, 512];
        for (int at = 0, i = 0; at < Length; i++)
        {
            int count = Math.Min(sizes[i % sizes.Length], Length - at);
            // what other hits left in the sum, both ends of the range included
            int[] expected = [.. Enumerable.Range(at, count).Select(f => (f % 3) switch { 0 => (int)short.MaxValue, 1 => short.MinValue, _ => f % 1000 })];
            int[] actual = [.. expected];
            for (int f = 0; f < count; f++) expected[f] = FixedAudio.Clip((long)expected[f] + stepped.Step());
            stretched.AddTo(actual);
            Assert.Equal(expected, actual);
            Assert.Equal(stepped.Steps, stretched.Steps);
            at += count;
        }
    }
}
