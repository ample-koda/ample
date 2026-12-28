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

    private static string Effect(string type, string line) =>
        "composition \"r\" { ample 4  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 1 {\n  chords Am\n}\nbass bass at 1 for 1 {\n  from chords.notes -> notes\n}\n"
        + $"{type} fx {{\n  {line}\n  from bass.audio -> audio\n}}\nmaster master {{\n  from fx.audio -> audio\n}}\n";

    [Fact]
    public async Task The_check_refuses_exactly_what_the_build_refuses()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        foreach (string type in OldRanges.Types)
        {
            foreach ((string name, double min, double max) in OldRanges.Of(type))
            {
                string[] values = [Fmt(max), Fmt(max + 1), Fmt(min), Fmt(min - 0.5)];
                foreach (string value in values)
                {
                    string song = Effect(type, $"{name} {value}");
                    AmpleDocument doc = EngineRig.Parse(song);
                    bool checkRefuses = doc.Diagnostics.Any(d => d.Code == "AMP2291");
                    BuildReport report = await rig.Engine.BuildAsync(doc);
                    bool buildRefuses = report.Blocks.Any(b => b.Block == "fx" && (b.Message ?? string.Empty).Contains("AMP5351", StringComparison.Ordinal));
                    Assert.True(checkRefuses == buildRefuses, $"{type} {name} {value}: check {checkRefuses}, build {buildRefuses}");
                }
            }
        }
    }

    private static string Fmt(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
