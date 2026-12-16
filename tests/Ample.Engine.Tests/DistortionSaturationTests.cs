using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The distortion 2.0: <c>saturation { model density3 }</c> (and purestdrive, mackity, tube2, desk4, peaksonly) as a block: the build is the model of
/// <see cref="AirwindowsSaturation"/> rounded to 16 bits, the live twin gives the build's samples one for one (also in buffers of an odd size, mono, after a knob turns and
/// after its state was saved), the plain distortion is untouched and the language refuses what a model does not read.
/// </summary>
public sealed class DistortionSaturationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Rate = 44100;
    private const int Frames = 20000;

    private static string Song(string body) =>
        $"composition \"x\" {{ ample 1  tempo 120  master-seed 7 }}\n\ndistortion e {{\n{body}}}\n\nmaster out {{\n  from e.audio -> audio\n}}\n";

    private static (BlockNode Block, AmpleDocument Doc) Parse(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(body), EngineRig.Spec);
        return (doc.Blocks.Single(b => b.Name == "e"), doc);
    }

    private static StereoBuffer Input() => new(
        [.. Enumerable.Range(0, Frames).Select(i => (short)((i * 7919 % 40000) - 20000))],
        [.. Enumerable.Range(0, Frames).Select(i => (short)(((i * 104729 % 30000) - 15000) + ((i / 40 % 2) * 6000) - 3000))]);

    private static async Task<StereoBuffer> Build(BlockNode block, StereoBuffer input, bool mono = false)
    {
        Dictionary<string, byte[]> inputs = new() { ["in"] = mono ? Wav.Encode(input.Left, Rate) : StereoWav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["distortion"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "distortion").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return ChannelAudio.Decode(audio).Buffer;
    }

    private static Func<string, string> Reader(BlockNode block) =>
        name => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates["distortion"].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static IStreamingEffect? Twin(BlockNode block, int channels = 2) =>
        StreamingEffects.Create(
            "distortion", Reader(block), Rate, channels, channels < 2, Ample.Testing.TwinTimings.Sixteen(1, Frames, Rate, Rate),
            sections: new EffectSections(block.Sections, EngineRig.Spec.Templates["distortion"].Sections));

    public static TheoryData<string, string> Models => new()
    {
        { "density3", "  saturation { model density3 }\n  density3 { density 0.45  highpass 0.2  output 0.8  dry-wet 0.9 }\n" },
        { "purestdrive", "  saturation { model purestdrive }\n  purestdrive { drive 0.8 }\n" },
        { "mackity", "  saturation { model mackity }\n  mackity { in-trim 0.4  out-pad 0.9 }\n" },
        { "tube2", "  saturation { model tube2 }\n  tube2 { input 0.7  tube 0.6 }\n" },
        { "peaksonly", "  saturation { model peaksonly }\n" },
        { "desk4", "  saturation { model desk4 }\n  desk4 { overdrive 0.5  hi-choke 0.3  power-sag 0.4  frequency 0.6  output-trim 0.8  dry-wet 0.9 }\n" },
    };

    [Theory]
    [MemberData(nameof(Models))]
    public async Task The_build_is_the_model_rounded_to_16_bits(string model, string body)
    {
        (BlockNode block, AmpleDocument doc) = Parse(body);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        StereoBuffer input = Input(), built = await Build(block, input);
        double[] knobs = SynthPatchReaderKnobs(block);
        AirwindowsSaturation core = new(model, Rate, knobs);
        for (int i = 0; i < Frames; i++)
        {
            double l = input.Left[i] / 32768.0, r = input.Right[i] / 32768.0;
            core.Next(ref l, ref r);
            Assert.Equal(FixedAudio.Clip((long)Math.Round(l * 32768.0)), built.Left[i]);
            Assert.Equal(FixedAudio.Clip((long)Math.Round(r * 32768.0)), built.Right[i]);
        }
    }

    private static double[] SynthPatchReaderKnobs(BlockNode block) =>
        Ample.Audio.Voice.SynthPatchReader.ReadDistortion("e", block.Sections, EngineRig.Spec.Templates["distortion"].Sections).Knobs!;

    [Theory]
    [MemberData(nameof(Models))]
    public async Task The_live_twin_gives_the_builds_samples_in_buffers_of_an_odd_size(string model, string body)
    {
        (BlockNode block, _) = Parse(body);
        Assert.NotNull(model);
        StereoBuffer input = Input(), built = await Build(block, input);
        IStreamingEffect twin = Twin(block) ?? throw new InvalidOperationException("no twin");
        Assert.True(twin.Exact);
        int[] live = new int[Frames * 2];
        for (int i = 0; i < Frames; i++) (live[i * 2], live[(i * 2) + 1]) = (input.Left[i], input.Right[i]);
        for (int at = 0; at < Frames; at += 333) twin.Process(live.AsSpan(at * 2, Math.Min(333, Frames - at) * 2), Math.Min(333, Frames - at));
        for (int i = 0; i < Frames; i++)
        {
            Assert.Equal(built.Left[i], live[i * 2]);
            Assert.Equal(built.Right[i], live[(i * 2) + 1]);
        }
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task A_mono_chain_gives_the_builds_samples(string model, string body)
    {
        (BlockNode block, _) = Parse(body);
        Assert.NotNull(model);
        StereoBuffer input = Input(), built = await Build(block, input, mono: true);
        IStreamingEffect twin = Twin(block, 1) ?? throw new InvalidOperationException("no twin");
        int[] live = [.. input.Left.Select(s => (int)s)];
        for (int at = 0; at < Frames; at += 501) twin.Process(live.AsSpan(at, Math.Min(501, Frames - at)), Math.Min(501, Frames - at));
        for (int i = 0; i < Frames; i++) Assert.Equal(built.Left[i], live[i]);
    }

    [Fact]
    public void A_knob_that_turns_keeps_the_state_and_a_saved_state_continues_the_sound()
    {
        (BlockNode first, _) = Parse("  saturation { model mackity }\n  mackity { in-trim 0.4  out-pad 0.9 }\n");
        (BlockNode second, _) = Parse("  saturation { model mackity }\n  mackity { in-trim 0.6  out-pad 0.5 }\n");
        (BlockNode other, _) = Parse("  saturation { model tube2 }\n");
        StereoBuffer input = Input();
        int[] Frame(int from, int count) => [.. Enumerable.Range(from, count).SelectMany(i => new int[] { input.Left[i], input.Right[i] })];
        IStreamingEffect twin = Twin(first)!;
        int[] head = Frame(0, 4000);
        twin.Process(head, 4000);
        Assert.True(((IRetunableEffect)twin).TryRetune(Twin(second)!));
        Assert.False(((IRetunableEffect)twin).TryRetune(Twin(other)!), "another model is another shape");
        long[] saved = ((IStatefulEffect)twin).SaveState();
        int[] tail = Frame(4000, 4000);
        twin.Process(tail, 4000);
        // a twin made from the new values and given the saved state goes on with the same samples
        IStreamingEffect again = Twin(second)!;
        ((IStatefulEffect)again).RestoreState(saved);
        int[] tail2 = Frame(4000, 4000);
        again.Process(tail2, 4000);
        Assert.Equal(tail, tail2);
        // the turned knob was heard: a twin that never had the first values gives other samples on the same input after the same head
        IStreamingEffect cold = Twin(second)!;
        int[] tail3 = Frame(4000, 4000);
        cold.Process(tail3, 4000);
        Assert.NotEqual(tail, tail3);
    }

    [Fact]
    public async Task Model_ample_and_a_block_without_sections_are_the_plain_distortion()
    {
        (BlockNode plain, _) = Parse("  drive 18\n  mode soft\n  tone 7000 Hz\n  mix 60 %\n");
        (BlockNode ample, _) = Parse("  saturation { model ample }\n  drive 18\n  mode soft\n  tone 7000 Hz\n  mix 60 %\n");
        StereoBuffer input = Input();
        StereoBuffer a = await Build(plain, input), b = await Build(ample, input);
        Assert.Equal(a.Left, b.Left);
        Assert.Equal(a.Right, b.Right);
        Assert.NotEqual(input.Left, a.Left);
        int[] x = [.. input.Left.Take(2000).SelectMany(s => new int[] { s, s })], y = [.. x];
        Twin(plain)!.Process(x, 2000);
        Twin(ample)!.Process(y, 2000);
        Assert.Equal(x, y);
    }

    [Fact]
    public void The_language_refuses_what_a_model_does_not_read()
    {
        // AMP2106 (an option the chosen model does not read) is a warning since #2368; the rest of the errors stay errors
        static string[] Errors(string body) =>
            [.. Parse(body).Doc.Diagnostics.Where(d => d.Severity == Severity.Error || d.Code == "AMP2106").Select(d => d.Code)];
        Assert.Empty(Errors("  saturation { model tube2 }\n  tube2 { tube 0.9 }\n"));
        Assert.Contains("AMP2106", Errors("  saturation { model tube2 }\n  drive 12\n"));
        Assert.Contains("AMP2106", Errors("  saturation { model tube2 }\n  mackity { out-pad 0.5 }\n"));
        Assert.Contains("AMP2106", Errors("  tube2 { tube 0.9 }\n"));
        Assert.Empty(Errors("  saturation { model peaksonly }\n"));
        Assert.Contains("AMP2106", Errors("  saturation { model peaksonly }\n  drive 12\n"));
        Assert.Contains("AMP2106", Errors("  saturation { model peaksonly }\n  tube2 { tube 0.9 }\n"));
        Assert.Contains("AMP2106", Errors("  saturation { model ample }\n  density3 { density 0.5 }\n"));
    }

    [Fact]
    public void The_defaults_are_the_plugins_own()
    {
        Assert.Equal([0.0, 0.0, 1.0, 1.0], AirwindowsSaturation.Defaults("density3"));
        Assert.Equal([0.0], AirwindowsSaturation.Defaults("purestdrive"));
        Assert.Equal([0.1, 1.0], AirwindowsSaturation.Defaults("mackity"));
        Assert.Equal([0.5, 0.5], AirwindowsSaturation.Defaults("tube2"));
        Assert.Empty(AirwindowsSaturation.Defaults("peaksonly"));
        Assert.Equal([0.27, 0.18, 0.26, 0.54, 0.84, 1.0], AirwindowsSaturation.Defaults("desk4"));
        (BlockNode block, _) = Parse("  saturation { model density3 }\n");
        Assert.Equal(AirwindowsSaturation.Defaults("density3"), SynthPatchReaderKnobs(block));
    }

    /// <summary>Opt-in cost of the twins (AMPLE_TWIN_BENCH=1, Release): CPU seconds per second of audio and bytes allocated per second of audio, 10 s of stereo.</summary>
    [Theory]
    [Trait("Category", "Benchmark")]
    [MemberData(nameof(Models))]
    public void The_twin_cost_in_seconds_per_second_of_audio(string model, string body)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_TWIN_BENCH") != "1") return;
        const int seconds = 10, buffer = 480, runs = 5;
        (BlockNode block, _) = Parse(body);
        int[] input = new int[Rate * seconds * 2];
        for (int i = 0; i < input.Length; i++) input[i] = (int)(9000 * Math.Sin(i * 0.013)) + ((i * 7919 % 4000) - 2000);
        int[] work = new int[buffer * 2];
        double[] per = new double[runs];
        long bytes = 0;
        for (int run = -2; run < runs; run++)
        {
            IStreamingEffect twin = Twin(block) ?? throw new InvalidOperationException("no twin");
            long ticks = 0, before = GC.GetAllocatedBytesForCurrentThread();
            for (int at = 0; at + buffer <= Rate * seconds; at += buffer)
            {
                Array.Copy(input, at * 2, work, 0, buffer * 2);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                twin.Process(work, buffer, at);
                ticks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            }

            if (run < 0) continue;
            per[run] = ticks / (double)System.Diagnostics.Stopwatch.Frequency / seconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Array.Sort(per);
        string line = FormattableString.Invariant($"distortion\t{model}\t44100 Hz, buffer 480\t{per[runs / 2]:0.00000}\t{per[0]:0.00000}\t{per[^1]:0.00000}\t{bytes / (double)seconds:0}");
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("AMPLE_TWIN_BENCH_OUT") is { Length: > 0 } path) File.AppendAllText(path, line + Environment.NewLine);
    }
}
