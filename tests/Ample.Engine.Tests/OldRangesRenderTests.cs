using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>An ample 1 song with a 1.x compressor value outside its range plays the cut, as 0.1.32 did and as its migration writes; ample 2 refuses it (AMP5351).</summary>
public sealed class OldRangesRenderTests
{
    private static string Song(int version, string compressor) =>
        $"composition \"r\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip chords at 1 for 2 {{\n  chords Am F\n}}\nbass bass at 1 for 2 {{\n  from chords.notes -> notes\n}}\n"
        + $"compressor c {{\n{compressor}  threshold -30 dB\n  from bass.audio -> audio\n}}\nmaster master {{\n  from c.audio -> audio\n}}\n";

    [Fact]
    public async Task A_value_outside_the_1_x_range_plays_the_cut_in_ample_1_and_is_refused_in_ample_2()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Song(1, "  ratio 30\n  attack 600 ms\n");
        BuildReport played = await rig.Engine.BuildAsync(EngineRig.Parse(old));
        Assert.All(played.Blocks, b => Assert.Equal("rendered", b.Status));
        string cut = rig.MasterSha(played);
        Assert.Equal(cut, rig.MasterSha(await rig.Engine.BuildAsync(EngineRig.Parse(Song(2, "  ratio 20\n  attack 500 ms\n")))));
        Assert.Equal(cut, rig.MasterSha(await rig.Engine.BuildAsync(EngineRig.Parse(AmpleMigration.Plan(old, EngineRig.Spec).Text))));
        BuildReport refused = await rig.Engine.BuildAsync(EngineRig.Parse(Song(2, "  ratio 30\n  attack 600 ms\n")));
        Assert.Contains(refused.Blocks, b => b.Block == "c" && b.Status == "failed" && (b.Message ?? string.Empty).Contains("AMP5351", StringComparison.Ordinal));
    }
}
