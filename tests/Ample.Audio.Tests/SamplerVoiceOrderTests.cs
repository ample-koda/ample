using Ample.Audio.Engine;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>
/// The order of the stages of a sampler 2.0 note (owner decision): the waveshaper first, then the SFZ amplitude move, then amp.level. A constant full-scale
/// sample through a hard clip with 12 dB drive is 1.0; halving after the clip gives 16384, halving before it would clip again to full scale (32767).
/// </summary>
public sealed class SamplerVoiceOrderTests
{
    private const double HalfAsLevel = -6.020599913279624 / 48;   // amp.level spans 48 dB: -6.02 dB is a gain of 0.5

    private static readonly ShaperSpec HardClip = new("hard", 12, 0, 100, true, 16, 1, 256, "draft");

    private static short[] Full(int n) => [.. Enumerable.Repeat((short)32767, n)];

    private static SamplerVoiceSpec Spec(ModSlot slot, ShaperSpec? shaper) => new([], new EnvDef?[8], new LfoSpec?[8], [slot], Shaper: shaper);

    private static short[] Shape(SamplerVoiceSpec spec) => SamplerVoice.Shape(Full(4000), spec, 8000, 60, 100, long.MaxValue, 0, 120, 4);

    [Fact]
    public void The_shaper_runs_before_amp_level()
    {
        short[] shaped = Shape(Spec(new ModSlot("constant", "amp.level", HalfAsLevel), HardClip));
        Assert.InRange(shaped[2000], 16383, 16385);
    }

    [Fact]
    public void The_shaper_runs_before_the_sfz_amplitude_move()
    {
        short[] shaped = Shape(Spec(new ModSlot("constant", "sfz.amp.amplitude", -0.5), HardClip));
        Assert.InRange(shaped[2000], 16383, 16385);
    }

    [Fact]
    public void An_sfz_region_with_its_own_sound_keeps_the_shaper_of_the_block()
    {
        SamplerVoiceSpec block = Spec(new ModSlot("constant", "amp.level", 0), HardClip);
        SamplerVoiceSpec region = Spec(new ModSlot("constant", "sfz.amp.amplitude", -0.5), null);
        SamplerVoiceSpec? played = SamplerVoice.Of(region, block);
        Assert.Same(HardClip, played!.Shaper);
        Assert.Equal(region.Mods, played.Mods);
        Assert.Same(block, SamplerVoice.Of(null, block));
        Assert.Same(region, SamplerVoice.Of(region, null));
        Assert.InRange(Shape(played)[2000], 16383, 16385);
    }
}
