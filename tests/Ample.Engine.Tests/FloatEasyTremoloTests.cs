using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The tremolo in ample 3 (plan/float-ample4, EASY.md): a -90 dBFS sine and a +12 dB peak come through the float path unrounded and unclipped, and a
/// 16-bit song gives a 16-bit take as before. Needs the table change of EASY.md (tremolo out of FloatBridge.Types) to pass.
/// </summary>
public sealed class FloatEasyTremoloTests
{
    private const int Rate = 8000, Frames = 800;

    private static float[] Quiet() => [.. Enumerable.Range(0, Frames).Select(i => i == 5 ? 4.0f : (float)(3.162e-5 * Math.Sin(i * 0.37)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input, string depth)
    {
        BlockNode block = new() { Type = "tremolo", Name = "t" };
        block.Parameters.Add(new Parameter("depth", depth, 0));
        block.Parameters.Add(new Parameter("rate", "4 Hz", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["tremolo"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "tremolo").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "out").Data;
    }

    [Fact]
    public async Task At_depth_0_the_quiet_sine_and_the_peak_come_through_unchanged()
    {
        float[] x = Quiet();
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate), "0");
        Assert.True(FloatTake.Is(four));
        Assert.Equal(x, FloatTake.Decode(four).Left);
    }

    [Fact]
    public async Task At_depth_50_the_quiet_sine_stays_unrounded_and_the_peak_is_never_clipped()
    {
        float[] x = Quiet();
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(x, null, Rate), "50");
        float[] y = FloatTake.Decode(four).Left;
        Assert.Contains(y, v => v != 0f && Math.Abs(v) < 1f / 32768f);   // below one 16-bit step, not rounded away
        Assert.All(y, v => Assert.True(Math.Abs(v) <= 4f));
        Assert.True(Math.Abs(y[5]) > 1f);                                  // the peak is above full scale and kept
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen, "50")));
    }
}
