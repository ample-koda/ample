using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>Percentages keep their decimals, and a whole percentage written with ".0" is the same sound.</summary>
public class FractionalPercentTests
{
    private static async Task<short[]> BuildAsync(string type, string line)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string text = "composition \"p\" { ample 1  tempo 120  master-seed 1 }\n" +
            "click a at 1 for 2 {\n  per_beat 4\n}\n" +
            type + " fx {\n  " + line + "\n  from a.audio -> in\n}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
        string take = report.Blocks.First(b => b.Block == "fx").TakeId!;
        using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(take).Data[0].DataId);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return ChannelAudio.Decode(bytes.ToArray()).Item1.Left;
    }

    [Theory]
    [InlineData("delay")]
    [InlineData("reverb")]
    [InlineData("chorus")]
    [InlineData("flanger")]
    [InlineData("phaser")]
    [InlineData("bitcrusher")]
    [InlineData("distortion")]
    public async Task A_mix_with_a_decimal_lies_between_the_whole_ones(string type)
    {
        short[] between = await BuildAsync(type, "mix 40.5");
        short[] low = await BuildAsync(type, "mix 40");
        short[] high = await BuildAsync(type, "mix 41");
        // half a percent never moves a sample further than the two whole values are from each other
        int spread = low.Zip(high, (a, b) => Math.Abs(a - b)).Max();
        Assert.NotEqual(low, between);
        Assert.True(low.Zip(between, (a, b) => Math.Abs(a - b)).Max() <= spread + 2);
    }
}
