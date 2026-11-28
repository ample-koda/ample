using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A number with or without its unit is the same sound and the same take.</summary>
public class UnitIdentityTests
{
    [Fact]
    public void The_table_of_units_is_the_units_of_the_templates() => Assert.Equal(
        EngineRig.Spec.Templates.Where(t => t.Value.Plugin is not { Length: > 0 })
            .SelectMany(t => t.Value.ParameterSpecs.Where(p => p.Value.Unit is { Length: > 0 }).Select(p => t.Key + " " + p.Key + " " + p.Value.Unit))
            .Order(StringComparer.Ordinal),
        BlockUnits.All.SelectMany(t => t.Value.Select(p => t.Key + " " + p.Key + " " + p.Value)).Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("volume", "gain -3", "gain -3 dB")]
    [InlineData("delay", "time 120", "time 120 ms")]
    [InlineData("follow", "threshold 31", "threshold 31 %")]
    [InlineData("follow", "baseline_window 11", "baseline_window 11 s")]
    public async Task With_and_without_the_unit_is_one_take(string type, string bare, string united)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        async Task<string?> BuildAsync(string line)
        {
            string text = "composition \"p\" { ample 1  tempo 120  master-seed 1 }\n" +
                "click a at 1 for 2 {\n  per_beat 4\n}\n" + type + " fx at 1 for 2 {\n  " + line + "\n  from a.audio -> audio\n}\n";
            BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
            return report.Blocks.First(b => b.Block == "fx").TakeId;
        }

        string? first = await BuildAsync(bare);
        Assert.NotNull(first);
        Assert.Equal(first, await BuildAsync(united));
    }
}
