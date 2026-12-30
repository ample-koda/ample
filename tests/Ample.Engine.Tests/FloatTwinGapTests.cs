using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The live twins that had no float path (ample 3): the fade, crossfade, cut, shift and splitter give the floats of the build's float take bit for bit, and a block
/// that is off hands its floats on as they are. A song that keeps 16-bit takes (ample 2) keeps its 16-bit twins.
/// </summary>
public sealed class FloatTwinGapTests
{
    private const int Rate = 8000, Bar = 800, Bars = 2, Frames = Bar * Bars, Chunk = 333;
    private const int LongRate = 44100, LongFrames = LongRate;   // the spectral blocks need a real rate

    private static readonly StreamTiming Timing = new(1, Bar, Rate, Rate, 4, 4, true, true);
    private static readonly StreamTiming LongTiming = new(1, LongFrames, LongRate, LongRate, 4, 4, true, true);

    // values that are not 16-bit steps, with one above full scale
    private static float[] Signal(double phase) =>
        [.. Enumerable.Range(0, Frames).Select(i => (float)((0.5 * Math.Sin((0.05 * i) + phase)) + ((i % 7) * 1e-6) + (i == 10 ? 1.6 : 0)))]; // sample-math-ok: test input

    private static float[] Voice(int frames, double hz, double phase) =>
        [.. Enumerable.Range(0, frames).Select(i => (float)(
            (0.25 * Math.Sin((2 * Math.PI * hz * i / LongRate) + phase)) + (0.1 * Math.Sin(2 * Math.PI * hz * 3.1 * i / LongRate)) + 3e-6))]; // sample-math-ok: test input

