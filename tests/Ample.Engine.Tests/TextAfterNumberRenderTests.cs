using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// An ample 1 song with text after a number (<c>pan 20 30</c>, <c>cutoff 1 kHz 3</c>): the build reads the number at the start. The migration writes that
/// number (AMP2114 refuses the old form in ample 2), and the migrated song plays the same bytes; another value plays other bytes, so the comparison can fail.
/// </summary>
public sealed class TextAfterNumberRenderTests
{
    private const string Head = "composition \"t\" { ample 1  tempo 120  master-seed 7 }\n";
    private const string Drums = "drums d at 1 for 2 {\n  pattern \"kick:x...x... hat:..x...x.\"\n  kit 808\n}\n";

    private static string Chain(string type, string line) =>
        Head + Drums + $"{type} e {{\n  from d.audio -> audio\n  {line}\n}}\nmaster master {{\n  from e.audio -> audio\n}}\n";

    public static TheoryData<string, string, string, string> Songs() => new()
    {
        { "pan 20 30", Chain("pan", "pan 20 30"), "\n  pan 20\n", Chain("pan", "pan 0") },
        { "pan 12.5.3", Chain("pan", "pan 12.5.3"), "\n  pan 12.5\n", Chain("pan", "pan 0") },
        { "threshold -40 dB extra", Chain("compressor", "threshold -40 dB extra"), "\n  threshold -40\n", Chain("compressor", "threshold 0") },
        { "cutoff 1 kHz 3", Chain("filter", "cutoff 1 kHz 3"), "\n  cutoff 20\n", Chain("filter", "cutoff 1000") },
    };

    private static readonly string[] Built = ["rendered", "cached"];

    private static async Task<string> MasterAsync(EngineRig rig, string text)
    {
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(text, EngineRig.Spec);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.All(report.Blocks, b => Assert.Contains(b.Status, Built));
        return rig.MasterSha(report);
    }

    [Theory]
    [MemberData(nameof(Songs))]
    [Trait("Speed", "Slow")]
    public async Task An_ample_1_song_migrates_to_the_played_number_and_plays_the_same_bytes(string shape, string old, string written, string other)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string played = await MasterAsync(rig, old);
        string migrated;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains(written, migrated, StringComparison.Ordinal);
        Assert.True(played == await MasterAsync(rig, migrated), shape);
        Assert.False(played == await MasterAsync(rig, other), shape);
    }
}
