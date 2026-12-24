using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>HARMONICS, TIMBRE and MORPH of the macro block can follow a curve through the song (feedback 4: a chord progression on one block).</summary>
public sealed class MacroCurveTests
{
    private static string Song(string option, string value) => """
        composition "c" { ample 2  tempo 120  master-seed 1 }

        midi-clip chord-notes {
          notes "1:0:4:48:100"
          bars 2
        }

        macro chords {
          from chord-notes.notes -> notes
          engine chords
          mode drone
        """ + $"\n  {option} {value}\n" + """
        }

        master out {
          from chords.audio -> mix
        }
        """;

    [Theory]
    [InlineData("harmonics")]
    [InlineData("timbre")]
    [InlineData("morph")]
    [Trait("Speed", "Slow")]
    public async Task A_curve_on_a_knob_is_read_through_the_song(string option)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string Sha(BuildReport report) => rig.MasterSha(report);
        BuildReport curve = await rig.Engine.BuildAsync(EngineRig.Parse(Song(option, "auto(1:20, 3:20)")));
        BuildReport same = await rig.Engine.BuildAsync(EngineRig.Parse(Song(option, "20 %")));
        BuildReport other = await rig.Engine.BuildAsync(EngineRig.Parse(Song(option, "50 %")));
        Assert.All(curve.Blocks, b => Assert.Equal("rendered", b.Status));

        // a curve that stays at 20 % is the fixed 20 %, not the default 50 %
        Assert.Equal(Sha(same), Sha(curve));
        Assert.NotEqual(Sha(other), Sha(curve));
    }
}
