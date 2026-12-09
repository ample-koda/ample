using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Curves group 4: flanger feedback, ring mod ratio, de-esser threshold and ratio and compressor knee follow a curve per sample. Two bars of 2 s at
/// 16 kHz (tempo 120). A curve auto(1:a, 2:a, 3:b) holds a through bar 1, so bar 1 plays as the fixed value a and bar 2 does not; a curve that
/// holds the default plays as the parameter left out.
/// </summary>
public sealed class CurvesGroupFourTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;

    private static async Task<short[]> EffectAsync(string type, string lines, byte[] input)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["in"] = input }, 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "out").Data).Buffer.Left;
    }

    // a bright, loud, changing sound: a saw-like ramp of 220 Hz plus a 7 kHz tone that swells and falls every 0.25 s
    private static byte[] Input() => Wav.Encode([.. Enumerable.Range(0, 2 * Bar).Select(i => (short)Math.Round(Saw(i) + Hiss(i)))], Rate);

    private static double Saw(int i) => 9000 * (((i * 220.0 / Rate) % 1) - 0.5);

    private static double Hiss(int i) => 6000 * Math.Abs(Math.Sin(Math.PI * i / (Rate / 4.0))) * Math.Sin(2 * Math.PI * 7000 * i / Rate);

    private static short[] Part(short[] s, int from, int count) => [.. s.Skip(from).Take(count)];

    [Theory]
    [InlineData("flanger", "feedback", "50", "0", "80")]
    [InlineData("deesser", "threshold", "-30 dB", "-30", "0")]
    [InlineData("deesser", "ratio", "4", "4", "20")]
    public async Task A_curve_follows_per_sample(string type, string name, string fallback, string first, string last)
    {
        byte[] input = Input();
        short[] omitted = await EffectAsync(type, string.Empty, input);
        Assert.Equal(omitted, await EffectAsync(type, $"  {name} auto(1:{fallback.Split(' ')[0]}, 3:{fallback.Split(' ')[0]})\n", input));   // the default as a curve
        short[] curved = await EffectAsync(type, $"  {name} auto(1:{first}, 2:{first}, 3:{last})\n", input);
        short[] atFirst = await EffectAsync(type, $"  {name} {first}\n", input);
        Assert.Equal(Part(atFirst, 0, Bar), Part(curved, 0, Bar));   // bar 1 holds the first value
        Assert.NotEqual(Part(atFirst, Bar + (Bar / 2), Bar / 2), Part(curved, Bar + (Bar / 2), Bar / 2));   // later in bar 2 the curve has moved
    }

    [Fact]
    public async Task A_knee_curve_follows_per_sample()
    {
        byte[] input = Input();
        const string law = "  threshold -10 dB\n  ratio 8\n  reduction db\n";
        short[] omitted = await EffectAsync("compressor", "  threshold -30 dB\n  ratio 8\n", input);
        Assert.Equal(omitted, await EffectAsync("compressor", "  threshold -30 dB\n  ratio 8\n  knee auto(1:0, 3:0)\n", input));   // knee 0 as a curve: the plain compressor
        Assert.Equal(await EffectAsync("compressor", law + "  knee 6 dB\n", input), await EffectAsync("compressor", law + "  knee auto(1:6, 3:6)\n", input));
        short[] curved = await EffectAsync("compressor", law + "  knee auto(1:0, 2:0, 3:24)\n", input);
        short[] hard = await EffectAsync("compressor", law + "  knee 0 dB\n", input);
        Assert.Equal(Part(hard, 0, Bar), Part(curved, 0, Bar));
        Assert.NotEqual(Part(hard, Bar + (Bar / 2), Bar / 2), Part(curved, Bar + (Bar / 2), Bar / 2));
    }

    [Fact]
    public async Task A_ring_mod_ratio_curve_follows_per_sample()
    {
        const string notes = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":4,\"pitch\":57},{\"bar\":2,\"beat\":0,\"beats\":4,\"pitch\":57}]}";
        async Task<short[]> Ring(string ratio)
        {
            BlockNode block = new() { Type = "ringmod", Name = "rm" };
            block.Parameters.Add(new Parameter("follow", "notes", 0));
            block.Parameters.Add(new Parameter("ratio", ratio, 0));
            Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode([.. Enumerable.Range(0, 2 * Rate).Select(i => (short)8000)], Rate), ["notes"] = Encoding.UTF8.GetBytes(notes) };
            RenderRequest request = new(block, EngineRig.Spec.Templates["ringmod"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
            IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "ringmod").RenderAsync(request, CancellationToken.None);
            return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
        }

        Assert.Equal(await Ring("1.5"), await Ring("auto(1:1.5, 3:1.5)"));
        short[] curved = await Ring("auto(1:1, 2:1, 3:2)"), atFirst = await Ring("1");
        Assert.Equal(Part(atFirst, 0, Rate), Part(curved, 0, Rate));
        Assert.NotEqual(Part(atFirst, Rate + (Rate / 2), Rate / 2), Part(curved, Rate + (Rate / 2), Rate / 2));
    }
}
