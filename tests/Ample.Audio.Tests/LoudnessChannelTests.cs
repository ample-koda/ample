using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>A loudness measurement reads its channels at the same index: none, or channels of different lengths, are refused with a clear message.</summary>
public sealed class LoudnessChannelTests
{
    [Fact]
    public void No_channel_or_channels_of_different_lengths_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Loudness.IntegratedLufs(Array.Empty<short[]>(), 48000, SampleMath.Legacy));
        Assert.Throws<ArgumentException>(() => Loudness.IntegratedLufsOfWeighted([new double[48000], new double[100]], 48000, SampleMath.Legacy));
        Assert.Throws<ArgumentException>(() => Loudness.ShortTermMaxLufsOfWeighted([new double[200000], new double[10]], 48000));
        Assert.Null(Loudness.IntegratedLufs([new short[48000], new short[48000]], 48000, SampleMath.Legacy));   // silence, equally long: measured (nothing to report)
    }
}
