using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The input rate conversion of the effects (AudioRateRenderer, ample 3, plan/float-ample4, EASY.md): a float take at another rate is resampled as float,
/// a constant at -90 dBFS and a constant +12 dB come out of the conversion unchanged (no step of 16 bit on the way), and a 16-bit take still gives
/// the 16-bit path. Checked through tremolo at depth 0 (the block is the identity), which is wrapped by AudioRateRenderer.
/// </summary>
public sealed class FloatEasyAudioRateTests
{
    private const int SongRate = 8000, Frames = 800, TakeRate = 4000;

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "tremolo", Name = "t" };
        block.Parameters.Add(new Parameter("depth", "0", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["tremolo"], SongRate, Frames, 1, 1,
            new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "tremolo").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "out").Data;
    }

    [Fact]
    public async Task A_quiet_float_constant_keeps_its_level_through_the_rate_conversion()
    {
        float[] x = [.. Enumerable.Repeat(3.1e-5f, TakeRate / 10)];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, TakeRate));
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        Assert.Equal(Frames, y.Length);
        Assert.All(y, v => Assert.True(Math.Abs(v - 3.1e-5f) < 1e-9f));   // a 16-bit step would give 0 or 3.05e-5
    }

    [Fact]
    public async Task A_peak_above_full_scale_keeps_its_level_through_the_rate_conversion()
    {
        float[] x = [.. Enumerable.Repeat(4.0f, TakeRate / 10)];
        float[] y = FloatTake.Decode(await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, TakeRate))).Left;
        Assert.All(y, v => Assert.Equal(4.0f, v));
    }

    [Fact]
    public async Task A_16_bit_take_at_another_rate_still_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Repeat((short)1000, TakeRate / 10)], TakeRate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}
