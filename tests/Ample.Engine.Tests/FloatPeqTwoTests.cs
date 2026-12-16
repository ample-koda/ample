using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Real float in peq 2.0 (sections, plan/float-ample4): a -90 dBFS sine and a +12 dB peak pass unrounded and unclipped, an ample 3 song gives the 16-bit take.</summary>
public sealed class FloatPeqTwoTests
{
    private const int Rate = 16000, Frames = 4000;

    private static string Song(int version) =>
        $"composition \"x\" {{ ample {version}  tempo 120  master-seed 7 }}\n\npeq p {{\n  band1_type lowcut\n  band1_hz 100 Hz\n  band1_q 0.7071\n  band 1 {{ slope 12 }}\n}}\n\n"
        + "master out {\n  from p.audio -> audio\n}\n";

    private static float[] Sine(double amp) => [.. Enumerable.Range(0, Frames).Select(i => (float)(amp * Math.Sin(2 * Math.PI * 2000 * i / Rate)))];

    private static async Task<byte[]> RenderAsync(FloatMode mode, byte[] input)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(mode == FloatMode.All ? 3 : 2), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "p");
        Assert.NotEmpty(block.Sections);
        RenderRequest request = new(block, EngineRig.Spec.Templates["peq"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 1, Path.GetTempPath())
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "peq").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "out").Data;
    }

    [Fact]
    public async Task A_quiet_sine_is_not_rounded_to_16_bit_steps()
    {
        byte[] four = await RenderAsync(FloatMode.All, FloatTake.Encode(Sine(3.16e-5), null, Rate));   // -90 dBFS
        Assert.True(FloatTake.Is(four));
        Assert.Contains(FloatTake.Decode(four).Left, v => v != 0f && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 1e-3f);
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
