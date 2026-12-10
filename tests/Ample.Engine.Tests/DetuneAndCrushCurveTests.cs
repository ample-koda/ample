using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The detune of a synth and the bits and downsample of a bitcrusher follow curves, per sample, in the unit of the fixed value.</summary>
public sealed class DetuneAndCrushCurveTests
{
    private const int Rate = 16000;

    private static async Task<short[]> CrushAsync(Dictionary<string, string> parameters, int scale = 256)
    {
        BlockNode block = new() { Type = "bitcrusher", Name = "fx" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        short[] input = [.. Enumerable.Range(0, 2 * Rate).Select(i => (short)(i % 97 * scale))];
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["bitcrusher"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == "bitcrusher").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Fact]
    public async Task Writing_the_default_or_a_flat_curve_on_bits_or_downsample_gives_the_fixed_samples()
    {
        short[] plain = await CrushAsync([]);
        Assert.Equal(plain, await CrushAsync(new() { ["bits"] = "8", ["downsample"] = "1" }));
        Assert.Equal(plain, await CrushAsync(new() { ["bits"] = "auto(1:8, 3:8)", ["downsample"] = "auto(1:1, 3:1)" }));
        Assert.Equal(await CrushAsync(new() { ["bits"] = "5", ["downsample"] = "4" }), await CrushAsync(new() { ["bits"] = "lfo(2, 5, 5)", ["downsample"] = "auto(1:4, 3:4)" }));
    }

    [Fact]
    public async Task A_moving_downsample_matches_the_samples_worked_out_by_hand()
    {
        // input i % 97 * 256, bits 16 keeps every bit; the hold is 1 + 2 * i / 16000 rounded: 1 before sample 4000, 2 from it (1.5 rounds up)
        short[] y = await CrushAsync(new() { ["bits"] = "16", ["downsample"] = "auto(1:1, 2:3)" });
        Assert.Equal(3999 % 97 * 256, y[3999]);   // hold 1: every sample is its own
        Assert.Equal(4000 % 97 * 256, y[4000]);   // the counter is at 0: taken
        Assert.Equal(4000 % 97 * 256, y[4001]);   // held for 2
        Assert.Equal(4002 % 97 * 256, y[4002]);
        Assert.Equal(4002 % 97 * 256, y[4003]);
    }

    [Fact]
    public async Task A_moving_bits_curve_matches_the_samples_worked_out_by_hand()
    {
        // bits 4 at bar 1, 12 at bar 2: 6 a quarter of the way, 8 half way; a sample keeps its top bits: (x >> (16 - bits)) << (16 - bits)
        // the input i % 97 * 257 has low bits, so 6 and 12 bits give other samples than the fixed 8
        short[] y = await CrushAsync(new() { ["bits"] = "auto(1:4, 2:12)" }, 257);
        static int X(int i) => i % 97 * 257;
        Assert.Equal((X(4000) >> 10) << 10, y[4000]);
        Assert.Equal((X(8000) >> 8) << 8, y[8000]);
        Assert.Equal((X(16000) >> 4) << 4, y[16000]);
        Assert.NotEqual((X(4000) >> 8) << 8, y[4000]);
    }

    private static async Task<short[]> SynthAsync(string detuneLine, string note = "2:0:1:60:110")
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string text = "composition \"d\" { ample 1  tempo 120  master-seed 3 }\nmidi-clip m at 1 for 3 {\n  notes " + note + "\n}\n" +
            "synth s at 1 for 3 {\n  wave saw\n" + detuneLine + "  from m.notes -> notes\n}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
        string take = report.Blocks.First(b => b.Block == "s").TakeId!;
        using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(take).Data[0].DataId);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return Wav.Decode(bytes.ToArray()).Samples;
    }

    [Fact]
    public async Task Writing_the_default_or_a_flat_curve_on_the_detune_gives_the_fixed_samples()
    {
        short[] plain = await SynthAsync(string.Empty);
        Assert.Equal(plain, await SynthAsync("  detune 0\n"));
        Assert.Equal(plain, await SynthAsync("  detune auto(1:0, 4:0)\n"));
        Assert.Equal(await SynthAsync("  detune 12.5\n"), await SynthAsync("  detune auto(1:12.5, 4:12.5)\n"));
    }

    [Fact]
    public async Task A_note_after_the_curve_has_arrived_plays_the_detune_of_the_curve()
    {
        // the note is in bar 2; the curve reaches 20 cents at bar 2 and holds it, so every sample of the note has 20 cents, as a fixed 20
        short[] curved = await SynthAsync("  detune auto(1:0, 2:20)\n");
        Assert.Equal(await SynthAsync("  detune 20\n"), curved);
        Assert.NotEqual(await SynthAsync(string.Empty), curved);
    }

    /// <summary>The hash of the take of a moving detune curve (0 to 30.5 cents over two bars, a note across it). The browser twin pins the same hash
    /// (web/lib/test/synth-cutoff-curve.test.mjs, "a moving detune curve gives the build's samples"), so the two agree sample for sample.</summary>
    public const string MovingDetuneSha256 = "0747cbf24e6d506cd3d7b7f99c2f2b46df0031d7f151bf1c66fe792adffa9b5c";

    [Fact]
    public async Task A_moving_detune_curve_gives_the_samples_the_browser_twin_pins()
    {
        short[] take = await SynthAsync("  detune auto(1:0, 3:30.5)\n", "2:0:4:57:100");
        byte[] bytes = new byte[take.Length * 2];
        Buffer.BlockCopy(take, 0, bytes, 0, bytes.Length);
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        Assert.True(hash == MovingDetuneSha256, $"length {take.Length}, sha256 {hash}");
    }
}
