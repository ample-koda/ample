using System.IO;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The look-ahead budget over the whole live tree (plan/pulse W4, W6, W8; review R3 and R5): the look-ahead of a graph is its longest path, the block
/// nearest the source on the worst path steps down (a cheaper approximation, else its take) while the other paths stay live, a device that alone takes the
/// limit is said, and an edit after a cut is compared with the plan that plays. Pure: real songs, planned, nothing is built.
/// </summary>
public sealed class FuseGraphBudgetTests
{
    private const int Rate = 48000;
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();

    private const string Head = """
        composition "budget" { ample 1  tempo 120  master-seed 7 }

        midi-clip a at 1 for 2 {
          notes 1:0:1:60:100 2:0:1:64:100
        }

        synth one {
          from a.notes -> notes
        }

        synth two {
          from a.notes -> notes
        }

        synth three {
          from a.notes -> notes
        }

        """;

    // a 20 ms limiter in a mixer input of a mixer input, a 5 ms one beside it, a plain synth in the other top input
    private const string Nested = Head + """
        limiter wall {
          lookahead 20
          from one.audio -> audio
        }

        eq tone {
          low 2
          from wall.audio -> audio
        }

        limiter soft {
          lookahead 5
          from two.audio -> audio
        }

        bus inner {
          from tone.audio -> audio1
          from soft.audio -> audio2
        }

        bus top {
          from inner.audio -> audio1
          from three.audio -> audio2
        }

        eq final {
          low 1
          from top.audio -> audio
        }
        """;

