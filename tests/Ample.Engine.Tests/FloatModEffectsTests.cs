using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Real float in delay, flanger and phaser (1.x, plan/float-ample4): a -90 dBFS sine and a +12 dB peak pass unrounded and unclipped, an ample 3 song gives the 16-bit take.</summary>
public sealed class FloatModEffectsTests
{
    private const int Rate = 8000, Frames = 8000;

    private static float[] Sine(double amp) => [.. Enumerable.Range(0, Frames).Select(i => (float)(amp * Math.Sin(2 * Math.PI * 300 * i / Rate)))];

    private static async Task<byte[]> RenderAsync(string type, FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        block.Parameters.Add(new Parameter("mix", "10", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Theory]
    [InlineData("delay")]
    [InlineData("flanger")]
    [InlineData("phaser")]
    public async Task A_quiet_sine_is_not_rounded_to_16_bit_steps(string type)
    {
        byte[] four = await RenderAsync(type, FloatMode.All, FloatTake.Encode(Sine(3.16e-5), null, Rate));   // -90 dBFS
        Assert.True(FloatTake.Is(four));
        Assert.Contains(FloatTake.Decode(four).Left, v => v != 0f && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);
    }

    [Theory]
    [InlineData("delay")]
    [InlineData("flanger")]
    [InlineData("phaser")]
    public async Task A_peak_of_12_dB_is_not_clipped(string type)
    {
        byte[] four = await RenderAsync(type, FloatMode.All, FloatTake.Encode(Sine(4.0), null, Rate));
        Assert.True(FloatTake.Decode(four).Left.Max(Math.Abs) > 1.5f);
    }

    [Theory]
    [InlineData("delay")]
    [InlineData("flanger")]
    [InlineData("phaser")]
    public async Task An_ample_3_song_gives_the_16_bit_take(string type)
    {
        byte[] old = await RenderAsync(type, FloatMode.None, Wav.Encode([.. Sine(0.2).Select(v => (short)Math.Round(v * 32768))], Rate));
        Assert.False(FloatTake.Is(old));
    }
}
