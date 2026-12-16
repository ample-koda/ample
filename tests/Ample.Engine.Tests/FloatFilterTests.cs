using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Real float in the filter 1.x (plan/float-ample4): the plain path and the moving path (resonance) keep a -90 dBFS sine and a +12 dB peak, an ample 3 song gives the 16-bit take.</summary>
public sealed class FloatFilterTests
{
    private const int Rate = 8000, Frames = 2000;

    private static float[] Sine(double amp) => [.. Enumerable.Range(0, Frames).Select(i => (float)(amp * Math.Sin(2 * Math.PI * 100 * i / Rate)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input, params (string Name, string Value)[] parameters)
    {
        BlockNode block = new() { Type = "filter", Name = "b" };
        block.Parameters.Add(new Parameter("cutoff", "2000", 0));
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["filter"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "filter").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    public static IEnumerable<object[]> Forms() =>
    [
        [Array.Empty<(string, string)>()],
        [new (string, string)[] { ("resonance", "30") }],
        [new (string, string)[] { ("type", "highpass") }],
        [new (string, string)[] { ("type", "highpass"), ("slope", "24") }],
    ];

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_quiet_sine_is_not_rounded_to_16_bit_steps(params (string Name, string Value)[] parameters)
    {
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(3.16e-5), null, Rate), parameters);   // -90 dBFS
        Assert.True(FloatTake.Is(four));
        Assert.Contains(FloatTake.Decode(four).Left, v => v != 0f && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);
    }

    [Fact]
    public async Task A_peak_of_12_dB_is_not_clipped()
    {
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(4.0), null, Rate));
        Assert.True(FloatTake.Decode(four).Left.Max(Math.Abs) > 1.5f);
        byte[] moving = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(4.0), null, Rate), ("resonance", "30"));
        Assert.True(FloatTake.Decode(moving).Left.Max(Math.Abs) > 1.5f);
    }

    [Fact]
    public async Task An_ample_3_song_gives_the_16_bit_take()
    {
        byte[] old = await RenderAsync(FloatMode.None, Wav.Encode([.. Sine(0.2).Select(v => (short)Math.Round(v * 32768))], Rate));
        Assert.False(FloatTake.Is(old));
    }
}
