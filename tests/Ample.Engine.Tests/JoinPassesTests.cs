using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>SampledInstruments.JoinPasses (plan/float-ample4): two float passes join as floats, two 16-bit passes as before.</summary>
public sealed class JoinPassesTests
{
    private const int Rate = 8000;

    [Fact]
    public void Two_float_passes_join_unrounded()
    {
        float[] left = [1e-6f, 2e-6f, 1.7f], right = [3e-6f, -4e-6f, -1.9f];
        byte[] joined = SampledInstruments.JoinPasses(FloatTake.Encode(left, null, Rate), FloatTake.Encode(right, null, Rate));
        Assert.True(FloatTake.Is(joined));
        (float[] l, float[] r, bool stereo, _) = FloatTake.Decode(joined);
        Assert.True(stereo);
        Assert.Equal(left, l);
        Assert.Equal(right, r);
    }

    [Fact]
    public void Two_16_bit_passes_join_as_before()
    {
        byte[] joined = SampledInstruments.JoinPasses(Wav.Encode([1, 2, 3], Rate), Wav.Encode([4, 5, 6], Rate));
        Assert.False(FloatTake.Is(joined));
        (StereoBuffer both, _) = ChannelAudio.Decode(joined);
        Assert.Equal(new short[] { 1, 2, 3 }, both.Left);
        Assert.Equal(new short[] { 4, 5, 6 }, both.Right);
    }
}
