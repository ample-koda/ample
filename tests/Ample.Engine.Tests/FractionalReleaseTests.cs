using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>The release of a held sample keeps its decimals (it only applies with <c>mode hold</c>).</summary>
public class FractionalReleaseTests
{
    [Fact]
    public async Task A_release_with_a_decimal_differs_from_the_whole_ones()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[] longSample = [.. Enumerable.Range(0, 200000).Select(i => (short)((((i * 37) % 200) - 100) * 100))];
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "long.wav"), Wav.Encode(longSample, 44100));

        async Task<string?> BuildAsync(string release)
        {
            string text = "composition \"p\" { ample 1  tempo 120  master-seed 1 }\n" +
                "midi-clip tune at 1 for 2 {\n  chords Am F\n}\n" +
                "sampler fx {\n  file long.wav\n  mode hold\n  release " + release + "\n  from tune.notes -> notes\n}\n";
            BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
            string take = report.Blocks.First(b => b.Block == "fx").TakeId!;
            return rig.Bank.GetTake(take).Data[0].DataId;
        }

        string? between = await BuildAsync("30.5");
        Assert.NotEqual(await BuildAsync("30"), between);
        Assert.NotEqual(await BuildAsync("31"), between);
    }
}
