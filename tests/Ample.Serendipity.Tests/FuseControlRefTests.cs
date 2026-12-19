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

    private static AmpleDocument Song(string cutoff) => Parser.Parse(
        "composition \"t\" { ample 2 tempo 120 master-seed 1 }\n\n"
        + "midi-clip n {\n  length 1 bar\n  notes \"C3 4\"\n}\n"
        + "synth s {\n  wave saw\n  from n.notes -> notes\n}\n"
        + "follow env {\n  attack 1 ms\n  release 30 ms\n  from s.audio -> audio\n}\n"
        + "filter lp {\n  type lowpass\n  slope 24\n  resonance 22 %\n  cutoff " + cutoff + "\n  from s.audio -> audio\n}\n"
        + "master m {\n  from lp.audio -> audio\n}\n",
        Spec,
        new ParseOptions { RequireProjectLine = false });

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
        Func<string, string> reader = FusePlan.ControlReader(lp, n => lp.Parameters.FirstOrDefault(p => p.Name == n)?.Value ?? string.Empty);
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
}