    [Fact]
    public void A_nested_mixer_branch_over_the_budget_is_cut_there_and_the_other_branches_stay_live()
    {
        // R3 acceptance: 20 ms of look-ahead two mixers down, 10 ms of budget, approximations off for the limiter: it goes to its take, nothing else does
        AmpleDocument doc = Parse(Nested);
        FuseFit fit = Plan(doc, "final", new FuseSettings { MaxLatencyMs = 10, ExactBlocks = ["wall"] });
        FusePlan inner = fit.Plan.Inputs!["in1"];
        Assert.Equal("wall", inner.Inputs!["in1"].Source);
        Assert.Equal(["tone"], inner.Inputs["in1"].Live);
        Assert.Equal(["soft"], inner.Inputs["in2"].Live);
        Assert.Equal(["final"], fit.Plan.Live);
        Assert.Equal("top", fit.Plan.Source);
        Assert.Equal(5 * Rate / 1000, fit.Frames);   // what is left: the 5 ms limiter
        string reason = Assert.Single(fit.Reasons);
        Assert.StartsWith("wall and the blocks before it play from their take: the live tree needs 20 ms", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_limiter_over_the_budget_steps_to_a_short_look_ahead_before_it_goes_to_its_take()
    {
        // W4: with approximations allowed the same limiter stays live with a 1 ms look-ahead, shown as an approximation, and its twin is made with it
        AmpleDocument doc = Parse(Nested);
        FuseFit fit = Plan(doc, "final", new FuseSettings { MaxLatencyMs = 10 });
        FusePlan branch = fit.Plan.Inputs!["in1"].Inputs!["in1"];
        Assert.Equal(["wall", "tone"], branch.Live);
        Assert.Equal(("lookahead", "1"), branch.Stepped!["wall"]);
        Assert.Contains("wall", fit.Plan.AllApproximate());
        Assert.DoesNotContain("soft", fit.Plan.AllApproximate());
        Assert.Equal(5 * Rate / 1000, fit.Frames);
        BlockNode wall = doc.Blocks.First(b => b.Name == "wall");
        IStreamingEffect effect = FuseChainHost.MakeEffect(
            wall, FuseParameters.Of(wall, Spec), Rate, 2, false, FusePlan.TimingOf(doc, Rate), false, branch, new Dictionary<string, NormalizeAnalysis>())!;
        Assert.Equal(Rate / 1000, effect.LatencyFrames);
    }

    [Fact]
    public void Of_parallel_branches_the_slowest_steps_down_first_and_the_faster_stays_live_while_it_fits()
    {
        string song = Head + """
            limiter slow {
              lookahead 15
              from one.audio -> audio
            }

            limiter quick {
              lookahead 12
              from two.audio -> audio
            }

            bus sum {
              from slow.audio -> audio1
              from quick.audio -> audio2
            }
            """;
        AmpleDocument doc = Parse(song);
        FuseSettings exact = new() { MaxLatencyMs = 13, Approximations = false };
        FuseFit one = Plan(doc, "sum", exact);
        Assert.Empty(one.Plan.Inputs!["in1"].Live);
        Assert.Equal(["quick"], one.Plan.Inputs["in2"].Live);
        Assert.Equal(12 * Rate / 1000, one.Frames);

        exact.MaxLatencyMs = 10;   // now both are over: the slow one first, then the other
        FuseFit both = Plan(doc, "sum", exact);
        Assert.Empty(both.Plan.Inputs!["in1"].Live);
        Assert.Empty(both.Plan.Inputs["in2"].Live);
        Assert.Equal(2, both.Reasons.Count);
        Assert.StartsWith("slow ", both.Reasons[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_key_branch_over_the_budget_is_cut_in_the_key_and_the_keyed_chain_stays_live()
    {
        string song = Head + """
            limiter keywall {
              lookahead 20
              from three.audio -> audio
            }

            compressor duck {
              threshold -30
              ratio 4
              from one.audio -> audio
              from keywall.audio -> key
            }

            eq after {
              low 2
              from duck.audio -> audio
            }
            """;
        AmpleDocument doc = Parse(song);
        FusePlan planned = FusePlan.For(doc, Spec, "after", rate: Rate)!;
        Assert.Equal(["keywall"], planned.Keys!["duck"].Live);
        FuseFit fit = Plan(doc, "after", new FuseSettings { MaxLatencyMs = 10, Approximations = false });
        Assert.Equal(["duck", "after"], fit.Plan.Live);
        Assert.Equal("keywall", fit.Plan.Keys!["duck"].Source);
        Assert.Empty(fit.Plan.Keys["duck"].Live);
        Assert.Equal(0, fit.Frames);
    }

    [Fact]
    public void A_device_that_alone_takes_the_limit_is_said_and_nothing_with_a_look_ahead_plays_live()
    {
        // R3: 25 ms of the device against a limit of 20 ms
        Assert.Equal((480L, (string?)null), FuseBudget.Limit(20, 10, Rate));
        (long frames, string? over) = FuseBudget.Limit(20, 25, Rate);
        Assert.Equal(0, frames);
        Assert.Equal("the device alone has 25 ms of latency, the whole 20 ms limit of the Fuse settings", over);
        AmpleDocument doc = Parse(Nested);
        FuseFit fit = FuseChainHost.PlayedPlan(doc, Spec, "final", new FuseChainHost.Played(Rate, 25), new FuseSettings { MaxLatencyMs = 20 })!;
        Assert.Equal(over, fit.DeviceOver);
        Assert.Equal(0, fit.Frames);
        Assert.Empty(fit.Plan.Inputs!["in1"].Inputs!["in2"].Live);   // the 5 ms limiter that fits on its own: also its take
        Assert.Contains(fit.Reasons, r => r.StartsWith("soft and the blocks before it play from their take: the device alone", StringComparison.Ordinal));
        Assert.EndsWith("The device alone is over the limit: every block with a look-ahead plays from its take.", FuseDiagnostics.LookAheadLine(0, 20, 25));
        Assert.DoesNotContain("device alone", FuseDiagnostics.LookAheadLine(4, 20, 10), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_edit_after_a_cut_changes_the_chain_live_instead_of_making_the_tree_again(bool approximations)
    {
        // R3: the plan that plays (cut, or stepped) is the plan the edit is compared with; before, every edit after a cut made the tree again
        string song = Head + """
            limiter wall {
              lookahead 20
              from one.audio -> audio
            }

            eq tone {
              low 2
              from wall.audio -> audio
            }
            """;
        FuseSettings settings = new() { MaxLatencyMs = 10, Approximations = approximations };
        FuseChainHost.Played how = new(Rate, 0);
        AmpleDocument doc = Parse(song);
        FusePlan was = FuseChainHost.PlayedPlan(doc, Spec, "tone", how, settings)!.Plan;
        Assert.Equal(approximations ? "one" : "wall", was.Source);
        string upstream = FuseChainHost.UpstreamOf(doc, was);

        AmpleDocument edited = Parse(song.Replace("low 2", "low 5", StringComparison.Ordinal));
        Assert.Null(FuseChainHost.EditOf(edited, Spec, was, upstream, how, settings).Remake);
        if (!approximations) Assert.False(FuseBudget.SameShape(FusePlan.For(edited, Spec, "tone", rate: Rate), was));   // the plan without the budget

        // a change the chain cannot follow still makes it again: a limit where everything fits (the limiter is live and exact again), and a change of
        // the block that plays from its take; a stepped limiter is live, so its edit is a live change too
        Assert.NotNull(FuseChainHost.EditOf(edited, Spec, was, upstream, how, new FuseSettings { MaxLatencyMs = 4000 }).Remake);
        AmpleDocument under = Parse(song.Replace("lookahead 20", "lookahead 18", StringComparison.Ordinal));
        Assert.Equal(approximations, FuseChainHost.EditOf(under, Spec, was, upstream, how, settings).Remake is null);
    }

    [Fact]
    public void A_cut_keeps_the_approximations_and_stepped_values_of_the_blocks_that_stay_live()
    {
        // R5, Z70: a cut through a plan with an approximated and a stepped block keeps both for the blocks that stay live
        Dictionary<string, (string, string)> stepped = new(StringComparer.Ordinal) { ["lim"] = ("lookahead", "1"), ["low"] = ("lookahead", "1") };
        FusePlan plan = new("t", "src", ["low", "pitch", "lim", "t"], string.Empty, Approximate: ["low", "pitch", "lim"], Stepped: stepped);
        FusePlan cut = FuseSettings.Cut(plan, 1, "over");
        Assert.Equal("low", cut.Source);
        Assert.Equal(["pitch", "lim"], cut.Approximate);
        Assert.Equal(("lookahead", "1"), Assert.Single(cut.Stepped!).Value);
        Assert.True(FuseBudget.SameShape(cut, FuseSettings.Cut(plan, 1, "another reason")));
        Assert.False(FuseBudget.SameShape(cut, cut with { Stepped = null }));
    }

    private static FuseFit Plan(AmpleDocument doc, string target, FuseSettings settings) =>
        FuseChainHost.PlayedPlan(doc, Spec, target, new FuseChainHost.Played(Rate, 0), settings)!;

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static AmpleDocument Parse(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }
}
