using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The mda loudness in ample 3 (plan/float-ample4, EASY.md): a -90 dBFS sine and a +12 dB peak come through the float path off the 16-bit grid and
/// unclipped, and a 16-bit song gives a 16-bit take as before. Needs the table change of EASY.md (mda-loudness out of FloatBridge.Types) to pass.
/// </summary>
public sealed class FloatEasyLoudnessTests
{
    private const int Rate = 8000, Frames = 800;

    private static float[] Quiet() => [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3.162e-5 * Math.Sin(i * 0.37)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "mda-loudness", Name = "l" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["mda-loudness"], Rate, Frames, 1, 1,
            new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "mda-loudness").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "out").Data;
    }

    [Fact]
    public async Task The_quiet_sine_is_kept_off_the_16_bit_grid_and_the_peak_is_not_clipped()
    {
        float[] y = FloatTake.Decode(await RenderAsync(FloatMode.All, FloatTake.Encode(Quiet(), Quiet(), Rate))).Left;
        Assert.Contains(y, v => v != 0f && Math.Abs((v * 32768f) - MathF.Round(v * 32768f)) > 1e-3f);
        Assert.Contains(y, v => Math.Abs(v) > 1f);   // the boosted peak is above full scale and kept
        Assert.All(y, v => Assert.True(float.IsFinite(v)));
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        short[] left = [.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))];
        short[] right = [.. Enumerable.Range(0, Frames).Select(i => (short)((i % 70) * -30))];
        byte[] sixteen = StereoWav.Encode(new StereoBuffer(left, right), Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}
