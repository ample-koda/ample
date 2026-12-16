using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Real float in delay-llama (plan/float-ample4): ample 3 writes a float take, an ample 2 song the 16-bit take.</summary>
public sealed class FloatDelayLlamaTests
{
    private const int Rate = 8000, Frames = 4000;

    private static async Task<byte[]> RenderAsync(FloatMode mode)
    {
        BlockNode block = new() { Type = "delay-llama", Name = "b" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["delay-llama"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "delay-llama").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out").Data;
    }

    [Fact]
    public async Task Ample_4_writes_a_float_take()
    {
        Assert.True(FloatTake.Is(await RenderAsync(FloatMode.All)));
    }

    [Fact]
    public async Task An_ample_3_song_gives_the_16_bit_take()
    {
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None)));
    }
}
