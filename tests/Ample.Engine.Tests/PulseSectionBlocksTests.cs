using Ample.Audio.Streaming;
using Ample.Engine.Pulse;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Review 5, finding 2: a block with sections (2.0) is classified the same way by Build, Fuse and Pulse (twin or take, with the same reason).</summary>
public sealed class PulseSectionBlocksTests
{
    private static BlockNode Block(string type, bool section)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        if (section) block.Sections.Add(new SectionNode { Kind = "osc", Label = "1", Path = "osc1" });
        return block;
    }

    // plan instrument-depth ID15: the sampler 2.0 has a live twin (the choke input still plays the take: SamplerTwoTwinTests)
    [Fact]
    public void A_sampler_with_sections_has_a_twin()
    {
        Assert.Null(StreamingInstruments.TakeReason(Block("sampler", true), null));
        Assert.Null(StreamingInstruments.TakeReason(Block("sampler", false), null));
    }

    // plan instrument-depth ID15: the synth 2.0 has a live twin, except with the follow source (the key input); the exact segments still play its take
    [Fact]
    public void A_synth_with_sections_has_a_twin_unless_it_follows_the_key_and_its_segments_play_the_take()
    {
        BlockNode plain = Block("synth", true), follows = Block("synth", true);
        SectionNode mod = new() { Kind = "mod", Label = "1", Path = "mod1" };
        mod.Parameters.Add(new Parameter("from", "follow", 1));
        follows.Sections.Add(mod);
        Assert.Null(StreamingInstruments.TakeReason(plain, null));
        Assert.Contains("follow", StreamingInstruments.TakeReason(follows, null), StringComparison.Ordinal);
        Assert.NotNull(Ample.Engine.Segments.SegmentPlanner.TakeReason(plain, null));
    }

    // plan instrument-depth ID12/ID15: every effect with sections has a live twin in Pulse
    [Theory]
    [InlineData("delay")]
    [InlineData("reverb")]
    [InlineData("peq")]
    [InlineData("eq")]
    [InlineData("compressor")]
    [InlineData("gate")]
    [InlineData("limiter")]
    [InlineData("chorus")]
    [InlineData("width")]
    public void An_effect_with_sections_has_a_twin_in_Pulse(string type)
    {
        StreamingBlockFacts facts = new();
        TemplateSpec template = EngineRig.Spec.Templates[type];
        TwinFact? twin = facts.TwinOf(Block(type, true), template);
        Assert.True(twin!.Exists, twin.Why);
        Assert.Null(StreamingEffects.SectionReason(type));
    }
}
