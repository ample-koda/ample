using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Real float in the ExtraEffect blocks (plan/float-ample4): a -90 dBFS sine and a +12 dB peak pass unrounded and unclipped, an ample 3 song gives the 16-bit take.
/// Each row is a block type and the parameters that keep the dry sound in front (so the peak test says something about the float path).
/// </summary>
public sealed class FloatExtraEffectsTests
{
    private const int Rate = 8000, Frames = 8192;

    public static IEnumerable<object[]> Types() =>
    [
        ["convolution", "mix", "0"],
        ["granular", "scatter", "0"],
        ["galactic", "mix", "0"],
        ["mda-leslie", "output", "0"],
        ["mda-subsynth", "output", "0"],
    ];

    private static float[] Sine(double amp) => [.. Enumerable.Range(0, Frames).Select(i => (float)(amp * Math.Sin(2 * Math.PI * 440 * i / Rate)))];

    private static async Task<byte[]> RenderAsync(string type, string name, string value, FloatMode mode, byte[] input)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        block.Parameters.Add(new Parameter(name, value, 0));
        string root = Path.GetTempPath();
        if (type == "convolution")
        {
            // a short impulse response in a project of its own (the block needs one; the dry sound is what the test measures)
            root = Directory.CreateTempSubdirectory("ample-float-ir-").FullName;
            short[] impulse = new short[64];
            impulse[0] = 16384;
            File.WriteAllBytes(Path.Combine(root, "ir.wav"), Wav.Encode(impulse, 44100));
            block.Parameters.Add(new Parameter("file", "ir.wav", 0));
        }

        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, root)
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "out" or "audio").Data;
    }

    [Theory]
    [MemberData(nameof(Types))]
    public async Task A_quiet_sine_is_not_rounded_to_16_bit_steps(string type, string name, string value)
    {
        byte[] four = await RenderAsync(type, name, value, FloatMode.All, FloatTake.Encode(Sine(3.16e-5), null, Rate));   // -90 dBFS
        Assert.True(FloatTake.Is(four));
        Assert.Contains(FloatTake.Decode(four).Left, v => v != 0f && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public async Task A_peak_of_12_dB_is_not_clipped(string type, string name, string value)
    {
        byte[] four = await RenderAsync(type, name, value, FloatMode.All, FloatTake.Encode(Sine(4.0), null, Rate));
        Assert.True(FloatTake.Decode(four).Left.Max(Math.Abs) > 1.0f);   // above full scale
    }

    [Theory]
    [MemberData(nameof(Types))]
    public async Task An_ample_3_song_gives_the_16_bit_take(string type, string name, string value)
    {
        byte[] old = await RenderAsync(type, name, value, FloatMode.None, Wav.Encode([.. Sine(0.2).Select(v => (short)Math.Round(v * 32768))], Rate));
        Assert.False(FloatTake.Is(old));
    }
}
