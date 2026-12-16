using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The instruments with a float output stage in ample 3 (plan/float-ample4 step 7): no clip at full scale, and the 16-bit output of old songs unchanged.</summary>
public sealed class FloatInstrumentTests
{
    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(65536.0, 0.5)]
    [InlineData(-98304.0, 1.0)]
    public void The_float_stage_is_the_sample_times_the_gain_over_32768(double x, double gain) =>
        Assert.Equal((float)(x * gain / 32768.0), InstrumentFloat.Sample(x, gain));

    [Fact]
    public void The_stage_keeps_a_value_the_16_bit_stage_would_clip()
    {
        IReadOnlyList<RenderOutput> output = InstrumentFloat.Out([70000f], null, 1.0, 8000);
        float[] left = FloatTake.Decode(output.Single().Data).Left;
        Assert.True(left[0] > 2.1f);
    }

    [Theory]
    [InlineData("synth", false, true)]
    [InlineData("mda-piano", false, true)]
    [InlineData("modal", false, true)]
    [InlineData("gm", false, true)]   // gm has its own float path (TakePrecision.FloatNative)
    public void An_instrument_makes_a_float_take_in_ample_3_by_its_table_entry(string type, bool sections, bool expected) =>
        Assert.Equal(expected, FloatTake.Makes(type, sections, FloatMode.All));

    [Theory]
    [InlineData("macro")]
    [InlineData("region-merge")]
    public void The_macro_and_the_region_merge_make_float_takes_in_ample_3_and_16_bit_ones_before(string type)
    {
        Assert.True(FloatTake.Makes(type, false, FloatMode.All));
        Assert.False(FloatTake.Makes(type, false, FloatMode.None));
        Assert.False(FloatTake.Makes(type, false, FloatMode.Legacy));
    }

    [Fact]
    public void The_macro_float_stage_keeps_a_sample_the_16_bit_stage_clips_and_is_the_instrument_stage()
    {
        float x = 0.75f;
        double gain = 4 * 32768.0;   // +12 dB over full scale
        Assert.Equal((float)(x * gain / 32768.0), MacroRenderer.FloatSample(x, gain));
        Assert.True(MacroRenderer.FloatSample(x, gain) > 2.9f);
        Assert.Equal(InstrumentFloat.Sample(x, gain), MacroRenderer.FloatSample(x, gain));
    }
}
