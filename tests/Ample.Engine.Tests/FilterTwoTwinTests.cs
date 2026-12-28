using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Pulse;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The live twin of a filter with a model: the samples of the build in 16 bits and in floats, from any frame, and with a knob that is turned.</summary>
public sealed class FilterTwoTwinTests
{
    private const int Rate = 16000, PerBar = 8000, Bars = 4, Frames = PerBar * Bars;

    /// <summary>Gets the settings: every type of every model, the slopes, and every value that can follow a curve.</summary>
    public static TheoryData<string> Settings
    {
        get
        {
            TheoryData<string> data = [];
            foreach ((string model, IReadOnlyList<string> types) in FilterVersions.ModelTypes)
            {
                foreach (string type in types) data.Add($"model={model};type={type};cutoff=700.5 Hz;resonance=60.3 %;drive=33.3 %;gain=5.5 dB;vowel=1.3");
            }

            foreach (int slope in new[] { 6, 18, 24, 36, 48 })
            {
                data.Add($"model=clean;type=lowpass;slope={slope};cutoff=900 Hz;resonance=40 %");
                data.Add($"model=ladder;type=lowpass;slope={slope};cutoff=900 Hz;resonance=40 %");
            }

            data.Add("model=ladder");
            data.Add("model=ladder;cutoff=auto(1:200, 3:4000);resonance=auto(1:0, 3:90)");
            data.Add("model=ladder;cutoff=auto(1:200.5, 3:4000.25);drive=auto(1:0, 4:80)");
            data.Add("model=diode;cutoff=300 Hz;resonance=80 %;lfo_rate=1/8;lfo_depth=2 oct;lfo_shape=triangle");
            data.Add("model=clean;type=peak;cutoff=300 Hz;lfo_rate=1/4;lfo_depth=1.5 oct;gain=auto(1:-12, 4:12)");
            data.Add("model=clean;type=formant;vowel=auto(1:0, 4:4);resonance=50 %");
            data.Add("model=clean;type=comb+;cutoff=auto(1:100, 4:900);resonance=95 %");
            return data;
        }
    }

