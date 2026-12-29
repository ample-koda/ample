using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>A value far outside its range, or "NaN", ends in the cut the check of the song announces and not in a .NET error (security finding 255).</summary>
public sealed class RangeAndNaNValueTests
{
    [Theory]
    [InlineData(-1e20, -60)]
    [InlineData(1e20, 1e20)]
    [InlineData(80, 80)]
    [InlineData(double.NaN, 48)]
    [InlineData(double.PositiveInfinity, 48)]
    [InlineData(30, 30)]
    public void The_most_gain_changes_only_where_the_clamp_would_throw(double written, double expected)
    {
        Assert.Equal(expected, NormalizeRenderer.MaxGainOf(written));
    }

    [Fact]
    public void A_gain_with_a_most_far_below_the_range_does_not_throw()
    {
        (double db, _) = NormalizeRenderer.GainDb(1000, () => -30, "loudness", -1, -18, -1e20, peakStops: true, SampleMath.Precise);
        Assert.InRange(db, -60, 60);
    }

    [Fact]
    public void A_most_gain_of_80_still_gives_80_dB_for_a_very_soft_input()
    {
        // 80 dB is more than the check of the song names as its range, and older songs play with it: the sound must not change
        (double db, _) = NormalizeRenderer.GainDb(1, () => null, "peak", -1, -18, 80, peakStops: true, SampleMath.Precise);
        Assert.Equal(80, db, 6);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void Text_that_is_no_finite_number_gives_the_fallback(string text)
    {
        Assert.Equal(9.6, MdaPianoRenderer.Number(text, 9.6));
        Assert.Equal(9.6, ExtraEffect.NumberOf(text, 9.6));
        Assert.True(double.IsFinite(MdaLoudnessRenderer.KnobOf(double.NaN)));
    }
}
