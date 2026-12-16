using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The width in ample 3 (plan/float-ample4, EASY.md): a -90 dBFS sine and a +12 dB peak come through the float path unrounded and unclipped, a mono take
/// passes as it is, and a 16-bit song gives a 16-bit take as before. Needs the table change of EASY.md (width out of FloatBridge.Types) to pass.
/// </summary>
public sealed class FloatEasyWidthTests
{
    private const int Rate = 8000, Frames = 800;

    // -90 dBFS sine on both sides, and a peak of +12 dB (4.0) at sample 5
    private static float[] Left() => [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3.162e-5 * Math.Sin(i * 0.37)))];

    private static float[] Right() => [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? -4.0f : (float)(1.7e-5 * Math.Cos(i * 0.21)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input, string width = "100")
    {
        BlockNode block = new() { Type = "width", Name = "w" };
        block.Parameters.Add(new Parameter("width", width, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["width"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "width").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Fact]
    public async Task At_100_percent_the_quiet_sine_and_the_peak_come_through_unrounded_and_unclipped()
    {
        float[] l = Left(), r = Right();
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(l, r, Rate));
        Assert.True(FloatTake.Is(four));
        (float[] left, float[] right, _, _) = FloatTake.Decode(four);
        Assert.Equal(l, left);
        Assert.Equal(r, right);
        Assert.Contains(left, v => v != 0f && Math.Abs(v) < 1f / 32768f);   // below one 16-bit step, not rounded away
    }

    [Fact]
    public async Task At_0_percent_both_sides_are_the_mono_sum_without_rounding()
    {
        float[] l = [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3.125e-5 * (i % 9)))];
        float[] r = [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 2.0f : (float)(1.5e-5 * (i % 4)))];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(l, r, Rate), "0");
        (float[] left, float[] right, _, _) = FloatTake.Decode(four);
        Assert.Equal(left, right);
        Assert.Equal(3f, left[5]);   // (4 + 2) / 2, exact
    }

    [Fact]
    public async Task A_mono_take_passes_as_it_is()
    {
        float[] x = [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3.162e-5 * Math.Sin(i * 0.37)))];
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate));
        Assert.True(FloatTake.Is(four));
        Assert.Equal(x, FloatTake.Decode(four).Left);
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take_as_before()
    {
        short[] left = [.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))];
        short[] right = [.. Enumerable.Range(0, Frames).Select(i => (short)((i % 70) * -30))];
        byte[] sixteen = StereoWav.Encode(new StereoBuffer(left, right), Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.Legacy, sixteen)));
    }
}
