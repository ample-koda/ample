using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// An ample 1 song with a unit its parameter does not take (<c>pan 60 %</c>, <c>threshold -80 Hz</c>): the build reads the number, drops the unit and cuts
/// it to the range. The migration writes that number (AMP2113 refuses the unit in ample 2), and the migrated song plays the same bytes.
/// </summary>
public sealed class UnitNotTakenRenderTests
{
    private const string Head = "composition \"u\" { ample 1  tempo 120  master-seed 7 }\n";
    private const string Drums = "drums d at 1 for 2 {\n  pattern \"kick:x...x... hat:..x...x.\"\n  kit 808\n}\n";

    private static string Chain(string type, string line) =>
        Head + Drums + $"{type} e {{\n  from d.audio -> audio\n  {line}\n}}\nmaster master {{\n  from e.audio -> audio\n}}\n";

    public static TheoryData<string, string, string, string> Songs() => new()
    {
        { "pan", "pan 60 %", "pan 32", "pan 0" },
        { "pan", "pan -20 dB", "pan -20", "pan 0" },
        { "bitcrusher", "bits 20 bit", "bits 16", "bits 4" },
        { "compressor", "threshold -80 Hz", "threshold -60", "threshold 0" },
    };

    private static readonly string[] Built = ["rendered", "cached"];

    [Theory]
    [MemberData(nameof(Songs))]
    public async Task An_ample_1_song_with_a_unit_that_is_not_taken_migrates_to_the_played_number_and_plays_the_same_bytes(string type, string line, string written, string other)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Chain(type, line);
        BuildReport played = await rig.Engine.BuildAsync(EngineRig.Parse(old));
        Assert.All(played.Blocks, b => Assert.Contains(b.Status, Built));
        string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains("\n  " + written + "\n", migrated, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(migrated, EngineRig.Spec).Diagnostics, d => d.Code == "AMP2113");
        BuildReport after = await rig.Engine.BuildAsync(EngineRig.Parse(migrated));
        Assert.All(after.Blocks, b => Assert.Contains(b.Status, Built));
        Assert.True(rig.MasterSha(played) == rig.MasterSha(after), line);
        // the comparison can fail: another value of the same parameter plays other bytes
        BuildReport control = await rig.Engine.BuildAsync(EngineRig.Parse(Chain(type, other)));
        Assert.False(rig.MasterSha(played) == rig.MasterSha(control), other);
    }
}
