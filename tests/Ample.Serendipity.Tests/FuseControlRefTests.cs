using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A block whose value is read from a control plays live in Fuse and Pulse only when its twin follows the control's points as an automation (the host works them
/// out as the build does); an instrument or a sum that reads a control plays from its take. A twin that read only the first number of the text stood shut.
/// </summary>
public sealed class FuseControlRefTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Song(string cutoff) => Parser.Parse(Text(cutoff), Spec, new ParseOptions { RequireProjectLine = false });

    private static string Text(string cutoff) =>
        "composition \"t\" { ample 2 tempo 120 master-seed 1 }\n\n"
        + "midi-clip n {\n  length 1 bar\n  notes \"C3 4\"\n}\n"
        + "synth s {\n  wave saw\n  from n.notes -> notes\n}\n"
        + "follow env {\n  attack 1 ms\n  release 30 ms\n  from s.audio -> audio\n}\n"
        + "filter lp {\n  type lowpass\n  slope 24\n  resonance 22 %\n  cutoff " + cutoff + "\n  from s.audio -> audio\n}\n"
        + "master m {\n  from lp.audio -> audio\n}\n";

    [Fact]
    public void A_filter_whose_cutoff_reads_a_control_plays_live_in_fuse_and_pulse()
    {
        AmpleDocument doc = Song("110 Hz + 1100 * env.level");
        Assert.Contains(doc.Blocks.Single(b => b.Name == "lp").ControlRefs, r => r.Block == "env");
        foreach (FusePolicy policy in new[] { FusePolicy.Default, FusePolicy.Default with { Pulse = true } })
        {
            FusePlan plan = FusePlan.For(doc, Spec, "m", policy: policy)!;
            Assert.Contains("lp", plan.Live);
        }
    }

    [Fact]
    public void The_twin_of_a_controlled_filter_reads_the_control_as_an_automation_not_the_first_number()
    {
        BlockNode lp = Song("110 Hz + 1100 * env.level").Blocks.Single(b => b.Name == "lp");
        Func<string, string> reader = FusePlan.ControlReader(ControlLines.Of(lp, Spec), n => lp.Parameters.FirstOrDefault(p => p.Name == n)?.Value ?? string.Empty);
        Assert.Equal("ctl:cutoff", reader("cutoff"));
        Assert.Equal("22 %", reader("resonance"));
    }

    [Fact]
    public void Only_an_effect_that_plays_one_input_follows_controls_live()
    {
        AmpleDocument doc = Song("110 Hz + 1100 * env.level");
        Assert.True(FusePlan.ControlsLive(doc.Blocks.Single(b => b.Name == "lp")));
        Assert.False(FusePlan.ControlsLive(doc.Blocks.Single(b => b.Name == "s")));   // an instrument's twin reads no control points
        Assert.False(FusePlan.ControlsLive(doc.Blocks.Single(b => b.Name == "m")));
    }

    [Fact]
    public void The_same_filter_with_a_plain_cutoff_still_plays_live()
    {
        FusePlan plan = FusePlan.For(Song("700 Hz"), Spec, "m", policy: FusePolicy.Default with { Pulse = true })!;
        Assert.Contains("lp", plan.Live);
    }
    // Pins: the twin maker asked the block for the controls in its values only. A filter whose one control is connected (from env.level -> cutoff) got a twin with the
    // written cutoff when its caller had no analysis of it
    [Fact]
    public void A_block_whose_only_control_is_connected_gets_no_twin_without_its_points()
    {
        Dictionary<string, NormalizeAnalysis> none = [];
        (string, string, bool)[] rows = [("700 Hz", string.Empty, true), ("110 Hz + 1100 * env.level", string.Empty, false), ("700 Hz", "  from env.level -> cutoff\n", false)];
        foreach ((string cutoff, string line, bool twin) in rows)
        {
            string text = Text(cutoff).Replace("  from s.audio -> audio\n}\nmaster", "  from s.audio -> audio\n" + line + "}\nmaster", StringComparison.Ordinal);
            AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
            BlockNode lp = doc.Blocks.Single(b => b.Name == "lp");
            Assert.Equal(line.Length > 0 ? 1 : 0, lp.Froms.Count(f => f.Input == "cutoff"));
            FusePlan plan = FusePlan.For(doc, Spec, "m", policy: FusePolicy.Default with { Pulse = true })!;
            IStreamingEffect? made = FuseChainHost.MakeEffect(Spec, lp, FuseParameters.Of(lp, Spec, AmpleVersions.Of(doc)), 48000, 2, false, FusePlan.TimingOf(doc, 48000), false, plan, none);
            Assert.Equal(twin, made is not null);
        }
    }

    // FusePlanTime asks a block for the controls in its values only. That is all there is as long as no block of these types has a parameter a control can be connected to:
    // when this fails, FusePlanTime.Plays and WhyNot ask ControlLines.Of
    [Fact]
    public void No_block_that_plays_its_sound_in_another_order_has_a_parameter_that_a_control_connects_to()
    {
        Assert.Equal(5, TimeMap.Types.Count);
        Assert.All(TimeMap.Types, type => Assert.DoesNotContain(Spec.Templates[type].ParameterSpecs.Values, p => p.Automatable));
    }
}
