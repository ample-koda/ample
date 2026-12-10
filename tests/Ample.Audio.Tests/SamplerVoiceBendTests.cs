using Ample.Audio.Engine;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>
/// A bend moves the read position of the sample, not the end of the note: bent up the note ends earlier and plays its whole sample, bent down it lasts longer with its whole tail
/// (it is never cut), and an unbent note keeps its length.
/// </summary>
public sealed class SamplerVoiceBendTests
{
    private const int N = 4000;

    // never silent: a hole in the output shows
    private static short[] Ramp() => [.. Enumerable.Range(0, N).Select(i => (short)(1000 + ((i % 7) * 100)))];

    private static short[] Bent(int cents, SamplerVoiceSpec? spec = null) =>
        SamplerVoice.Shape(Ramp(), spec ?? SamplerVoiceSpec.Empty, 44100, 60, 100, long.MaxValue, 0, 120, 4, curves: new ExpressionCurves(Pitch: [(0, cents)]));

    [Fact]
    public void A_bend_up_plays_the_whole_sample_in_less_time_without_a_silent_half()
    {
        short[] up = Bent(1200);
        Assert.InRange(up.Length, N / 2 - 2, (N / 2) + 2);
        Assert.DoesNotContain((short)0, up);
    }

    [Fact]
    public void A_bend_down_plays_the_whole_sample_longer_with_its_tail()
    {
        short[] down = Bent(-1200);
        Assert.InRange(down.Length, (2 * N) - 2, (2 * N) + 2);
        Assert.DoesNotContain((short)0, down);
    }

    [Fact]
    public void A_note_without_a_bend_keeps_its_length()
    {
        Assert.Equal(N, Bent(0).Length);
        Assert.Equal(N, SamplerVoice.Shape(Ramp(), SamplerVoiceSpec.Empty, 44100, 60, 100, long.MaxValue, 0, 120, 4).Length);
    }

    [Fact]
    public void The_factor_a_held_loop_is_made_longer_by()
    {
        Assert.Equal(1, SamplerVoice.BendFactor(null, null));
        Assert.Equal(2, SamplerVoice.BendFactor(SamplerVoiceSpec.Empty, new ExpressionCurves(Pitch: [(0, 1200)])));
        Assert.Equal(1, SamplerVoice.BendFactor(SamplerVoiceSpec.Empty, new ExpressionCurves(Pitch: [(0, -1200)])));
        Assert.Equal(4, SamplerVoice.BendFactor(new SamplerVoiceSpec([], new EnvDef?[8], new LfoSpec?[8], [new ModSlot("constant", "amp.pitch", 1)]), null));
    }
}
