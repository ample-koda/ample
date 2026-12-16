using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Real float in peq 1.x (plan/float-ample4): a -90 dBFS sine and a +12 dB peak pass unrounded and unclipped, an ample 3 song gives the 16-bit take.</summary>
public sealed class FloatPeqTests
{
    private const int Rate = 8000, Frames = 800;

    private static float[] Sine(double amp) => [.. Enumerable.Range(0, Frames).Select(i => (float)(amp * Math.Sin(2 * Math.PI * 1000 * i / Rate)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = "peq", Name = "b" };
        foreach ((string name, string value) in new[]
        {
            ("band1_enabled", "off"), ("band6_enabled", "off"), ("band3_type", "peak"), ("band3_hz", "1000"), ("band3_gain", "12"), ("band3_q", "1"),
        })
        {
            block.Parameters.Add(new Parameter(name, value, 0));
        }

        RenderRequest request = new(block, EngineRig.Spec.Templates["peq"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "peq").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out").Data;
    }

    [Fact]
    public async Task A_quiet_sine_is_not_rounded_to_16_bit_steps()
    {
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(3.16e-5), null, Rate));   // -90 dBFS
        Assert.True(FloatTake.Is(four));
        float[] y = FloatTake.Decode(four).Left;
        Assert.InRange(y.Max(Math.Abs), 3.16e-5f * 3.5f, 3.16e-5f * 4.5f);
        Assert.True(y.Select(v => (float)Math.Round(v * 32768.0)).Distinct().Count() < y.Distinct().Count());
    }

    [Fact]
    public async Task A_peak_of_12_dB_is_not_clipped()
    {
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(0.5), null, Rate));
        Assert.True(FloatTake.Decode(four).Left.Max(Math.Abs) > 1.5f);
    }

    [Fact]
    public async Task An_ample_3_song_gives_the_16_bit_take()
    {
        byte[] old = await RenderAsync(FloatMode.None, Wav.Encode([.. Sine(0.2).Select(v => (short)Math.Round(v * 32768))], Rate));
        Assert.False(FloatTake.Is(old));
    }
}
