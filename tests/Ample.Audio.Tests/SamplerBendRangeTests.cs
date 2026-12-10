using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>External review 5, finding 7: the bend of a curve and of amp.pitch together stays inside the range the loop length and the stretch cap assume.</summary>
public sealed class SamplerBendRangeTests
{
    private const int N = 4000;

    private static short[] Ramp() => [.. Enumerable.Range(0, N).Select(i => (short)(1000 + ((i % 7) * 100)))];

    private static SamplerVoiceSpec Spec(double amount) => new([], new EnvDef?[8], new LfoSpec?[8], [new ModSlot("constant", "amp.pitch", amount)]);

    private static short[] Bent(SamplerVoiceSpec spec, int curveCents) =>
        SamplerVoice.Shape(Ramp(), spec, 44100, 60, 100, long.MaxValue, 0, 120, 4, curves: new ExpressionCurves(Pitch: [(0, curveCents)]));

    [Fact]
    public void A_bend_far_down_still_plays_the_whole_sample_to_its_end()
    {
        // amp.pitch -48 and the curve -24 semitones: 72 semitones down, a stretch of 64 without a limit; the limit is 36 semitones (8 times)
        short[] down = Bent(Spec(-1), -2400);
        Assert.InRange(down.Length, (8 * N) - 2, (8 * N) + 2);
        Assert.DoesNotContain((short)0, down.Take(down.Length - 2));
    }

    [Fact]
    public void A_bend_far_up_is_limited_to_the_factor_a_held_loop_is_made_longer_by()
    {
        short[] up = Bent(Spec(1), 2400);
        double factor = SamplerVoice.BendFactor(Spec(1), new ExpressionCurves(Pitch: [(0, 2400)]));
        Assert.Equal(4, factor);
        Assert.InRange(up.Length, (N / 4) - 2, (N / 4) + 2);
    }

    [Fact]
    public void A_bent_note_of_a_very_long_sample_is_refused_before_its_array_is_made()
    {
        short[] hour = new short[40_000_000];   // 8 times that is more than the budget
        Assert.Throws<AmpleException>(() => SamplerVoice.Shape(hour, SamplerVoiceSpec.Empty, 44100, 60, 100, long.MaxValue, 0, 120, 4, curves: new ExpressionCurves(Pitch: [(0, 100)])));
    }

    [Fact]
    public void The_frames_of_the_notes_of_a_block_are_reserved_together()
    {
        long used = SamplerVoice.Reserve(0, SamplerVoice.WorstLength(1_000_000, true));
        Assert.Equal(8_000_016, used);
        Assert.Throws<AmpleException>(() => SamplerVoice.Reserve(SamplerVoice.MaxShapedFrames - 10, 11));
        Assert.Equal(SamplerVoice.MaxShapedFrames, SamplerVoice.Reserve(SamplerVoice.MaxShapedFrames - 10, 10));
        Assert.Equal(1_000_000, SamplerVoice.WorstLength(1_000_000, false));
    }
}