    private static BlockNode Block(string type, params (string Name, string Value)[] values)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        foreach ((string name, string value) in values) block.Parameters.Add(new Parameter(name, value, 0));
        return block;
    }

    private static Func<string, string> Reader(BlockNode block) =>
        name => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates[block.Type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static async Task<IReadOnlyList<RenderOutput>> BuildAsync(BlockNode block, Dictionary<string, byte[]> inputs, bool spectral = false)
    {
        RenderRequest request = new(
            block, EngineRig.Spec.Templates[block.Type], spectral ? LongRate : Rate, spectral ? LongFrames : Bar, 1, spectral ? 1 : Bars, new HashSet<int> { 1, 2 }, inputs, 0,
            spectral ? FloatEveryEffectTests.ProjectFolder.Value : Path.GetTempPath())
        {
            AmpleVersion = 4,
            FloatTakes = true,
            FloatAll = true,
        };
        return await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
    }

    private static (float[] Left, float[] Right) Take(IReadOnlyList<RenderOutput> outputs, params string[] roles)
    {
        byte[] data = outputs.First(o => roles.Contains(o.Role)).Data;
        Assert.True(FloatTake.Is(data), "the build gave a 16-bit take");
        (float[] left, float[] right, _, _) = FloatTake.Decode(data);
        return (left, right);
    }

    // the twin over the input in odd buffers, its look-ahead let out by silence after the take; the take frame of each buffer goes with it
    private static (float[] Left, float[] Right) Run(IStreamingEffect twin, float[] left, float[] right, float[]? keyLeft = null, float[]? keyRight = null)
    {
        IFloatStreamingEffect floating = Assert.IsAssignableFrom<IFloatStreamingEffect>(twin);
        Assert.True(floating.TakesFloat(true));
        Assert.True(floating.GivesFloat);
        int frames = left.Length, late = twin.LatencyFrames, total = frames + late;
        float[] live = new float[total * 2], key = new float[total * 2];
        for (int i = 0; i < frames; i++)
        {
            live[2 * i] = left[i];
            live[(2 * i) + 1] = right[i];
            if (keyLeft is not null && keyRight is not null)
            {
                key[2 * i] = keyLeft[i];
                key[(2 * i) + 1] = keyRight[i];
            }
        }

        for (int at = 0; at < total; at += Chunk)
        {
            int n = Math.Min(Chunk, total - at);
            if (keyLeft is not null) Assert.IsAssignableFrom<IFloatKeyedStreamingEffect>(twin).ProcessFloat(live.AsSpan(2 * at, 2 * n), key.AsSpan(2 * at, 2 * n), n, at);
            else floating.ProcessFloat(live.AsSpan(2 * at, 2 * n), n, at);
        }

        return ([.. Enumerable.Range(0, frames).Select(i => live[2 * (i + late)])], [.. Enumerable.Range(0, frames).Select(i => live[(2 * (i + late)) + 1])]);
    }

    private static void SameBits(float[] expected, float[] got, string what)
    {
        Assert.Equal(expected.Length, got.Length);
        int first = Enumerable.Range(0, expected.Length).FirstOrDefault(i => BitConverter.SingleToInt32Bits(expected[i]) != BitConverter.SingleToInt32Bits(got[i]), -1);
        Assert.True(first < 0, first < 0 ? string.Empty : $"{what}: live {got[first]:R} and the build {expected[first]:R} differ first at frame {first}");
    }

    [Theory]
    [InlineData("in", "lin")]
    [InlineData("out", "lin")]
    [InlineData("in", "equal")]
    [InlineData("out", "exp")]
    public async Task The_fade_gives_the_float_take_of_the_build(string direction, string shape)
    {
        BlockNode block = Block("fade", ("direction", direction), ("start", "1 bars"), ("length", "1 bars"), ("shape", shape));
        float[] left = Signal(0), right = Signal(1);
        (float[] takeLeft, float[] takeRight) = Take(await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, Rate) }), "out");
        IStreamingEffect twin = StreamingEffects.Create("fade", Reader(block), Rate, 2, timing: Timing)!;
        (float[] liveLeft, float[] liveRight) = Run(twin, left, right);
        Assert.Contains(takeLeft, v => v != 0 && Math.Abs(v) < 1f);   // the curve really moves the sound
        SameBits(takeLeft, liveLeft, "fade left");
        SameBits(takeRight, liveRight, "fade right");
    }

    [Fact]
    public async Task The_crossfade_gives_the_float_take_of_the_build()
    {
        BlockNode block = Block("crossfade", ("start", "1 bars"), ("length", "1 bars"), ("shape", "lin"));
        float[] aLeft = Signal(0), aRight = Signal(1), bLeft = Signal(2), bRight = Signal(3);
        (float[] takeLeft, float[] takeRight) = Take(
            await BuildAsync(block, new() { ["a"] = FloatTake.Encode(aLeft, aRight, Rate), ["b"] = FloatTake.Encode(bLeft, bRight, Rate) }), "out");
        IStreamingEffect twin = StreamingEffects.Create("crossfade", Reader(block), Rate, 2, timing: Timing, keyed: true)!;
        (float[] liveLeft, float[] liveRight) = Run(twin, aLeft, aRight, bLeft, bRight);
        SameBits(takeLeft, liveLeft, "crossfade left");
        SameBits(takeRight, liveRight, "crossfade right");
    }

    [Theory]
    [InlineData("0.02", "0.15")]
    [InlineData("0.05", "0.18")]
    public async Task The_cut_gives_the_float_take_of_the_build(string start, string end)
    {
        BlockNode block = Block("cut", ("start", start), ("end", end));
        float[] left = Signal(0), right = Signal(1);
        (float[] takeLeft, float[] takeRight) = Take(await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, Rate) }), "out", "audio");
        IStreamingEffect twin = StreamingEffects.Create("cut", Reader(block), Rate, 2, timing: Timing)!;
        Assert.True(twin.LatencyFrames > 0);
        (float[] liveLeft, float[] liveRight) = Run(twin, left, right);
        SameBits(takeLeft, liveLeft, "cut left");
        SameBits(takeRight, liveRight, "cut right");
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("0.05")]
    public async Task The_shift_gives_the_float_take_of_the_build(string seconds)
    {
        BlockNode block = Block("shift", ("seconds", seconds));
        float[] left = Signal(0), right = Signal(1);
        (float[] takeLeft, float[] takeRight) = Take(await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, Rate) }), "out", "audio");
        IStreamingEffect twin = StreamingEffects.Create("shift", Reader(block), Rate, 2, timing: Timing)!;
        (float[] liveLeft, float[] liveRight) = Run(twin, left, right);
        SameBits(takeLeft, liveLeft, "shift left");
        SameBits(takeRight, liveRight, "shift right");
    }

    [Theory]
    [InlineData("left", "stereo")]
    [InlineData("right", "stereo")]
    [InlineData("audio", "mono")]
    public async Task The_splitter_gives_the_float_take_of_the_build(string output, string channels)
    {
        BlockNode block = Block("splitter", ("channels", channels));
        float[] left = Signal(0), right = Signal(1);
        IReadOnlyList<RenderOutput> built = await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, Rate) });
        if (output == "audio") built = ChannelMode.Apply(built, "mono");
        (float[] takeLeft, _) = Take(built, output);
        IStreamingEffect twin = StreamingEffects.Create("splitter", Reader(block), Rate, 2, timing: Timing, output: output)!;
        (float[] liveLeft, float[] liveRight) = Run(twin, left, right);
        SameBits(takeLeft, liveLeft, "splitter left");
        SameBits(takeLeft, liveRight, "splitter right");   // one channel of the input (or the mean of the two) on both sides
    }

    [Theory]
    [InlineData("fade")]
    [InlineData("cut")]
    [InlineData("shift")]
    [InlineData("pitch")]
    [InlineData("stretch")]
    [InlineData("scratch")]
    [InlineData("tape")]
    [InlineData("galactic")]
    [InlineData("basskit")]
    [InlineData("orbitkick")]
    [InlineData("ringmod")]
    [InlineData("region-merge")]
    public void A_block_that_is_off_hands_its_floats_on_as_they_are(string type)
    {
        Func<string, string> text = name => name == "enabled" ? "off" : EngineRig.Spec.Templates[type].Parameters.GetValueOrDefault(name) ?? string.Empty;
        IStreamingEffect? twin = StreamingEffects.Create(type, text, Rate, 2, timing: Timing);
        Assert.NotNull(twin);
        float[] left = Signal(0), right = Signal(1);
        (float[] liveLeft, float[] liveRight) = Run(twin, left, right);
        SameBits(left, liveLeft, type + " left");
        SameBits(right, liveRight, type + " right");
    }

    [Theory]
    [InlineData("shift")]
    [InlineData("pitch")]
    [InlineData("stretch")]
    public void A_block_with_nothing_to_do_hands_its_floats_on_as_they_are(string type)
    {
        // a shift of 0, a pitch of 0 semitones, a speed of 100 (the template's values): the build leaves the sound as it is
        IStreamingEffect? twin = StreamingEffects.Create(type, name => EngineRig.Spec.Templates[type].Parameters.GetValueOrDefault(name) ?? string.Empty, Rate, 2, timing: Timing);
        Assert.NotNull(twin);
        float[] left = Signal(0), right = Signal(1);
        (float[] liveLeft, float[] liveRight) = Run(twin, left, right);
        SameBits(left, liveLeft, type + " left");
        SameBits(right, liveRight, type + " right");
    }

    [Theory]
    [InlineData("fade")]
    [InlineData("cut")]
    [InlineData("shift")]
    [InlineData("splitter")]
    public void A_song_with_16_bit_takes_keeps_its_16_bit_twin(string type)
    {
        StreamTiming sixteen = Timing with { FloatTakes = false, FloatAll = false };
        BlockNode block = type switch
        {
            "shift" => Block(type, ("seconds", "0.01")),
            "fade" => Block(type, ("direction", "in"), ("start", "1 bars"), ("length", "1 bars")),
            "cut" => Block(type, ("start", "0.02"), ("end", "0.15")),
            _ => Block(type, ("channels", "mono")),
        };
        IStreamingEffect? twin = StreamingEffects.Create(type, Reader(block), Rate, 2, timing: sixteen, output: type == "splitter" ? "left" : null);
        Assert.NotNull(twin);
        Assert.False(twin is IFloatStreamingEffect { GivesFloat: true });
    }

    // the twin over what the host gives it, compared with the build's float take: bit for bit when it says it is exact, within -80 dBFS when it does not
    private static void SameAsTake(IStreamingEffect twin, (float[] Left, float[] Right) take, (float[] Left, float[] Right) live, string what)
    {
        if (twin.Exact)
        {
            SameBits(take.Left, live.Left, what + " left");
            SameBits(take.Right, live.Right, what + " right");
        }
        else
        {
            double worst = Enumerable.Range(0, take.Left.Length).Max(i => Math.Max(Math.Abs(take.Left[i] - live.Left[i]), Math.Abs(take.Right[i] - live.Right[i])));
            Assert.True(worst < 1e-4, $"{what}: live and take differ by up to {worst}");
        }
    }

    [Fact]
    public async Task The_convolution_with_its_impulse_response_gives_the_float_take_of_the_build()
    {
        BlockNode block = FloatEveryEffectTests.ExampleBlock("convolution");
        float[] left = Voice(LongFrames, 220.3, 0), right = Voice(LongFrames, 220.3, 1);
        (float[] takeLeft, float[] takeRight) = Take(await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, LongRate) }, spectral: true), "out", "audio");
        Func<string, string> text = Reader(block);
        ConvolutionImpulse impulse = ConvolutionImpulse.Load(FloatEveryEffectTests.ProjectFolder.Value, block, null, text, LongRate, SampleMath.Of(text));
        IStreamingEffect twin = StreamingEffects.Convolution(text, impulse, 2, LongTiming, worker: false)!;
        Assert.True(Assert.IsAssignableFrom<IFloatStreamingEffect>(twin).TakesFloat(true));
        SameAsTake(twin, (takeLeft, takeRight), Run(twin, left, right), "convolution");
    }

    [Fact]
    public async Task The_vocoder_with_its_measured_scales_gives_the_float_take_of_the_build()
    {
        BlockNode block = FloatEveryEffectTests.ExampleBlock("vocoder");
        float[] voiceLeft = Voice(LongFrames, 140.7, 0), voiceRight = Voice(LongFrames, 140.7, 2), carrierLeft = Voice(LongFrames, 220.3, 1), carrierRight = Voice(LongFrames, 220.3, 3);
        (float[] takeLeft, float[] takeRight) = Take(
            await BuildAsync(block, new()
            {
                ["modulator"] = FloatTake.Encode(voiceLeft, voiceRight, LongRate),
                ["carrier"] = FloatTake.Encode(carrierLeft, carrierRight, LongRate),
            }, spectral: true), "out", "audio");
        Func<string, string> text = Reader(block);
        VocoderInput measured = VocoderInput.Measure([voiceLeft, voiceRight], [carrierLeft, carrierRight], LongRate, text, 0);   // an effect builds with seed 0
        IStreamingEffect twin = StreamingEffects.Vocoder(text, measured, 2, LongTiming)!;
        Assert.True(Assert.IsAssignableFrom<IFloatStreamingEffect>(twin).TakesFloat(true));
        SameAsTake(twin, (takeLeft, takeRight), Run(twin, carrierLeft, carrierRight, voiceLeft, voiceRight), "vocoder");
    }

    [Theory]
    [InlineData("mix=auto(0s:20, 1s:80)", 0)]
    [InlineData("level=auto(1:-16.8, 2:4.8)", 0)]
    [InlineData("mix=auto(1:90, 2:5);level=auto(0s:0, 0.5s:-20)", 0)]
    [InlineData("mix=auto(1:90, 2:5);level=auto(0s:0, 0.5s:-20)", 256)]   // cut in pieces: an approximation, the same curves
    public async Task The_convolution_with_values_that_move_is_the_build(string values, int partition)
    {
        BlockNode block = FloatEveryEffectTests.ExampleBlock("convolution");
        foreach (string v in values.Split(';'))
        {
            block.Parameters.RemoveAll(p => p.Name == v[..v.IndexOf('=')]);
            block.Parameters.Add(new Parameter(v[..v.IndexOf('=')], v[(v.IndexOf('=') + 1)..], 0));
        }

        float[] left = Voice(LongFrames, 220.3, 0), right = Voice(LongFrames, 220.3, 1);
        (float[] takeLeft, float[] takeRight) = Take(await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, LongRate) }, spectral: true), "out", "audio");
        Func<string, string> written = Reader(block);
        string Text(string name) => name == StreamingEffects.ConvolutionPartition && partition > 0
            ? partition.ToString(System.Globalization.CultureInfo.InvariantCulture) : written(name);
        ConvolutionImpulse impulse = ConvolutionImpulse.Load(FloatEveryEffectTests.ProjectFolder.Value, block, null, Text, LongRate, SampleMath.Of(Text));
        IStreamingEffect twin = StreamingEffects.Convolution(Text, impulse, 2, LongTiming, worker: false)!;
        SameAsTake(twin, (takeLeft, takeRight), Run(twin, left, right), "convolution " + values);
    }

    [Theory]
    [InlineData("low=auto(1:80, 3:900)")]
    [InlineData("high=auto(1:2000, 3:12000);width=auto(1:60, 3:280)")]
    [InlineData("shift=lfo(2, -12, 12);sibilance=auto(1:0, 3:100)")]
    [InlineData("mix=auto(1:100, 3:10)")]
    [InlineData("gain=auto(1:-30, 3:6);mix=55")]
    [InlineData("low=auto(1:80, 3:900);shift=auto(1:-5, 3:5);mix=auto(1:20, 3:90);gain=auto(1:0, 3:-12);bands=11")]
    public async Task The_vocoder_with_values_that_move_is_the_build(string values)
    {
        BlockNode block = Block("vocoder", [.. values.Split(';').Select(v => (v[..v.IndexOf('=')], v[(v.IndexOf('=') + 1)..]))]);
        float[] voiceLeft = Voice(LongFrames, 140.7, 0), voiceRight = Voice(LongFrames, 140.7, 2), carrierLeft = Voice(LongFrames, 220.3, 1), carrierRight = Voice(LongFrames, 220.3, 3);
        (float[] takeLeft, float[] takeRight) = Take(
            await BuildAsync(block, new()
            {
                ["modulator"] = FloatTake.Encode(voiceLeft, voiceRight, LongRate),
                ["carrier"] = FloatTake.Encode(carrierLeft, carrierRight, LongRate),
            }, spectral: true), "out", "audio");
        Func<string, string> text = Reader(block);
        VocoderInput measured = VocoderInput.Measure([voiceLeft, voiceRight], [carrierLeft, carrierRight], LongRate, text, 0, LongTiming);
        IStreamingEffect twin = StreamingEffects.Vocoder(text, measured, 2, LongTiming)!;
        Assert.True(twin.Exact);
        SameAsTake(twin, (takeLeft, takeRight), Run(twin, carrierLeft, carrierRight, voiceLeft, voiceRight), "vocoder " + values);
    }

    [Theory]
    [InlineData("peak", "")]
    [InlineData("loudness", "loudness -20")]
    public async Task The_normalize_with_its_measured_gain_gives_the_float_take_of_the_build(string mode, string extra)
    {
        BlockNode block = extra.Length == 0 ? Block("normalize", ("mode", mode)) : Block("normalize", ("mode", mode), ("loudness", "-20"));
        float[] left = Voice(LongFrames, 220.3, 0), right = Voice(LongFrames, 220.3, 1);
        (float[] takeLeft, float[] takeRight) = Take(await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, LongRate) }, spectral: true), "out", "audio");
        Func<string, string> text = Reader(block);
        NormalizeAnalysis analysis = StreamingEffects.Analyse([left, right], LongRate, SampleMath.Of(text));
        IStreamingEffect twin = StreamingEffects.Normalize(text, analysis, 2, LongTiming);
        Assert.NotEqual(left[LongFrames / 3], takeLeft[LongFrames / 3]);   // the gain really changes the sound
        SameAsTake(twin, (takeLeft, takeRight), Run(twin, left, right), "normalize " + mode);
    }

    [Fact]
    public async Task The_denoise_with_the_noise_floor_of_its_input_gives_the_float_take_of_the_build()
    {
        BlockNode block = FloatEveryEffectTests.ExampleBlock("denoise");
        Random noise = new(5);
        float[] Noisy(double phase) => [.. Voice(LongFrames, 220.3, phase).Select(v => v + (float)((noise.NextDouble() - 0.5) * 0.02))];   // sample-math-ok: test input
        float[] left = Noisy(0), right = Noisy(1);
        (float[] takeLeft, float[] takeRight) = Take(await BuildAsync(block, new() { ["in"] = FloatTake.Encode(left, right, LongRate) }, spectral: true), "out", "audio");
        Func<string, string> text = Reader(block);
        IStreamingEffect twin = StreamingEffects.Denoise(text, new DenoiseInput([left, right], LongRate), 2, LongTiming)!;
        Assert.True(Assert.IsAssignableFrom<IFloatStreamingEffect>(twin).TakesFloat(true));
        Assert.NotEqual(left[LongFrames / 3], takeLeft[LongFrames / 3]);   // the denoise really changes the sound
        SameAsTake(twin, (takeLeft, takeRight), Run(twin, left, right), "denoise");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_talkbox_gives_the_float_take_of_the_build(bool raw)
    {
        BlockNode block = raw ? Block("talkbox", ("level", "raw")) : Block("talkbox");
        float[] voiceLeft = Voice(LongFrames, 140.7, 0), voiceRight = Voice(LongFrames, 140.7, 2), carrierLeft = Voice(LongFrames, 220.3, 1), carrierRight = Voice(LongFrames, 220.3, 3);
        (float[] takeLeft, float[] takeRight) = Take(
            await BuildAsync(block, new()
            {
                ["modulator"] = FloatTake.Encode(voiceLeft, voiceRight, LongRate),
                ["in"] = FloatTake.Encode(carrierLeft, carrierRight, LongRate),
            }, spectral: true), "out", "audio");
        Func<string, string> text = Reader(block);
        float[] mono = [.. Enumerable.Range(0, LongFrames).Select(i => (float)(((double)voiceLeft[i] + voiceRight[i]) / 2))];
        IStreamingEffect twin = raw
            ? StreamingEffects.Create("talkbox", text, LongRate, 2, timing: LongTiming, keyed: true)!
            : StreamingEffects.TalkBoxMeasured(text, LongRate, 2, TalkBox.MatchGain(mono, LongRate), LongTiming)!;
        ((IKeyedStreamingEffect)twin).KeyFrames = LongFrames;
        Assert.True(twin.Exact);
        SameAsTake(twin, (takeLeft, takeRight), Run(twin, carrierLeft, carrierRight, voiceLeft, voiceRight), "talkbox");
    }

    [Theory]
    [InlineData("pitch", "semitones 3", false)]
    [InlineData("ringmod", "frequency 120 Hz", false)]
    [InlineData("stretch", "speed 150", true)]
    [InlineData("granular", "", true)]
    [InlineData("autotune", "", true)]
    public void An_approximation_of_pulse_keeps_the_float_path_of_its_16_bit_twin(string type, string values, bool pulse)
    {
        BlockNode block = Block(type, [.. values.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(v => (v.Split(' ')[0], string.Join(' ', v.Split(' ')[1..])))]);
        Func<string, string> text = Reader(block);
        IStreamingEffect Make() => (pulse
            ? StreamingEffects.PulseApproximation(type, text, LongRate, 2, LongTiming)
            : StreamingEffects.Create(type, text, LongRate, 2, timing: LongTiming, approximate: true))!;
        IFloatStreamingEffect floating = Assert.IsAssignableFrom<IFloatStreamingEffect>(Make());
        Assert.True(floating.TakesFloat(true));
        Assert.True(floating.GivesFloat);
        // the same input as 16-bit steps and as floats: the float path is the 16-bit one without its roundings (a few steps: the 16-bit twin rounds what it keeps)
        int frames = LongRate / 2;
        int[] steps = [.. Enumerable.Range(0, frames * 2).Select(i => (int)Math.Round(((8000 * Math.Sin(i * 0.0211)) + ((i * 7919 % 4000) - 2000))))]; // sample-math-ok: test input
        float[] floats = [.. steps.Select(v => v / 32768f)];
        IStreamingEffect sixteen = Make();
        for (int at = 0; at < frames; at += Chunk)
        {
            int n = Math.Min(Chunk, frames - at);
            sixteen.Process(steps.AsSpan(2 * at, 2 * n), n, at);
            floating.ProcessFloat(floats.AsSpan(2 * at, 2 * n), n, at);
        }

        double worst = Enumerable.Range(0, frames * 2).Max(i => Math.Abs((floats[i] * 32768.0) - steps[i]));
        Assert.True(worst <= 3.0, $"{type}: the float path differs from the 16-bit twin by {worst} steps");
        Assert.Contains(steps, v => v != 0);
    }
}
