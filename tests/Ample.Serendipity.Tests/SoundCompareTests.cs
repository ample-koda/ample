using Ample.Testing;

namespace Ample.Serendipity.Tests;

/// <summary>The comparison of the tests that hold what plays against the build: a sample that is no number never passes.</summary>
public sealed class SoundCompareTests
{
    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void A_sample_that_is_no_number_is_a_difference_on_both_sides(float bad)
    {
        float[] good = [0.5f, 0.25f, 0.5f], wrong = [0.5f, bad, 0.5f];
        Assert.Equal(1, SoundCompare.FirstDifference(good, wrong, 1000));
        Assert.Equal(1, SoundCompare.FirstDifference(wrong, good, 1000));
        Assert.Equal(1, SoundCompare.FirstDifference(wrong, wrong, float.PositiveInfinity));
        Assert.False(SoundCompare.IsHeard(wrong, 0.01f));
    }

    [Fact]
    public void The_same_sound_is_the_same_and_another_one_is_not()
    {
        float[] sound = [0f, 0.5f, -0.5f];
        Assert.True(SoundCompare.Same(sound, [0f, 0.5001f, -0.5f], 0.0002f));
        Assert.Equal(2, SoundCompare.FirstDifference(sound, [0f, 0.5f, -0.4f], 0.0002f));
        Assert.True(SoundCompare.IsHeard(sound, 0.4f));
        Assert.False(SoundCompare.IsHeard(sound, 0.6f));
        Assert.Throws<ArgumentException>(() => SoundCompare.Same(sound, [0f], 1));
    }
}
