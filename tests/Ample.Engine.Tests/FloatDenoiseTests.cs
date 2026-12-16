using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Real float in denoise (plan/float-ample4): a quiet sound is not rounded to 16-bit steps, a peak above full scale stays, an ample 3 song gives the 16-bit take.</summary>
public sealed class FloatDenoiseTests
{
    private const int Rate = 8000, Frames = 8192;

    private static float[] Sine(double amp) => [.. Enumerable.Range(0, Frames).Select(i => (float)(amp * Math.Sin(2 * Math.PI * 440 * i / Rate)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "denoise", Name = "b" };
        RenderRequest request = new(block, EngineRig.Spec.Templates["denoise"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "denoise").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out").Data;
    }

    [Fact]
    public async Task A_quiet_sine_is_not_rounded_to_16_bit_steps()
    {
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(3.16e-5), null, Rate));   // -90 dBFS
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        Assert.Contains(y, v => v != 0f && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);
    }

    [Fact]
    public async Task A_peak_of_12_dB_is_not_clipped()
    {
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(4.0), null, Rate));
        Assert.True(FloatTake.Decode(four).Left.Max(Math.Abs) > 1.5f);
    }

    [Fact]
    public async Task An_ample_3_song_gives_the_16_bit_take()
    {
        byte[] old = await RenderAsync(FloatMode.None, Wav.Encode([.. Sine(0.2).Select(v => (short)Math.Round(v * 32768))], Rate));
        Assert.False(FloatTake.Is(old));
    }
}
