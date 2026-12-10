using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Curves on the drive and the level of a distortion, and on the mix and level of a convolution (curves step 4b).</summary>
public sealed class DistortionCurveTests
{
    private const int Rate = 16000;

    private static double Energy(short[] s, int from, int count) => s.Skip(from).Take(count).Sum(x => (double)x * x);

    private static byte[] Tone() =>
        Wav.Encode([.. Enumerable.Range(0, 4 * Rate).Select(i => (short)(3000 * Math.Sin(2 * Math.PI * 220 * i / Rate)))], Rate);

    // the convolution reads ir.wav of this folder (a decaying noise, the same bytes everywhere), so the test needs no installed pack
    private static readonly Lazy<string> Project = new(() =>
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-distortion-curve-tests");
        Directory.CreateDirectory(folder);
        uint seed = 1;
        short[] impulse = [.. Enumerable.Range(0, Rate / 4).Select(i =>
        {
            seed = (seed * 1103515245) + 12345;
            return (short)(((seed >> 16) % 20000 - 10000) * Math.Exp(-i / (Rate * 0.05)));
        })];
        File.WriteAllBytes(Path.Combine(folder, "ir.wav"), Wav.Encode(impulse, Rate));
        return folder;
    });

    private static async Task<short[]> RenderAsync(string type, string lines)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, 2 * Rate, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["in"] = Tone() }, 1, Project.Value);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "out").Data).Buffer.Left;
    }

    [Fact]
    public async Task A_curve_on_the_drive_pushes_the_sound_harder_over_time()
    {
        short[] soft = await RenderAsync("distortion", "  drive 0\n  mix 100\n");
        short[] hard = await RenderAsync("distortion", "  drive 36\n  mix 100\n");
        short[] curved = await RenderAsync("distortion", "  drive auto(1:0, 3:36)\n  mix 100\n");
        double Distance(short[] x, short[] y, int from) => Enumerable.Range(from, 1000).Sum(i => Math.Abs(x[i] - y[i]));
        Assert.True(Distance(curved, soft, 500) < 0.5 * Distance(curved, hard, 500), "soft at the start");
        Assert.True(Distance(curved, hard, (4 * Rate) - 3000) < 0.5 * Distance(curved, soft, (4 * Rate) - 3000), "hard at the end");
        int jump = Enumerable.Range(1, curved.Length - 1).Max(i => Math.Abs(curved[i] - curved[i - 1]));
        int hardJump = Enumerable.Range(1, hard.Length - 1).Max(i => Math.Abs(hard[i] - hard[i - 1]));
        Assert.True(jump <= hardJump, $"the curve gives no larger jump ({jump}) than the fixed hard drive ({hardJump})");
    }

    [Fact]
    public async Task A_curve_on_the_level_of_a_distortion_fades_it()
    {
        short[] flat = await RenderAsync("distortion", "  drive 12\n  level 0\n  mix 100\n");
        short[] fade = await RenderAsync("distortion", "  drive 12\n  level auto(1:-24, 3:0)\n  mix 100\n");
        Assert.True(Energy(fade, 500, 3000) < 0.02 * Energy(flat, 500, 3000), "quiet at the start");
        Assert.True(Energy(fade, (4 * Rate) - 3000, 3000) > 0.5 * Energy(flat, (4 * Rate) - 3000, 3000), "full at the end");
    }

    [Fact]
    public async Task A_curve_on_the_mix_of_a_convolution_blends_dry_to_wet()
    {
        short[] dry = await RenderAsync("convolution", "  file \"ir.wav\"\n  mix 0\n");
        short[] wet = await RenderAsync("convolution", "  file \"ir.wav\"\n  mix 100\n");
        short[] curved = await RenderAsync("convolution", "  file \"ir.wav\"\n  mix auto(1:0, 3:100)\n");
        double Diff(short[] x, short[] y, int from) => Enumerable.Range(from, 1000).Sum(i => Math.Abs(x[i] - y[i])) / (double)Math.Max(1, Enumerable.Range(from, 1000).Sum(i => Math.Abs(y[i])));
        Assert.True(Diff(dry, wet, 5000) > 0.2, "dry and wet differ");
        Assert.True(Diff(curved, dry, 500) < 0.1, "dry at the start");
        Assert.True(Diff(curved, wet, (4 * Rate) - 3000) < 0.2, "wet at the end");
    }
}
