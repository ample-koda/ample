using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The check refuses (AMP2292) exactly the curve values the build refuses (AMP5371).</summary>
public sealed class CurveUnitsRenderTests
{
    private static string Song(string curve) =>
        "composition \"r\" { ample 4  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 2 {\n  chords Am\n}\nbass bass at 1 for 2 {\n  from chords.notes -> notes\n"
        + $"  gain {curve}\n}}\nmaster master {{\n  from bass.audio -> audio\n}}\n";

    [Fact]
    public async Task The_check_and_the_build_agree_on_every_unit_word()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        foreach (string value in new[] { "-6", "-6 dB", "-6dB", "-0.5", "50%", "50 %", "440Hz", "120 ms", "3st", "3 st", "1s", "-6db" })
        {
            foreach (string curve in new[] { $"lfo(4, {value}, 0)", $"lfo(4, -12, {value})", $"env(1, 2, 4, 2, {value}, 0)", $"env(1, 2, 4, 2, -40, {value})" })
            {
                AmpleDocument doc = EngineRig.Parse(Song(curve));
                bool checkRefuses = doc.Diagnostics.Any(d => d.Code == "AMP2292");
                BuildReport report = await rig.Engine.BuildAsync(doc);
                bool buildRefuses = report.Blocks.Any(b => b.Block == "bass" && (b.Message ?? string.Empty).Contains("AMP5371", StringComparison.Ordinal));
                Assert.True(checkRefuses == buildRefuses, $"{curve}: check {checkRefuses}, build {buildRefuses}");
            }
        }
    }
}