    private static BlockNode Block(string settings)
    {
        BlockNode block = new() { Type = "filter", Name = "f" };
        foreach (string[] pair in settings.Split(';').Select(s => s.Split('=', 2))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        return block;
    }

    private static Func<string, string> Reader(BlockNode block) => name => name == "model" ? FilterVersions.ModelOf(block)
        : block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates["filter"].Parameters.GetValueOrDefault(name) ?? string.Empty;

    // a chord with noise, that stops for a while
    private static float[] Signal(int seed) =>
        [.. Enumerable.Range(0, Frames).Select(i => i / 3000 % 3 == 2 ? 0f : (float)((0.3 * Math.Sin(i * 0.07 * seed)) + (((i * 7919 * seed) % 2001) / 8000.0) - 0.125))];

    private static async Task<byte[]> Build(BlockNode block, byte[] input, int firstBar, bool floats)
    {
        RenderRequest request = new(
            block, EngineRig.Spec.Templates["filter"], Rate, PerBar, firstBar, Bars, new HashSet<int>([.. Enumerable.Range(1, 8)]), new Dictionary<string, byte[]> { ["in"] = input }, 1,
            Path.GetTempPath())
        {
            AmpleVersion = floats ? 4 : 1,
            FloatTakes = floats,
            FloatAll = floats,
        };
        return (await AudioEffects.All.Single(r => r.BlockType == "filter").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
    }

    private static StreamTiming Timing(int firstBar, bool floats) =>
        new(firstBar, PerBar, Rate, Rate, 4, floats ? 4 : 1, floats, floats);

    private static IStreamingEffect Twin(string settings, int channels, int firstBar = 1, bool floats = false)
    {
        IStreamingEffect? made = StreamingEffects.Create("filter", Reader(Block(settings)), Rate, channels, timing: Timing(firstBar, floats));
        Assert.NotNull(made);
        Assert.True(made.Exact);
        return made;
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public async Task The_twin_gives_the_samples_of_the_build(string settings)
    {
        float[] left = Signal(1), right = Signal(3);
        short[] left16 = [.. left.Select(v => (short)(v * 32767))], right16 = [.. right.Select(v => (short)(v * 32767))];
        foreach (int firstBar in new[] { 1, 2 })
        {
            // 16 bits, mono
            short[] built = Wav.Decode(await Build(Block(settings), Wav.Encode(left16, Rate), firstBar, false)).Samples;
            int[] live = [.. left16.Select(v => (int)v)];
            IStreamingEffect mono = Twin(settings, 1, firstBar);
            for (int at = 0; at < Frames; at += 377) mono.Process(live.AsSpan(at, Math.Min(377, Frames - at)), Math.Min(377, Frames - at), at);
            Assert.Equal(built, live.Select(v => (short)v));

            // floats, stereo
            (float[] l, float[] r, bool stereo, _) = FloatTake.Decode(await Build(Block(settings), FloatTake.Encode(left, right, Rate), firstBar, true));
            Assert.True(stereo);
            float[] both = [.. Enumerable.Range(0, 2 * Frames).Select(i => i % 2 == 0 ? left[i / 2] : right[i / 2])];
            IFloatStreamingEffect floating = Assert.IsAssignableFrom<IFloatStreamingEffect>(Twin(settings, 2, firstBar, floats: true));
            Assert.True(floating.TakesFloat(true));
            for (int at = 0; at < Frames; at += 441)
            {
                int n = Math.Min(441, Frames - at);
                floating.ProcessFloat(both.AsSpan(at * 2, n * 2), n, at);
            }

            Assert.Equal(l, Enumerable.Range(0, Frames).Select(i => both[2 * i]));
            Assert.Equal(r, Enumerable.Range(0, Frames).Select(i => both[(2 * i) + 1]));
        }
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public void A_saved_state_goes_on_as_if_nothing_happened(string settings)
    {
        int[] ran = [.. Signal(1).Select(v => (int)(v * 32767))], input = [.. ran];
        IStreamingEffect a = Twin(settings, 1);
        int cut = PerBar + 1234;   // not on a block of 32 frames
        a.Process(ran.AsSpan(0, cut), cut, 0);
        long[] saved = ((IStatefulEffect)a).SaveState();
        a.Process(ran.AsSpan(cut), Frames - cut, cut);

        IStreamingEffect b = Twin(settings, 1);
        ((IStatefulEffect)b).RestoreState(saved);
        int[] rest = input[cut..], cold = input[cut..];
        b.Process(rest, rest.Length, cut);
        Assert.Equal(ran[cut..], rest);
        Twin(settings, 1).Process(cold, cold.Length, cut);
        Assert.NotEqual(ran[cut..], cold);   // without the state it is another sound

        b.Reset();
        int[] again = [.. input], first = [.. input];
        b.Process(again, Frames, 0);
        Twin(settings, 1).Process(first, Frames, 0);
        Assert.Equal(first, again);
    }

    [Theory]
    [InlineData("model=ladder;resonance=30 %;cutoff=", "300 Hz", "3000 Hz")]
    [InlineData("model=diode;cutoff=900 Hz;resonance=", "10 %", "70 %")]
    [InlineData("model=ladder;cutoff=900 Hz;drive=", "0 %", "80 %")]
    [InlineData("model=clean;type=peak;cutoff=600 Hz;gain=", "-9 dB", "9 dB")]
    [InlineData("model=clean;type=formant;vowel=", "0", "1")]
    public void A_turned_knob_glides_and_then_is_the_new_filter(string settings, string before, string after)
    {
        // a soft tone: a step in it is a click
        int[] tone = [.. Enumerable.Range(0, Frames).Select(i => (int)(6000 * Math.Sin(2 * Math.PI * 200 * i / Rate)))];
        int[] turned = [.. tone], fresh = [.. tone], old = [.. tone];
        IStreamingEffect a = Twin(settings + before, 1);
        const int cut = PerBar;
        a.Process(turned.AsSpan(0, cut), cut, 0);
        Assert.True(((IRetunableEffect)a).TryRetune(Twin(settings + after, 1)));
        a.Process(turned.AsSpan(cut), Frames - cut, cut);
        Twin(settings + after, 1).Process(fresh, Frames, 0);
        Twin(settings + before, 1).Process(old, Frames, 0);

        Assert.Equal(old[..cut], turned[..cut]);
        Assert.Equal(fresh[^PerBar..], turned[^PerBar..]);
        Assert.NotEqual(old[^PerBar..], turned[^PerBar..]);
        int Step(int[] x, int from, int to) => Enumerable.Range(from, to - from).Max(i => Math.Abs(x[i] - x[i - 1]));
        int steady = Math.Max(Step(old, PerBar / 2, cut), Step(fresh, PerBar, Frames));
        Assert.InRange(Step(turned, cut, cut + 600), 0, (steady * 3 / 2) + 20);
    }

    [Fact]
    public void Another_model_type_or_slope_is_another_filter()
    {
        IRetunableEffect ladder = (IRetunableEffect)Twin("model=ladder;type=lowpass;slope=24", 1);
        Assert.False(ladder.TryRetune(Twin("model=diode;type=lowpass;slope=24", 1)));
        Assert.False(ladder.TryRetune(Twin("model=ladder;type=bandpass;slope=24", 1)));
        Assert.False(ladder.TryRetune(Twin("model=ladder;type=lowpass;slope=12", 1)));
        Assert.False(ladder.TryRetune(StreamingEffects.Create("filter", n => n == "resonance" ? "20" : string.Empty, Rate, 1)!));
        Assert.True(ladder.TryRetune(Twin("model=ladder;type=lowpass;slope=24;cutoff=200 Hz", 1)));
    }

    [Theory]
    [InlineData("model=ladder;type=notch", "ladder")]
    [InlineData("model=clean;type=peak;gain=fadein(1, 2)", "gain")]
    public void What_the_twin_cannot_follow_plays_from_its_take_with_a_reason(string settings, string word)
    {
        BlockNode block = Block(settings);
        Assert.Null(StreamingEffects.Create("filter", Reader(block), Rate, 1, timing: Timing(1, false)));
        Assert.Contains(word, StreamingEffects.TakeReason("filter", Reader(block)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_filter_pinned_to_1x_ignores_its_model_live_too()
    {
        AmpleDocument doc = EngineRig.Parse("composition \"p\" { ample 3  tempo 120 }\n\nfilter f pinned@1.1 {\n  model ladder\n  cutoff 500 Hz\n}\n");
        BlockNode block = doc.Blocks.Single(b => b.Name == "f");
        Assert.Equal("pinned", block.Class);
        Assert.Equal(string.Empty, FilterVersions.ModelOf(block));
        short[] input = [.. Signal(1).Select(v => (short)(v * 32767))];
        int[] live = [.. input.Select(v => (int)v)];
        StreamingEffects.Create("filter", Reader(block), Rate, 1, timing: Timing(1, false))!.Process(live, Frames, 0);
        Assert.Equal(Wav.Decode(await Build(block, Wav.Encode(input, Rate), 1, false)).Samples, live.Select(v => (short)v));
        Assert.True(new StreamingBlockFacts(Rate).TwinOf(block, EngineRig.Spec.Templates["filter"])!.Exact);
    }

    [Theory]
    [InlineData("model=ladder;cutoff=800 Hz", 0.05, 0.05)]
    [InlineData("model=ladder;cutoff=100 Hz;resonance=95 %", 0.15, 0.3)]
    [InlineData("model=clean;type=comb+;cutoff=100 Hz;resonance=90 %", 0.4, 0.7)]
    [InlineData("model=diode;cutoff=30 Hz;resonance=100 %", 2, 2)]
    public void The_warm_up_is_as_long_as_the_filter_rings(string settings, double least, double most) =>
        Assert.InRange(StreamingEffects.MemoryOf("filter", Reader(Block(settings)), Rate) / (double)Rate, least, most);
}
