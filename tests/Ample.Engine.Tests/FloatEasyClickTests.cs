using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The click in ample 3 (plan/float-ample4, EASY.md). The click has no input, so the -90 dBFS and +12 dB checks of the other blocks do not apply: its bursts
/// keep their real level (not cut to whole 16-bit steps) in a float take, and a 16-bit song gives a 16-bit take as before. Needs the table change of EASY.md
/// (click out of the 16-bit list) to pass.
/// </summary>
public sealed class FloatEasyClickTests
{
    private const int Rate = 44100, Frames = 44100;   // at 8 kHz the burst is 200 frames and 16000 / 200 makes every level whole: a rate where it is not

    private static async Task<byte[]> RenderAsync(FloatMode mode)
    {
        BlockNode block = new() { Type = "click", Name = "c" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["click"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "click").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "out").Data;
    }

    [Fact]
    public async Task The_bursts_keep_their_level_off_the_16_bit_grid()
    {
        float[] y = FloatTake.Decode(await RenderAsync(FloatMode.All)).Left;
        Assert.Contains(y, v => v != 0f && Math.Abs((v * 32768f) - MathF.Round(v * 32768f)) > 1e-3f);
        Assert.All(y, v => Assert.True(Math.Abs(v) <= 16000f / 32768f + 1e-6f));
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None)));
    }
}
