using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>A compressor ratio and times in milliseconds keep their decimals (owner, 2026-11-28); before, "ratio 1.5" played as 1.</summary>
public class FractionalTimeTests
{
    private static async Task<short[]> BuildAsync(string type, string lines)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string text = "composition \"p\" { ample 1  tempo 120  master-seed 1 }\n" +
            "click a at 1 for 2 {\n  per_beat 4\n}\n" +
            type + " fx {\n" + lines + "  from a.audio -> in\n}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
        string take = report.Blocks.First(b => b.Block == "fx").TakeId!;
        using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(take).Data[0].DataId);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return ChannelAudio.Decode(bytes.ToArray()).Item1.Left;
    }

    [Theory]
    [InlineData("compressor", "  threshold -30 dB\n  ratio ", "1.5", "1", "2")]
    [InlineData("delay", "  time ", "10.5 ms", "10", "11")]
    public async Task A_value_with_a_decimal_lies_between_the_whole_ones(string type, string line, string written, string low, string high)
    {
        short[] between = await BuildAsync(type, line + written + "\n");
        Assert.NotEqual(await BuildAsync(type, line + low + "\n"), between);
        Assert.NotEqual(await BuildAsync(type, line + high + "\n"), between);
    }
}
