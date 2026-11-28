using Ample.Engine.Engine;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>BL5 c: why a block renders again.</summary>
public sealed class RenderWhyTests
{
    private static PlanRecord Plan(string source = "s1", string input = "take1", ulong seed = 7, string version = "1", string settings = "{\"gain\":1,\"pan\":0}", string intent = "bake") =>
        new(
            Guid.Empty, "block:b", "b", source,
            [new PlanInput("take", input, "lead:audio"), new PlanInput("midi-events", "sha256:a", "modules/x.module")],
            [new PlanSeed("seed", seed)], 1, "synth", version, "{}", settings, intent, null);

    [Fact]
    public void No_earlier_take_is_a_first_render() => Assert.Equal("first render of this block", RenderWhy.Explain(Plan(), null));

    [Fact]
    public void The_text_an_input_a_seed_the_renderer_a_setting_and_the_intent_are_named()
    {
        Assert.Equal("its text changed", RenderWhy.Explain(Plan(source: "s2"), Plan()));
        Assert.Equal("input lead:audio was rendered again", RenderWhy.Explain(Plan(input: "take2"), Plan()));
        Assert.Equal("a seed changed", RenderWhy.Explain(Plan(seed: 8), Plan()));
        Assert.Equal("the renderer changed (synth 1 to synth 2)", RenderWhy.Explain(Plan(version: "2"), Plan()));
        Assert.Equal("settings changed: gain", RenderWhy.Explain(Plan(settings: "{\"gain\":2,\"pan\":0}"), Plan()));
        Assert.Equal("the intent is preview (it was bake)", RenderWhy.Explain(Plan(intent: "preview"), Plan()));
    }

    [Fact]
    public void A_pinned_file_that_changed_is_named_by_its_path()
    {
        PlanRecord changed = Plan() with { Inputs = [new PlanInput("take", "take1", "lead:audio"), new PlanInput("midi-events", "sha256:b", "modules/x.module")] };
        Assert.Equal("modules/x.module changed", RenderWhy.Explain(changed, Plan()));
    }

    [Fact]
    public void The_same_plan_says_the_earlier_take_is_gone() => Assert.Contains("gone", RenderWhy.Explain(Plan(), Plan()), StringComparison.Ordinal);

    [Fact]
    public void Two_inputs_with_the_same_name_are_both_compared()
    {
        PlanRecord before = Plan() with { Inputs = [new PlanInput("take", "take1", "lead:audio"), new PlanInput("take", "take2", "lead:audio")] };
        PlanRecord after = Plan() with { Inputs = [new PlanInput("take", "take9", "lead:audio"), new PlanInput("take", "take2", "lead:audio")] };
        Assert.Equal("input lead:audio was rendered again", RenderWhy.Explain(after, before));
    }

    [Fact]
    public void Settings_with_a_name_written_twice_are_read_as_json_reads_them_the_last_one_counts()
    {
        Assert.Equal("settings changed: gain", RenderWhy.Explain(Plan(settings: "{\"gain\":1,\"gain\":2}"), Plan(settings: "{\"gain\":1}")));
        // the text differs (so the block renders again) while every value is the same: said as a change of the settings, not as a lost take
        Assert.Equal("its settings changed", RenderWhy.Explain(Plan(settings: "{\"gain\":9,\"gain\":1}"), Plan(settings: "{\"gain\":1}")));
    }
}
