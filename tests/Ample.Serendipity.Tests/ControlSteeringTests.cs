using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Steering a parameter with a control (spec control-lanes): the controls of the song, the steerable parameters, and the connection written and taken away.</summary>
public sealed class ControlSteeringTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    // the song of the web spec control-lanes, without the connection of the filter
    private const string Song = """
        composition "controls" { ample 1  tempo 120  master-seed 5 }

        drums beat at 1 for 4 {
          pattern kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.
        }

        curve sweep {
          value auto(1:0, 4:1000)
        }

        map hz {
          unit Hz
          out_low 300
          out_high 6000
          from sweep.level -> input
        }

        filter lp {
          from beat.audio -> audio
        }

        master out {
          from lp.audio -> audio
        }

        """;

    [Fact]
    public void The_controls_of_the_song_are_the_curve_and_the_map_and_a_block_never_lists_itself()
    {
        IReadOnlyList<SongControl> controls = ControlSteering.Controls(Parse(Song), Spec);
        Assert.Contains(controls, c => c.Block == "sweep");
        Assert.Contains(controls, c => c.Block == "hz");
        Assert.DoesNotContain(controls, c => c.Block is "beat" or "lp" or "out");
        Assert.DoesNotContain(ControlSteering.Controls(Parse(Song), Spec, except: "sweep"), c => c.Block == "sweep");
    }

    [Fact]
    public void The_cutoff_of_a_filter_can_be_steered_and_its_audio_input_cannot()
    {
        AmpleDocument doc = Parse(Song);
        Assert.True(ControlSteering.CanSteer(doc, Spec, "lp", "cutoff"));
        Assert.False(ControlSteering.CanSteer(doc, Spec, "lp", "audio"));
        Assert.False(ControlSteering.CanSteer(doc, Spec, "nothing", "cutoff"));
    }

    [Fact]
    public void Steering_writes_a_connection_replaces_another_and_disconnect_takes_it_away()
    {
        SongControl sweep = ControlSteering.Controls(Parse(Song), Spec).First(c => c.Block == "sweep");
        SongControl hz = ControlSteering.Controls(Parse(Song), Spec).First(c => c.Block == "hz");
        (string? steered, string? error) = ControlSteering.Steer(Song, Spec, "lp", "cutoff", hz, Parse);
        Assert.True(steered is not null, error);
        Assert.Contains($"from hz.{hz.Output} -> cutoff", steered, StringComparison.Ordinal);
        Assert.Equal(("hz", hz.Output), ControlSteering.Current(Parse(steered!), "lp", "cutoff"));
        (string? other, string? otherError) = ControlSteering.Steer(steered!, Spec, "lp", "cutoff", sweep, Parse);
        Assert.True(other is not null, otherError);
        Assert.Contains($"from sweep.{sweep.Output} -> cutoff", other, StringComparison.Ordinal);
        Assert.DoesNotContain("from hz.level -> cutoff", other, StringComparison.Ordinal);   // replaced, not added
        (string? released, _) = ControlSteering.Steer(other!, Spec, "lp", "cutoff", null, Parse);
        Assert.DoesNotContain("-> cutoff", released, StringComparison.Ordinal);
        Assert.Null(ControlSteering.Current(Parse(released!), "lp", "cutoff"));
    }

    [Fact]
    public void Disconnecting_a_parameter_that_is_not_steered_gives_a_reason() =>
        Assert.NotNull(ControlSteering.Steer(Song, Spec, "lp", "cutoff", null, Parse).Error);
}
