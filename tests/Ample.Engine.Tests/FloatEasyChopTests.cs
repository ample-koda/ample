using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The chop in ample 3 (plan/float-ample4, EASY.md): a -90 dBFS sine and a +12 dB peak come through the float path unrounded and unclipped, and a
/// 16-bit song gives a 16-bit take as before. Needs the table change of EASY.md (chop out of FloatBridge.Types) to pass.
/// </summary>
public sealed class FloatEasyChopTests
{
    private const int Rate = 8000, Frames = 800;

    private static float[] Sound() => [.. Enumerable.Range(0, Frames).Select(i => i == 100 ? 4.0f : (float)(3.162e-5 * Math.Sin(i * 0.37)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "chop", Name = "c" };
        block.Parameters.Add(new Parameter("slices", "0", 0));
        block.Parameters.Add(new Parameter("pattern", "1", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["chop"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "chop").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "out").Data;
    }

    [Fact]
    public async Task The_quiet_sine_stays_unrounded_and_the_peak_above_full_scale_is_kept()
    {
        float[] y = FloatTake.Decode(await RenderAsync(FloatMode.All, FloatTake.Encode(Sound(), null, Rate))).Left;
        Assert.Contains(y, v => v != 0f && Math.Abs(v) < 1f / 32768f);   // below one 16-bit step, not rounded away
        Assert.Contains(y, v => Math.Abs(v) > 1f);                        // the peak at sample 100 is above full scale and kept
    }

    [Fact]
    public async Task In_a_16_bit_song_the_block_gives_a_16_bit_take()
    {
        byte[] sixteen = Wav.Encode([.. Enumerable.Range(0, Frames).Select(i => (short)((i % 100) * 20))], Rate);
        Assert.False(FloatTake.Is(await RenderAsync(FloatMode.None, sixteen)));
    }
}
