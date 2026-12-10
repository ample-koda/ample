using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>W63/Z76: Fuse play of a song runs live only the path to what changed; everything else plays from its take.</summary>
public sealed class FuseHotSetTests
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110
        }

        midi-clip bassline at 1 for 2 {
          notes 1:0:1:36:110
        }

        synth lead {
          from melody.notes -> notes
        }

        synth low {
          from bassline.notes -> notes
        }

        eq tone {
          low 3
          from lead.audio -> audio
        }

        reverb hall {
          from tone.audio -> audio
        }

        mixer mix {
          from hall.audio -> audio1
          from low.audio -> audio2
        }

        master out {
          from mix.audio -> audio
        }
        """;

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse() => Parser.Parse(Song, Spec, new ParseOptions { RequireProjectLine = false });

    [Fact]
    public void Nothing_changed_plays_the_whole_song_from_its_take()
    {
        FusePlan plan = FusePlan.For(Parse(), Spec, "out", policy: new FusePolicy(Hot: []))!;
        Assert.Equal("out", plan.Source);
        Assert.Empty(plan.Live);
        Assert.Contains("Nothing under out has changed", plan.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_runs_only_the_path_to_it_live()
    {
        AmpleDocument doc = Parse();
        FusePlan plan = FusePlan.For(doc, Spec, "out", policy: new FusePolicy(Hot: ["tone"]))!;
        Assert.Equal(["out"], plan.Live);   // the master above the mix
        Assert.Equal("mix", plan.Source);
        FusePlan hallBranch = plan.Inputs!["in1"], lowBranch = plan.Inputs["in2"];
        Assert.Equal(["tone", "hall"], hallBranch.Live);   // the path to the change: the eq and what follows it run live
        Assert.Equal("lead", hallBranch.Source);   // under the change: its take
        Assert.Empty(lowBranch.Live);   // the other line plays from its take
        Assert.Equal(4, FusePolicy.LiveCount(doc, "out", ["tone"]));   // out, mix, hall, tone
        Assert.False(FusePolicy.HotUnder(doc, "low", ["tone"]));
        Assert.True(FusePolicy.HotUnder(doc, "mix", ["tone"]));
    }

    [Fact]
    public void A_change_at_the_root_reaches_every_block_above_it()
    {
        // the first notes feed everything above them: the ceiling (MaxLiveBlocks) sends such a change to a rebuild beside the playing tree instead
        AmpleDocument doc = Parse();
        Assert.Equal(6, FusePolicy.LiveCount(doc, "out", ["melody"]));   // out, mix, hall, tone, lead, melody
        Assert.True(FuseChainHost.MaxLiveBlocks >= 8);
    }
}
