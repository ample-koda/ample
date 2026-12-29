using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>What the segments know of a plugin block: its key is not a second sound input, and it plays its take where a plugin cannot play.</summary>
public sealed class PluginBlockSegmentTests
{
    private static BlockNode Block(string text, string name) => Parser.Parse(text, EngineRig.Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(b => b.Name == name);

    [Fact]
    public void The_key_of_a_plugin_effect_is_its_key_and_its_sound_input_is_the_other_one()
    {
        BlockNode block = Block("synth a {\n}\n\nsynth b {\n}\n\nplugin-effect fx {\n  plugin \"x.y\"\n  from b.audio -> key\n  from a.audio -> audio\n}\n", "fx");
        Assert.Equal("b", SegmentPlanner.KeyOf(block)?.Block);
        Assert.Equal("a", SegmentPlanner.Input(block).Block);
    }

    // a type that gets a key and is not in these lists plays its take, and nobody is told: the templates say which types have one
    [Fact]
    public void Every_block_whose_template_has_a_key_is_known_to_the_live_chain_and_to_the_segments()
    {
        string[] keyed = [.. EngineRig.Spec.Templates.Where(t => t.Value.Category == "Effects" && t.Value.Inputs.Any(p => p.Pulse?.Role == "key")).Select(t => t.Key).Order(StringComparer.Ordinal)];
        Assert.Contains("plugin-effect", keyed);
        foreach (string type in keyed)
        {
            string input = EngineRig.Spec.Templates[type].Inputs.Single(p => p.Pulse?.Role == "key").Name;
            Assert.True(StreamingEffects.SecondInput(type) == input, $"{type}: the live chain does not know its {input}");
            if (type == "vocoder") continue;   // the segments read its modulator on a way of its own (SegmentPlanner.Vocoder.cs)
            BlockNode block = new() { Type = type, Name = "x" };
            block.Froms.Add(new FromLine("k", "audio", input, 1, "k", "audio", input));
            Assert.True(SegmentPlanner.KeyOf(block)?.Block == "k", $"{type}: the segments do not know its {input}");
        }
    }

    [Theory]
    [InlineData("plugin-effect")]
    [InlineData("plugin-instrument")]
    public void A_plugin_plays_its_take_in_exact(string type)
    {
        Assert.NotNull(SegmentPlanner.PluginTakeReason(new BlockNode { Type = type, Name = "p" }, exact: true));
        Assert.Null(SegmentPlanner.PluginTakeReason(new BlockNode { Type = "reverb", Name = "p" }, exact: true));
    }
}
