using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What the lanes under the piano roll show: parts, the sound block and the automation of the blocks after the clip (web jam-lanes.js).</summary>
public sealed class JamLanesTests
{
    private const string Song = """
        composition "Lanes" { ample 1  tempo 120  master-seed 1 }

        midi-clip c at 1 for 2, 5 for 2 {
          notes "1:0:1:60:96"
          bend auto(1:0, 2:100)
        }

        gm g {
          from c.notes -> notes
        }

        filter f {
          from g.audio -> audio
          cutoff auto(1:200, 3:2000)
        }

        midi-clip other {
          bars 3
          notes "1:0:1:60:96"
        }
        """;

    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static AmpleDocument Parse() => Parser.Parse(Song.Replace("\r\n", "\n", StringComparison.Ordinal), Spec, new ParseOptions { RequireProjectLine = false });

    [Fact]
    public void The_parts_of_a_clip_and_one_part_for_a_clip_without_them()
    {
        AmpleDocument doc = Parse();
        Assert.Equal([(1, 2), (5, 2)], JamLanes.PartsOf(doc.Blocks.Single(b => b.Name == "c")).Select(p => (p.At, p.Length)));
        Assert.Equal([(1, 3)], JamLanes.PartsOf(doc.Blocks.Single(b => b.Name == "other")).Select(p => (p.At, p.Length)));   // from bar 1 for its bars
    }

    [Fact]
    public void The_blocks_after_the_clip_nearest_first_and_the_sound_of_the_first_one_that_was_built()
    {
        AmpleDocument doc = Parse();
        Assert.Equal(["g", "f"], JamLanes.BlocksAfter(doc, "c").Select(b => b.Name));
        Assert.Equal("g", JamLanes.SoundBlock(doc, "c", _ => true));
        Assert.Equal("f", JamLanes.SoundBlock(doc, "c", b => b == "f"));
        Assert.Null(JamLanes.SoundBlock(doc, "other", _ => true));
    }

    [Fact]
    public void A_bend_with_decimals_is_drawn_and_another_curve_with_decimals_is_as_before()
    {
        string text = Song.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("auto(1:0, 2:100)", "auto(1:0, 1.25:33.33, 2:0)", StringComparison.Ordinal)
            .Replace("auto(1:200, 3:2000)", "auto(1:200.5, 3:2000)", StringComparison.Ordinal);
        IReadOnlyList<AutomationLane> lanes = JamLanes.Lanes(Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false }), Spec, "c");
        Assert.Equal([(1.0, 0.0), (1.25, 33.33), (2.0, 0.0)], lanes[0].Path);
        Assert.Null(lanes.Single(l => l.Block == "f" && l.Parameter == "cutoff").Path);
    }

    [Fact]
    public void The_bend_of_the_clip_comes_first_then_the_automatable_parameters_after_it()
    {
        AmpleDocument doc = Parse();
        IReadOnlyList<AutomationLane> lanes = JamLanes.Lanes(doc, Spec, "c");
        AutomationLane bend = lanes[0];
        Assert.True(bend.Bend);
        Assert.Equal([(1, 0), (2, 100)], bend.Points);
        Assert.Equal(1, JamLanes.Height(bend, 100));
        Assert.Equal(0.5, JamLanes.Height(bend, 0));
        AutomationLane cutoff = lanes.Single(l => l.Block == "f" && l.Parameter == "cutoff");
        Assert.Equal([(1, 200), (3, 2000)], cutoff.Points);
        Assert.Equal((20, 20000), (cutoff.Min, cutoff.Max));
        Assert.DoesNotContain(lanes, l => l.Block == "other");
        Assert.All(lanes.Where(l => l.Block == "f" && l.Parameter != "cutoff"), l => Assert.Null(l.Points));   // not set: a flat line at the default
        Assert.Equal([(1.0, 200.0), (3.0, 2000.0)], cutoff.Path);
    }

    [Fact]
    public void A_lane_draws_a_segment_shape_through_the_points_it_is_written_out_as()
    {
        IReadOnlyList<(double Bar, double Value)> path = AutomationModel.DrawnPath(AutomationModel.Parse("auto(1:0 stairs 4, 3:100, 5:0)")!);
        Assert.Equal((1.0, 0.0), path[0]);
        Assert.Equal((5.0, 0.0), path[^1]);
        Assert.Contains((1.5, 33.0), path);
        Assert.Contains((2.0, 66.0), path);
        Assert.Equal([(1.0, 0.0), (3.0, 100.0)], AutomationModel.DrawnPath(AutomationModel.Parse("auto(1:0, 3:100)")!));
    }
}
