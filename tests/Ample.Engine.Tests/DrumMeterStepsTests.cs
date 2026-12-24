using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// A drums block without steps has four steps for every beat (12 in 3/4 and 6/8) in ample 2, as the docs say. Ample 1 played the template default of 16 in
/// every meter and keeps doing so: its blocks get steps 16 written in memory (AmpleVersions, the step "KeepSixteenSteps").
/// </summary>
public sealed class DrumMeterStepsTests
{
    /// <summary>The first sample that sounds, of a drums block with one kick on step 12 of a two-bar pattern.</summary>
    private static async Task<int> FirstSound(int version, string meter, string steps, int hitAt)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string lane = new string('.', hitAt) + "x" + new string('.', 31 - hitAt);
        string song = "composition \"d\" { ample " + version + "  tempo 120  meter " + meter + "  master-seed 1 }\n"
            + "drums d at 1 for 2 {\n  pattern kick:" + lane + "\n" + steps + "}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "d").TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "audio").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        short[] samples = Wav.Decode(ms.ToArray()).Samples;
        return Array.FindIndex(samples, s => s != 0);
    }

    [Theory]
    [InlineData(2, "3/4", "", 12, 66150)]            // 12 steps a bar: step 12 is the start of bar 2 (1.5 s)
    [InlineData(2, "6/8", "", 12, 66150)]            // a 6/8 bar is three quarter notes: 12 steps as well
    [InlineData(2, "4/4", "", 16, 88200)]            // control: 4/4 stays 16 steps
    [InlineData(2, "3/4", "  steps 8\n", 8, 66150)]  // steps decides
    [InlineData(1, "3/4", "", 12, 49608)]            // ample 1 keeps 16 steps in every meter: step 12 is 12/16 of a bar of 66150
    [InlineData(1, "3/4", "  steps 8\n", 8, 66150)]
    [Trait("Speed", "Slow")]
    public async Task A_drums_block_without_steps_has_four_steps_per_beat_in_ample_2_only(int version, string meter, string steps, int hitAt, int expected)
    {
        int first = await FirstSound(version, meter, steps, hitAt);
        Assert.InRange(first, expected - 3, expected + 3);
    }
}
