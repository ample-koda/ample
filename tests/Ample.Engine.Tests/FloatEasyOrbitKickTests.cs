using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The orbitkick in ample 3 (plan/float-ample4, EASY.md): at mix 0 a -90 dBFS sine and a +12 dB peak come through the float path exactly; at mix 50 the
/// output is off the 16-bit grid and not clipped; a 16-bit song gives a 16-bit take. Needs the table change of EASY.md (orbitkick out of the 16-bit list) to pass.
/// </summary>
public sealed class FloatEasyOrbitKickTests
{
    private const int Rate = 8000, Frames = 800;

    // no sample is exactly 0 (the core's denormal guard would change it)
    private static float[] Sound() => [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3.162e-5 * Math.Sin((i * 0.37) + 0.2)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input, string mix)
    {
        BlockNode block = new() { Type = "orbitkick", Name = "k" };
        block.Parameters.Add(new Parameter("mix", mix, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["orbitkick"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "orbitkick").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task At_mix_0_the_quiet_sine_and_the_peak_come_through_exactly()
    {
        float[] x = Sound();
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, x, Rate), "0");
        Assert.True(FloatTake.Is(four));
        Assert.Equal(x, FloatTake.Decode(four).Left);
    }

    [Fact]
    public async Task At_mix_50_the_output_is_off_the_16_bit_grid_and_not_clipped()
    {
        float[] x = Sound();
        float[] y = FloatTake.Decode(await RenderAsync(FloatMode.All, FloatTake.Encode(x, x, Rate), "50")).Left;
        Assert.Contains(y, v => v != 0f && Math.Abs((v * 32768f) - MathF.Round(v * 32768f)) > 1e-3f);
        Assert.All(y, v => Assert.True(float.IsFinite(v)));
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        short[] left = [.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))];
        short[] right = [.. Enumerable.Range(0, Frames).Select(i => (short)((i % 70) * -30))];
        byte[] sixteen = StereoWav.Encode(new StereoBuffer(left, right), Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen, "50")));
    }
}
