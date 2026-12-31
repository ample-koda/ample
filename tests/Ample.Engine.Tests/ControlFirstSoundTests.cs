using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>A control that stands first in the value of a parameter gives the samples of the other order.</summary>
public sealed class ControlFirstSoundTests
{
    private static async Task<byte[]> Built(string cutoff)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(
            "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\ncurve sweep {\n  value auto(1:0, 3:1000)\n}\n\nmidi-clip riff at 1 for 2 {\n  notes 1:0:4:48:100 2:0:4:48:100\n}\n\n"
            + "synth lead at 1 for 2 {\n  wave saw\n"
            + "  from riff.notes -> notes\n}\n\nfilter f {\n  cutoff " + cutoff + "\n  from lead.audio -> audio\n}\n\nmaster out {\n  from f.audio -> audio\n}\n"));
        Assert.All(report.Blocks, b => Assert.Equal("rendered", b.Status));
        return rig.Master(report);
    }

    [Fact]
    public async Task A_control_that_stands_first_sounds_as_the_other_order()
    {
        byte[] last = await Built("200 + 3000 * sweep.level");
        Assert.Equal(last, await Built("sweep.level * 3000 + 200"));
        Assert.NotEqual(last, await Built("200"));   // the control is heard
    }
}
