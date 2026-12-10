using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A midi-clip whose notes cannot be played fails with its own runtime code and names the wrong entry (it was hidden behind an exception about the code).</summary>
public sealed class MidiClipNotesErrorTests
{
    [Theory]
    [InlineData("1:0:1:60:100 1:3.5:1:62:90", "1:3.5:1:62:90 is not")]
    [InlineData("1:0:1:60:100 1:x:1:62:90", "1:x:1:62:90 is not")]
    public async Task A_note_that_does_not_fit_names_itself(string notes, string expected)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse("composition \"n\" { ample 2  tempo 120  master-seed 7 }\nmidi-clip tune at 1 for 1 {\n  notes \"" + notes + "\"\n}\n");
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult clip = report.Blocks.Single(b => b.Block == "tune");
        Assert.Null(clip.TakeId);
        Assert.StartsWith("AMP5508: ", clip.Message, StringComparison.Ordinal);
        Assert.Contains(expected, clip.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Notes_that_fit_build()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse("composition \"n\" { ample 2  tempo 120  master-seed 7 }\nmidi-clip tune at 1 for 1 {\n  notes \"1:0:1:60:100 1:3.5:0.5:62:90\"\n}\n");
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.NotNull(report.Blocks.Single(b => b.Block == "tune").TakeId);
    }
}
