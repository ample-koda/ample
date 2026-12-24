using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>The bend of a clip with decimals: it is another take than the whole number next to it, it holds in every ample version, and whole numbers stay as they were.</summary>
public class ClipBendDecimalsTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task A_decimal_is_heard_and_is_never_the_take_of_the_whole_number(int version)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        (string wholeTake, byte[] whole) = await BuildAsync(rig, version, "auto(1:33)");
        (string fineTake, byte[] fine) = await BuildAsync(rig, version, "auto(1:33.33)");
        (string again, _) = await BuildAsync(rig, version, "auto(1:33)");
        Assert.NotEqual(wholeTake, fineTake);
        Assert.NotEqual(whole, fine);
        Assert.Equal(wholeTake, again);
    }

    // what BuildEngine.Fingerprint gave on c18f35776, the commit before a bend could have decimals: a take of before is found again. Never write today's value here
    [Theory]
    [InlineData("auto(1:33)", "sha256:613405224c8188f3c6b31f2522a3343058ad541e57e9ce37a927bdcfeeb00b2f")]
    [InlineData("auto(1:0, 2:33)", "sha256:a6a2b67cec5f25f2f2f6564e1dacdff7306ccd0f6f0f7dd9c00448dae05d451d")]
    [InlineData("auto(1:0 exp 40, 2:-100)", "sha256:7cb940fddee71934d2cae37deb72101df79e9bf4179af1c4ce01035b9a216be9")]
    public void The_identity_of_a_whole_bend_is_the_one_of_before_the_decimals(string bend, string before) => Assert.Equal(before, IdentityOf(bend));

    [Fact]
    public void A_bend_with_decimals_has_an_identity_of_its_own() =>
        Assert.Equal(3, new[] { IdentityOf("auto(1:0, 2:33)"), IdentityOf("auto(1:0, 2:33.33)"), IdentityOf("auto(1:0, 2:33.34)") }.Distinct().Count());

    [Theory]
    [InlineData("auto(1:0, 2:100)", false)]
    [InlineData("auto(1.5:0, 2.25:100 exp 40)", false)]
    [InlineData("auto(1:0.5, 2:100)", true)]
    [InlineData("lfo(4, -12, 0)", false)]
    [InlineData("lfo(4, -12.5, 0)", true)]
    [InlineData("env(1, 2, 4, 2, -40, 0.25)", true)]
    [InlineData("fadein(1.5 bars, 2 bars)", false)]
    public void Only_a_value_with_a_decimal_point_is_read_in_hundredths(string text, bool decimals) => Assert.Equal(decimals, Automation.HasDecimalValues(text));

    private static string IdentityOf(string bend) => BuildEngine.Fingerprint(EngineRig.Parse(Song(3, bend)).Blocks.First(b => b.Name == "line"));

    private static string Song(int version, string bend) =>
        $"composition \"b\" {{ ample {version}  tempo 120  master-seed 1 }}\n"
        + $"midi-clip line at 1 for 1 {{\n  notes 1:0:2:60:100\n  bars 1\n  bend {bend}\n}}\n"
        + "synth lead {\n  wave sine\n  from line.notes -> notes\n}\n";

    private static async Task<(string Take, byte[] Sound)> BuildAsync(EngineRig rig, int version, string bend)
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song(version, bend)));
        string? take = report.Blocks.First(b => b.Block == "lead").TakeId;
        Assert.True(take is not null, "lead has no take: " + string.Join("; ", report.Blocks.Select(b => $"{b}")));
        using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(take).Data[0].DataId);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return (take, bytes.ToArray());
    }
}
