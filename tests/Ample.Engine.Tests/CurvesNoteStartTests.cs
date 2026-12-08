using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Curves group 3: synth attack, decay, sustain and release, sampler release and duck release are read at each note's start (a duck's note is a step of
/// its pattern); limiter release at the start of each block of 512 samples. Two bars of 2 s at 16 kHz (tempo 120): bar 1 starts at 0, bar 2 at 32000.
/// A curve auto(1:a, 3:b) is (a + b) / 2 at bar 2 exactly, so a note there plays as the fixed value (a + b) / 2 does.
/// </summary>
public sealed class CurvesNoteStartTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;

    private const string TwoNotes = "{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":1,\"velocity\":100},{\"bar\":2,\"pitch\":60,\"beat\":0,\"beats\":1,\"velocity\":100}]}";

    private static async Task<short[]> InstrumentAsync(string type, string lines, string? projectRoot = null)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(
            block, EngineRig.Spec.Templates[type], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(TwoNotes) }, 7,
            projectRoot ?? Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "audio").Data).Buffer.Left;
    }

    private static async Task<short[]> EffectAsync(string type, string lines, byte[] input)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(
            block, EngineRig.Spec.Templates[type], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["in"] = input, ["audio"] = input }, 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role is "out" or "audio").Data).Buffer.Left;
    }

    private static byte[] Mono(Func<int, double> sample) => Wav.Encode([.. Enumerable.Range(0, 2 * Bar).Select(i => (short)Math.Round(sample(i)))], Rate);

    private static short[] Part(short[] s, int from, int count) => [.. s.Skip(from).Take(count)];

    [Theory]
    [InlineData("attack", "10", "1000", "505")]
    [InlineData("decay", "20", "600", "310")]
    [InlineData("sustain", "90", "10", "50")]
    [InlineData("release", "100", "700", "400")]
    public async Task A_synth_envelope_curve_is_read_at_each_note_start(string name, string first, string last, string middle)
    {
        string Lines(string value) => "  wave sine\n" + (name == "release" ? string.Empty : "  release 1 ms\n") + $"  {name} {value}\n";
        short[] curved = await InstrumentAsync("synth", Lines($"auto(1:{first}, 3:{last})"));
        short[] atFirst = await InstrumentAsync("synth", Lines(first));
        short[] atMiddle = await InstrumentAsync("synth", Lines(middle));
        Assert.NotEqual(Part(atFirst, Bar, Bar), Part(atMiddle, Bar, Bar));   // the test can tell the two values apart
        Assert.Equal(Part(atMiddle, Bar, Bar), Part(curved, Bar, Bar));   // the note at bar 2 reads the curve there: (first + last) / 2
        Assert.Equal(Part(atFirst, 0, Bar / 2), Part(curved, 0, Bar / 2));   // the note at bar 1 reads its start, not a later value
    }

    [Theory]
    [InlineData("attack", "10 ms", "auto(1:10, 3:10)")]
    [InlineData("release", "250 ms", "auto(1:250, 3:250)")]
    public async Task A_synth_curve_that_holds_the_default_plays_as_the_parameter_left_out(string name, string value, string curve)
    {
        short[] omitted = await InstrumentAsync("synth", "  wave sine\n");
        Assert.Equal(omitted, await InstrumentAsync("synth", $"  wave sine\n  {name} {value}\n"));
        Assert.Equal(omitted, await InstrumentAsync("synth", $"  wave sine\n  {name} {curve}\n"));
    }

    [Fact]
    public async Task A_sampler_release_curve_is_read_at_each_note_start()
    {
        string root = Path.Combine(Path.GetTempPath(), "curves-note-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllBytes(Path.Combine(root, "tone.wav"), Wav.Encode([.. Enumerable.Range(0, Rate * 2).Select(i => (short)Math.Round(8000 * Math.Sin(2 * Math.PI * 330 * i / Rate)))], Rate));
            string Lines(string release) => $"  file \"tone.wav\"\n  mode hold\n  release {release}\n";
            short[] curved = await InstrumentAsync("sampler", Lines("auto(1:10, 3:1000)"), root);
            short[] atFirst = await InstrumentAsync("sampler", Lines("10 ms"), root);
            short[] atMiddle = await InstrumentAsync("sampler", Lines("505 ms"), root);
            short[] omitted = await InstrumentAsync("sampler", "  file \"tone.wav\"\n  mode hold\n", root);
            Assert.Equal(omitted, await InstrumentAsync("sampler", Lines("auto(1:30, 3:30)"), root));   // the default as a curve is the parameter left out
            Assert.NotEqual(Part(atFirst, Bar, Bar), Part(atMiddle, Bar, Bar));
            Assert.Equal(Part(atMiddle, Bar, Bar), Part(curved, Bar, Bar));
            Assert.Equal(Part(atFirst, 0, Bar), Part(curved, 0, Bar));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_duck_release_curve_is_read_where_each_dip_starts()
    {
        byte[] tone = Mono(i => 8000 * Math.Sin(2 * Math.PI * 440 * i / Rate));
        string Lines(string release) => $"  pattern \"x...............\"\n  depth 20 dB\n  release {release}\n";
        short[] curved = await EffectAsync("duck", Lines("auto(1:100, 3:1900)"), tone);
        short[] atFirst = await EffectAsync("duck", Lines("100 ms"), tone);
        short[] atMiddle = await EffectAsync("duck", Lines("1000 ms"), tone);
        Assert.Equal(await EffectAsync("duck", "  pattern \"x...............\"\n  depth 20 dB\n", tone), await EffectAsync("duck", Lines("auto(1:160, 3:160)"), tone));
        Assert.NotEqual(Part(atFirst, Bar, Bar), Part(atMiddle, Bar, Bar));
        Assert.Equal(Part(atMiddle, Bar, Bar), Part(curved, Bar, Bar));   // the dip at bar 2 lasts 1000 ms
        Assert.Equal(Part(atFirst, 0, Bar), Part(curved, 0, Bar));   // the dip at bar 1 lasts 100 ms
    }

    [Fact]
    public async Task A_limiter_release_curve_is_read_per_block()
    {
        // a loud burst for 0.1 s over a quiet tone: how far the gain has come back 60 ms after the burst depends on the release there. The curve is
        // 10 ms at 0 s and reaches about 13 ms at 0.16 s, so the gain comes back between the fixed 10 ms and the fixed 50 ms
        byte[] input = Mono(i => (i < Rate / 10 ? 30000 : 2000) * Math.Sin(2 * Math.PI * 300 * i / Rate));
        short[] omitted = await EffectAsync("limiter", "  ceiling -12 dB\n", input);
        Assert.Equal(omitted, await EffectAsync("limiter", "  ceiling -12 dB\n  release auto(1:100, 3:100)\n", input));
        double Level(short[] s) => Math.Sqrt(s.Skip((Rate / 10) + (Rate * 6 / 100)).Take(Rate / 50).Average(x => (double)x * x));
        double fast = Level(await EffectAsync("limiter", "  ceiling -12 dB\n  release 10 ms\n", input));
        double slow = Level(await EffectAsync("limiter", "  ceiling -12 dB\n  release 50 ms\n", input));
        double curved = Level(await EffectAsync("limiter", "  ceiling -12 dB\n  release auto(1:10, 3:1000)\n", input));
        Assert.True(fast > slow * 1.05, $"the test can tell 10 ms ({fast:0}) from 50 ms ({slow:0})");
        Assert.True(curved <= fast && curved > slow, $"curve {curved:0}: between 10 ms ({fast:0}) and 50 ms ({slow:0})");
    }
}
