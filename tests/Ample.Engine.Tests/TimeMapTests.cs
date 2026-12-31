using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Core.Tests;
using Ample.Language;

namespace Ample.Engine.Tests;

/// <summary>
/// The blocks that play their input in another order (reverse, rewind, chop, trim, cut) as a function of the place (<see cref="TimeMap"/>): every run, asked for in a mixed
/// order, is the take of the build bit for bit, in 16 bits and in float, and reads no frame that it did not ask for.
/// </summary>
public sealed class TimeMapTests
{
    private const int Rate = 48000, Bar = 24000, Frames = 100_003;

    public static TheoryData<string, string> Blocks() => new()
    {
        { "reverse", "" },
        { "cut", "start=0.4|loop=on" },
        { "cut", "start=0.4|end=0.45|loop=on" },
        { "cut", "last=0.7|loop=on" },
        { "cut", "last=0.7" },
        { "cut", "first=0.3" },
        { "cut", "start=5|loop=on" },   // past the end: nothing is kept
        { "rewind", "events=at 0.5s scratch 0.3s back 0.4s" },
        { "rewind", "events=at 0.5s scratch 0.3s back 0.4s; at 1.2s scratch 0.2s back -0.9s|end=loop" },
        { "rewind", "events=at 0.5s scratch 0.3s back 0.4s; at 1.2s scratch 0.2s back -0.9s|hardness=30" },
        { "rewind", "events=at 0.4s scratch 100ms back 5s; at 1 scratch 0.5 back 0.25|smear=300|brake=150" },
        { "rewind", "events=at 0.4s scratch 100ms back 0.1s; at 1.4s scratch 1s back 0s|smear=300|brake=150|curve=linear|fade=0" },
        { "rewind", "events=at 0.5s scratch 0.3s back 0.4s|sound=silence|fade=40" },
        { "rewind", "events=at 0.5s scratch 0.3s back 0.4s|fx=yes" },
        { "rewind", "events=at 0.5s scratch 0.3s back 0.4s|fx=yes|sound=spin|hardness=0|blend=500" },
        { "chop", "" },
        { "chop", "pattern=1 - 2*3 1|gate=40|fit=100|repeat=3|step=0.5" },
        { "chop", "slices=0 0.31 0.9|pattern=3 2*2 . 1|fit=35|step=0.37" },
        { "chop", "slices=0.1 0.2|pattern=2*16 1*16|step=0.0625|gate=5" },   // steps shorter than their fades: they overlap
        { "trim", "" },
        { "trim", "sections=first|fadein=33%|fadeout=100 ms|padding=10" },
        { "trim", "sections=last|threshold=-20|gap=60|fadeout=80%|fadein=80%" },
        { "trim", "threshold=-6|gap=20" },
        { "trim", "threshold=auto(1:-60, 3:-10)" },
    };

    [Theory]
    [MemberData(nameof(Blocks))]
    public Task In_steps_every_run_is_the_take_of_the_build(string type, string values) => SameAsync(type, values, version: 2, stereo: true);

    [Theory]
    [MemberData(nameof(Blocks))]
    public Task In_floats_every_run_is_the_take_of_the_build(string type, string values) => SameAsync(type, values, version: 4, stereo: true);

    [Theory]
    [MemberData(nameof(Blocks))]
    public Task A_mono_sound_is_the_take_of_the_build(string type, string values) => SameAsync(type, values, version: 4, stereo: false);

    [Fact]
    public void Values_the_build_refuses_are_refused_with_its_code()
    {
        StreamTiming timing = Timing(4);
        Assert.Throws<AmpleException>(() => TimeMap.Of("rewind", n => n == "events" ? "at noon" : "", Frames, -1, timing, SampleMath.Precise, true));
        Assert.Throws<AmpleException>(() => TimeMap.Of("rewind", n => n == "sound" ? "fx" : "", Frames, -1, timing, SampleMath.Precise, true));
        Assert.Throws<AmpleException>(() => TimeMap.Of("chop", n => n switch { "slices" => "0", "pattern" => "2", _ => "" }, Frames, -1, timing, SampleMath.Precise, true));
        Assert.Null(TimeMap.Of("trim", _ => "", Frames, -1, timing, SampleMath.Precise, true));   // it has to hear the whole input first
        Assert.Null(TimeMap.Of("reverse", n => n == "enabled" ? "off" : "", Frames, -1, timing, SampleMath.Precise, true));
    }

    private static StreamTiming Timing(int version) => new(1, Bar, Rate, Rate, 4, version, version > 2, version > 2);

    private static async Task SameAsync(string type, string values, int version, bool stereo)
    {
        Dictionary<string, string> set = values.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Split('=', 2)).ToDictionary(v => v[0], v => v[1]);
        bool second = set.Remove("fx");
        string lines = string.Concat(set.Select(v => v.Value.Contains(' ', StringComparison.Ordinal) ? $"  {v.Key} \"{v.Value}\"\n" : $"  {v.Key} {v.Value}\n"));
        BlockNode block = Parser.Parse($"composition \"t\" {{\n  ample {version}\n  tempo 120\n}}\n{type} b {{\n{lines}}}\n", EngineRig.Spec).Blocks.First(b => b.Type == type);
        Assert.Equal(set.Count, block.Parameters.Count);
        TemplateSpec template = EngineRig.Spec.Templates[type];
        string Text(string name) => set.TryGetValue(name, out string? own) ? own : template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        FloatMode mode = version > 2 ? FloatMode.All : FloatMode.None;
        bool floats = TakePrecision.Makes(type, false, mode);
        Assert.Equal(version > 2, floats);

        (double[] left, double[] right) = Sound(Frames, 1);
        (double[] fxLeft, double[] fxRight) = Sound(9000, 5);
        byte[] Take(double[] l, double[] r) => floats ? FloatTake.EncodeScaled(l, stereo ? r : null, Rate)
            : stereo ? StereoWav.Encode(new StereoBuffer([.. l.Select(v => (short)v)], [.. r.Select(v => (short)v)]), Rate) : Wav.Encode([.. l.Select(v => (short)v)], Rate);
        Dictionary<string, byte[]> inputs = new() { ["in"] = Take(left, right) };
        if (second) inputs["fx"] = Take(fxLeft, fxRight);
        RenderRequest request = new(block, template, Rate, Bar, 1, 5, new HashSet<int> { 1 }, inputs, 0, string.Empty)
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        byte[] built = (await BuiltInRenderers.All.First(r => r.BlockType == type).RenderAsync(request, CancellationToken.None))[0].Data;

        double[] heardRight = stereo ? right : left;
        TimeMap map = TimeMap.Of(type, Text, Frames, second ? 9000 : -1, Timing(version), SampleMath.Of(request), floats, StepGrid.Word.IsLegacy(block),
            TimeMap.NeedsTake(type, Text) ? new TimeTake(left, heardRight, stereo) : null)!;
        Assert.NotNull(map);
        double[][] whole = [new double[map.Length], new double[map.Length]];
        Asked asked = new([[left, heardRight], [fxLeft, stereo ? fxRight : fxLeft]]);
        foreach (long at in Enumerable.Range(0, (int)((map.Length + 510) / 511)).Select(k => k * 511L).OrderBy(k => k * 7919 % 1009))
        {
            int n = (int)Math.Min(511, map.Length - at);
            asked.Ranges.Clear();
            map.Reads(at, n, asked.Ranges);
            for (int c = 0; c < 2; c++) map.Render(at, c, asked, whole[c].AsSpan((int)at, n));
        }

        Assert.Equal(second && Text("sound") != "spin", map.ReadsSecond);
        bool loud = false;
        for (int c = 0; c < 2; c++)
        {
            float[] expected = Side(built, floats, c);
            Assert.Equal(expected.Length, whole[c].Length);
            for (int i = 0; i < expected.Length; i++)
            {
                float heard = floats ? (float)(whole[c][i] / 32768) : (short)Math.Clamp(Math.Round(whole[c][i]), short.MinValue, short.MaxValue);
                if (heard != expected[i]) Assert.Fail($"channel {c}, frame {i}: {heard:R}, the build {expected[i]:R}");
                loud |= heard != 0;
            }
        }

        Assert.Equal(!values.Contains("start=5", StringComparison.Ordinal), loud);
    }

    private static float[] Side(byte[] wav, bool floats, int channel)
    {
        if (floats)
        {
            (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(wav);
            return channel == 1 && stereo ? right : left;
        }

        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        return [.. (channel == 1 ? both.Right : both.Left).Select(v => (float)v)];
    }

    // three loud parts of another length and level with silence between them, whole steps so that both formats hold them
    private static (double[] Left, double[] Right) Sound(int frames, int seed)
    {
        Random random = new(seed);
        double[] left = new double[frames], right = new double[frames];
        for (int i = 0; i < frames; i++)
        {
            double place = (double)i / frames;
            double level = place is > 0.05 and < 0.3 ? 9000 : place is > 0.42 and < 0.5 ? 2500 : place is > 0.7 and < 0.93 ? 20000 : 0;
            left[i] = Math.Round(level * ((random.NextDouble() * 2) - 1));   // sample-math-ok: a test sound
            right[i] = Math.Round(level * 0.7 * ((random.NextDouble() * 2) - 1));   // sample-math-ok: a test sound
        }

        return (left, right);
    }

    private sealed class Asked(double[][][] inputs) : ITimeFrames
    {
        public List<(int Input, long From, long To)> Ranges { get; } = [];

        public double At(int input, int channel, long frame)
        {
            if (!Ranges.Any(r => r.Input == input && frame >= r.From && frame < r.To)) Assert.Fail($"frame {frame} of input {input} was not asked for");
            return inputs[input][channel][frame];
        }
    }
}
