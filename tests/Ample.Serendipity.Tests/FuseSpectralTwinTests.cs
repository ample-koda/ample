using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Testing;
using NAudio.Wave;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The twins of the spectral and joining blocks (W24, W28, W29, W34): the convolution with the engine's FFT blocks, the vocoder with its voice as a second
/// input and scales measured on its inputs' takes, the crossfade with its b beside the chain, the cut without a loop, a lone region-merge; each bit for bit
/// against the build's take, alone and in a branch the host builds; the pitch curve as an approximation with its measured level; the reasons of the rest.
/// </summary>
public sealed class FuseSpectralTwinTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Song = """
        composition "spectral twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        midi-clip chords at 1 for 4 {
          notes 1:0:4:48:90 1:0:4:55:90 3:0:4:53:90 3:0:4:57:90
        }

        synth lead {
          from melody.notes -> notes
        }

        synth pad {
          from chords.notes -> notes
        }

        pan left {
          pan -40
          from lead.audio -> audio
        }

        pan wide {
          pan 30
          from pad.audio -> audio
        }

        convolution room {
          file ir.wav
          length 0.5
          mix 45
          level -2
          predelay 20
          from left.audio -> audio
        }

        convolution plain {
          file ir.wav
          length 0.2
          normalize off
          mix 60
          from lead.audio -> audio
        }

        convolution hall {
          file ir.wav
          from lead.audio -> audio
        }

        vocoder robot {
          bands 16
          shift 3
          mix 80
          sibilance 50
          from left.audio -> modulator
          from wide.audio -> carrier
        }

        vocoder mute {
          from pad.audio -> carrier
        }

        crossfade swap {
          start 2
          length 1
          from lead.audio -> a
          from pad.audio -> b
        }

        crossfade early {
          start 0.4s
          length 1.5s
          shape lin
          from lead.audio -> a
          from pad.audio -> b
        }

        cut part {
          start 0.3s
          end 5s
          from lead.audio -> audio
        }

        cut head {
          first 3s
          from lead.audio -> audio
        }

        cut again {
          start 0.1s
          end 1s
          loop on
          from lead.audio -> audio
        }

        cut tail {
          last 2s
          from lead.audio -> audio
        }

        region-merge alone {
          from lead.audio -> body
        }

        pitch bend {
          semitones auto(1:0, 3:5, 4:-2)
          from lead.audio -> audio
        }

        volume afterroom {
          gain -3
          from room.audio -> audio
        }

        volume afterrobot {
          gain 2
          from robot.audio -> audio
        }

        eq afterswap {
          low 4
          high -6
          from swap.audio -> audio
        }

        volume afterpart {
          gain -1
          from part.audio -> audio
        }

        reverse back {
          from lead.audio -> audio
        }

        join row {
          from lead.audio -> audio1
          from pad.audio -> audio2
        }

        rewind spin {
          events at 2s scratch 0.5s back 1s
          from lead.audio -> audio
        }

        stretch slow {
          speed 80
          from lead.audio -> audio
        }

        granular grains {
          from lead.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-spectral-twins-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
        // a decaying noise of 0.3 s at the song's rate (a short room): its block is 16384 frames, under the live limit
        uint state = 5;
        short[] ir = new short[13230];
        for (int i = 0; i < ir.Length; i++)
        {
            state = (state * 1664525) + 1013904223;
            ir[i] = (short)(((int)(state >> 17) % 16001 - 8000) * (ir.Length - i) / ir.Length);
        }

        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "ir.wav"), Wav.Encode(ir, 44100));
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("room")]   // the engine's blocks of 16384 frames, a pre-delay, a mix and a level
    [InlineData("plain")]   // a shorter response, not normalized: blocks of 8192
    [InlineData("robot")]   // the voice as the second input, the scales measured on both takes
    [InlineData("swap")]   // a crossfade in bars
    [InlineData("early")]   // and in seconds, a straight line
    [InlineData("part")]   // a cut from 0.3 s: a look-ahead of the start
    [InlineData("head")]   // the first seconds: no look-ahead
    [InlineData("alone")]   // a region-merge with only its body passes it on
    public async Task A_twin_gives_the_engines_samples(string block)
    {
        (short[][] expected, int rate) = await TakeOf(block);
        (IStreamingEffect twin, short[][] main, short[][]? key) = await TwinOf(block, rate);
        Assert.True(twin.Exact);
        if (block is "room" or "robot") Assert.Equal(2, main.Length);   // a stereo input, so the twin is tested on two different channels
        short[][] got = Run(twin, main, key);
        // a crossfade without notes is as long as the block's bars (here 8, its inputs 4): the rest is silence, and a live chain plays as long as its source
        if (block is "swap" or "early") Assert.All(expected[0][got[0].Length..], v => Assert.Equal(0, v));
        else Assert.Equal(expected[0].Length, got[0].Length);
        int firstDiff = Enumerable.Range(0, got[0].Length).FirstOrDefault(i => got[0][i] != expected[0][i] || got[1][i] != expected[^1][i], -1);
        Assert.True(firstDiff < 0, $"{block} differs from the build first at frame {firstDiff}");
        if (block != "alone") Assert.NotEqual(main[0], got[0]);   // it did something
    }

    [Theory]
    [InlineData("afterroom", "lead", 3)]   // the host reads the impulse response and plays the convolution live (a stereo input: a pan before it)
    [InlineData("afterrobot", "pad", 3)]   // the host measures the voice and the carrier (both stereo), the voice runs as a key
    [InlineData("afterswap", "lead", 2)]   // b beside the chain
    [InlineData("afterpart", "part", 1)]   // a cut that begins later plays its sound ahead, in a chain of its own
    public async Task A_branch_with_a_spectral_twin_gives_the_builds_samples(string target, string source, int live)
    {
        AmpleDocument parsed = Parse();
        FusePlan plan = FusePlan.For(parsed, session!.Spec, target)!;
        Assert.Equal(source, plan.Source);
        Assert.Equal(live, plan.Live.Count);
        (short[][] expected, int rate) = await TakeOf(target);
        int length = (await TakeOf(source)).Channels[0].Length;
        List<Stream> opened = [];
        FuseChainVoice? made = await FuseChainHost.SubVoiceAsync(session, songPath, Song, parsed, plan, rate, 2, opened);
        Assert.True(made is not null, $"{target}: the branch could not be built (SubVoiceAsync gave null: a block without a twin, a take that is not there, or an analysis that failed)");
        FuseChainVoice voice = made;
        try
        {
            // the last look-ahead frames need what comes after the take; a crossfade is compared over its inputs (its take adds silence to its bars)
            int frames = Math.Min(expected[0].Length, length) - voice.LatencyFrames;
            int[] got = new int[frames * 2];
            bool waiting = FuseWorkers.BeginWait();   // the test pulls off the audio thread: a key ring is waited for, not padded with silence
            try
            {
                for (int at = 0; at < frames; at += 480)
                {
                    Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the take did not read ahead");
                    int n = Math.Min(480, frames - at);
                    Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
                }
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }

            long underruns = voice.Branches().Sum(r => r.Underruns);
            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            Assert.True(diff < 0, $"{target} differs from the build first at frame {diff} (ring underruns {underruns})");
            Assert.Equal(0, underruns);
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Theory]
    [InlineData(1, false, false)]   // an ample 1 song reads the legacy maths: the twin and the scales measured for it must both be legacy (#2732)
    [InlineData(2, false, false)]
    [InlineData(1, true, true)]     // the block says math exact in an old song: both exact
    [InlineData(3, false, true)]    // an ample 3 song reads math exact by itself
    public async Task The_vocoder_twin_takes_the_scales_that_were_measured_for_it_in_every_song_version(int ample, bool writeExact, bool exact)
    {
        string text = Song.Replace("composition \"spectral twins\" { ample 1 ", $"composition \"spectral twins\" {{ ample {ample} ", StringComparison.Ordinal);
        if (writeExact) text = text.Replace("sibilance 50\n", "sibilance 50\n          math exact\n", StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(text);
        Assert.Equal(ample, AmpleVersions.Of(parsed));
        BlockNode robot = parsed.Blocks.Single(b => b.Name == "robot");
        FusePlan plan = FusePlan.For(parsed, session.Spec, "afterrobot")!;
        Func<string, string> reader = FuseParameters.Of(robot, session.Spec, AmpleVersions.Of(parsed));
        Assert.Equal(exact ? MathReading.Exact : MathReading.Legacy, reader("math"));
        Dictionary<string, NormalizeAnalysis>? measured = await FuseChainHost.AnalysesAsync(session, songPath, text, parsed, plan);
        Assert.NotNull(measured);
        VocoderInput scales = measured["robot"].Vocoder!;
        Assert.Equal(exact, scales.Settings.Exact);                                  // the analysis measured in the song's maths
        Assert.Equal(Vocoder.Settings.Of(reader), scales.Settings);                  // ... the ones the twin is made with
        Assert.NotNull(StreamingEffects.Vocoder(reader, scales, 2));                 // so the twin accepts them
        List<Stream> opened = [];
        FuseChainVoice? voice = await FuseChainHost.SubVoiceAsync(session, songPath, text, parsed, plan, 44100, 2, opened);
        try { Assert.NotNull(voice); }
        finally
        {
            voice?.RetireAll();
            foreach (Stream stream in opened) stream.Dispose();
        }
    }

    [Theory]
    [InlineData("hall", "0.74 s")]   // the default length of 3 s: a block of up to six seconds
    [InlineData("mute", "no voice on its modulator")]
    [InlineData("slow", "drifts from the song")]
    [InlineData("grains", "anywhere in the whole input")]
    public void A_block_that_stays_on_its_take_says_why(string block, string reason)
    {
        FusePlan plan = FusePlan.For(Parse(), session!.Spec, block)!;
        Assert.Equal(block, plan.Source);
        Assert.Contains(reason, plan.Why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("again", "cut")]
    [InlineData("tail", "cut")]
    [InlineData("part", "cut")]
    [InlineData("back", "reverse")]
    [InlineData("spin", "rewind")]
    public void A_block_that_plays_its_input_in_another_order_is_live_with_a_chain_of_its_own_under_it(string block, string type)
    {
        FusePlan plan = FusePlan.For(Parse(), session!.Spec, block)!;
        Assert.Equal((block, type), (plan.Source, plan.Timed));
        Assert.Empty(plan.Why);
        Assert.Single(plan.Inputs!);
    }

    [Fact]
    public void The_plan_runs_the_spectral_blocks_live_and_counts_their_look_ahead()
    {
        AmpleDocument doc = Parse();
        foreach (string block in new[] { "room", "robot", "swap", "alone" })
        {
            FusePlan plan = FusePlan.For(doc, session!.Spec, block)!;
            Assert.Equal(block, plan.Live[^1]);   // the room and the robot hear a live pan first
            Assert.Empty(plan.Approximate!);
        }

        Assert.Equal("lead", FusePlan.For(doc, session!.Spec, "robot")!.Keys!["robot"].Source);   // the voice is a key branch (its pan live in it)
        Assert.Equal("pad", FusePlan.For(doc, session.Spec, "swap")!.Keys!["swap"].Source);   // so is b
        StreamTiming timing = FusePlan.TimingOf(doc, 44100);
        // W6: the budget counts the look-ahead of a measured block before it is made: the longest block its length allows, the frame of a denoise
        FusePlan room = FusePlan.For(doc, session.Spec, "room")!;
        Assert.Equal(65536, FuseBudget.Strategies(doc, session.Spec, room, "room", 44100)[0].LatencyFrames);   // two blocks: it runs on a worker
        Assert.Equal(2047, StreamingEffects.MeasuredLatency("denoise", _ => string.Empty, timing.SongRate));
        Assert.True(StreamingEffects.WidensMono("crossfade") && StreamingEffects.WidensMono("cut"));
    }

    [Fact]
    public async Task A_pitch_curve_runs_live_as_an_approximation_and_keeps_the_level()
    {
        // W34: the delay-line shifter of the constant shift, its speed following the curve; not the same samples, the level and the pitch close to the build
        AmpleDocument doc = Parse();
        FusePlan plan = FusePlan.For(doc, session!.Spec, "bend")!;
        Assert.Equal(["bend"], plan.Live);
        Assert.Equal(["bend"], plan.Approximate);
        (short[][] input, int rate) = await TakeOf("lead");
        (short[][] expected, _) = await TakeOf("bend");
        StreamTiming timing = FusePlan.TimingOf(doc, rate);
        Assert.Null(StreamingEffects.Create("pitch", Reader("bend"), rate, 2, timing: timing));
        IStreamingEffect twin = StreamingEffects.Create("pitch", Reader("bend"), rate, 2, timing: timing, approximate: true)!;
        Assert.False(twin.Exact);
        short[][] got = Run(twin, input, null);
        double level = Db(Rms(got[0]) / Rms(expected[0]));
        // the long C5 of bar 2 sits where the curve is at about 2.5 semitones up (bar 2 of the way from 0 at bar 1 to 5 at bar 3)
        int mid = (int)(2.25 * rate);
        double ours = Period(got[0], mid), built = Period(expected[0], mid), dry = Period(input[0], mid);
        double residual = Db(Rms([.. got[0].Zip(expected[0], (a, b) => (short)Math.Clamp(a - b, -32768, 32767))]) / Rms(expected[0]));
        output.WriteLine($"pitch curve: level {level:0.00} dB, residual {residual:0.0} dB, period {ours:0.0} (build {built:0.0}, input {dry:0.0}) frames");
        Assert.InRange(level, -3, 3);
        Assert.InRange(ours / built, 0.97, 1.03);
        Assert.InRange(dry / ours, 1.1, 1.25);   // about two and a half semitones up (x1.16): the twin followed the curve
    }

    [Fact]
    public async Task A_seek_finds_the_vocoders_noise_where_the_build_has_it()
    {
        // the hiss of the consonants is drawn twice a frame from the seed: a twin that starts at a frame jumps its noise there, so after the warm-up of the
        // band followers it is the build bit for bit (a noise from the seed would differ forever)
        (short[][] expected, int rate) = await TakeOf("robot");
        (IStreamingEffect twin, short[][] main, short[][]? key) = await TwinOf("robot", rate);
        int memory = StreamingEffects.MemoryOf("vocoder", Reader("robot"), rate);
        int at = (2 * rate) + 13, from = at - memory, window = rate / 2;
        int[] buffer = new int[2 * 401], keys = new int[2 * 401];
        int diffs = 0;
        for (int f = from; f < at + window; f += 401)
        {
            int n = Math.Min(401, at + window - f);
            for (int i = 0; i < n; i++)
            {
                buffer[2 * i] = main[0][f + i];
                buffer[(2 * i) + 1] = main[^1][f + i];
                keys[2 * i] = key![0][f + i];
                keys[(2 * i) + 1] = key[^1][f + i];
            }

            ((IKeyedStreamingEffect)twin).Process(buffer, keys, n, f);
            for (int i = 0; i < n; i++)
            {
                if (f + i >= at && (buffer[2 * i] != expected[0][f + i] || buffer[(2 * i) + 1] != expected[^1][f + i])) diffs++;
            }
        }

        output.WriteLine($"vocoder after a seek to frame {at} with {memory} frames of warm-up: {diffs} of {window} frames differ");
        Assert.Equal(0, diffs);
    }

    [Fact]
    public async Task The_audio_thread_does_not_allocate_through_the_spectral_twins()
    {
        // the convolution closes its blocks (also at the loop of the take), the vocoder and the crossfade hear their second input, the cut gates its frames
        (short[][] lead, int rate) = await TakeOf("lead");
        (IStreamingEffect room, _, _) = await TwinOf("room", rate);
        (IStreamingEffect robot, _, _) = await TwinOf("robot", rate);
        (IStreamingEffect swap, _, _) = await TwinOf("swap", rate);
        (IStreamingEffect part, _, _) = await TwinOf("part", rate);
        IStreamingEffect bend = StreamingEffects.Create("pitch", Reader("bend"), rate, 2, timing: FusePlan.TimingOf(Parse(), rate), approximate: true)!;
        byte[] wave = Wav.Encode(lead[0].AsSpan(0, rate * 2).ToArray(), rate);
        using TakeStream a = Loop(wave, rate), b = Loop(wave, rate), c = Loop(wave, rate);
        FuseChainVoice voiceKey = new(b, []), padKey = new(c, []);
        List<(string, IStreamingEffect, BlockMeter)> stages =
            [("room", room, new()), ("robot", robot, new()), ("swap", swap, new()), ("part", part, new()), ("bend", bend, new())];
        FuseChainVoice top = new(a, stages, keys: new Dictionary<string, FuseChainVoice> { ["robot"] = voiceKey, ["swap"] = padKey });
        top.SeekTo(4800);
        float[] buffer = new float[480 * 2];
        for (int i = 0; i < 300; i++)
        {
            foreach (TakeStream t in new[] { a, b, c }) t.Pump();
            Array.Clear(buffer);
            top.Render(buffer, 480);
        }

        string?[] windows = new string?[5];
        for (int w = 0; w < windows.Length; w++)
        {
            windows[w] = AudioThreadBytes.Steady(100, _ =>
            {
                Array.Clear(buffer);
                top.Render(buffer, 480);
            });
            foreach (TakeStream t in new[] { a, b, c }) t.Pump();
        }

        Assert.True(windows[^1] is null, "allocated per window: " + string.Join(", ", windows));
        Assert.True(windows.Count(x => x is not null) <= 1, "allocated per window: " + string.Join(", ", windows));
    }

    private static TakeStream Loop(byte[] wave, int rate)
    {
        TakeStream take = new(new WaveFileReader(new MemoryStream(wave)), rate, 2, "take");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    // the twin of a block with what the host would give it (the impulse response, the measured voice and carrier), its main input and its second one
    private async Task<(IStreamingEffect Twin, short[][] Main, short[][]? Key)> TwinOf(string block, int rate)
    {
        AmpleDocument doc = Parse();
        StreamTiming timing = FusePlan.TimingOf(doc, rate);
        BlockNode node = Block(block);
        string Below(string input) => node.Froms.Single(f => f.Input == input).Block;
        switch (node.Type)
        {
            case "convolution":
                {
                    ConvolutionImpulse impulse = ConvolutionImpulse.Load(session!.ProjectRoot, node, null, Reader(block), rate, SampleMath.Of(Reader(block)));
                    return (StreamingEffects.Convolution(Reader(block), impulse, 2, timing)!, (await TakeOf(Below("in"))).Channels, null);
                }

            case "vocoder":
                {
                    short[][] voice = (await TakeOf(Below("modulator"))).Channels, carrier = (await TakeOf(Below("carrier"))).Channels;
                    VocoderInput measured = VocoderInput.Measure(voice, carrier, rate, Reader(block), 0);   // an effect builds with seed 0
                    return (StreamingEffects.Vocoder(Reader(block), measured, 2, timing)!, carrier, voice);
                }

            case "crossfade":
                return (StreamingEffects.Create("crossfade", Reader(block), rate, 2, timing: timing, keyed: true)!, (await TakeOf(Below("a"))).Channels, (await TakeOf(Below("b"))).Channels);

            default:
                {
                    string input = node.Type == "region-merge" ? "body" : "in";
                    return (StreamingEffects.Create(node.Type, Reader(block), rate, 2, timing: timing)!, (await TakeOf(Below(input))).Channels, null);
                }
        }
    }

    // the twin fed its input (and its second input) in odd buffers with the take frame of each, its look-ahead let out by silence after the take
    private static short[][] Run(IStreamingEffect twin, short[][] input, short[][]? key)
    {
        int frames = input[0].Length, latency = twin.LatencyFrames;
        int[] buffer = new int[2 * 377], keys = new int[2 * 377];
        short[] left = new short[frames], right = new short[frames];
        for (int at = 0; at < frames + latency; at += 377)
        {
            int n = Math.Min(377, frames + latency - at);
            for (int f = 0; f < n; f++)
            {
                bool inside = at + f < frames;
                buffer[2 * f] = inside ? input[0][at + f] : 0;
                buffer[(2 * f) + 1] = inside ? input[^1][at + f] : 0;
                keys[2 * f] = key is not null && at + f < key[0].Length ? key[0][at + f] : 0;
                keys[(2 * f) + 1] = key is not null && at + f < key[0].Length ? key[^1][at + f] : 0;
            }

            if (twin is IKeyedStreamingEffect keyed && key is not null) keyed.Process(buffer, keys.AsSpan(0, n * 2), n, at);
            else twin.Process(buffer, n, at);
            for (int f = 0; f < n; f++)
            {
                int to = at + f - latency;
                if (to < 0 || to >= frames) continue;
                left[to] = (short)buffer[2 * f];
                right[to] = (short)buffer[(2 * f) + 1];
            }
        }

        return [left, right];
    }

    // the period of a tone around a place, by the peak of the autocorrelation in a window of 4096 frames (400 to 1000 Hz at the song rate: C5 and a little above)
    private static double Period(short[] x, int at)
    {
        double best = double.MinValue;
        int lag = 0;
        for (int l = 44; l <= 110; l++)
        {
            double sum = 0;
            for (int i = at; i < at + 4096; i++) sum += (double)x[i] * x[i + l];
            if (sum > best)
            {
                best = sum;
                lag = l;
            }
        }

        return lag;
    }

    private AmpleDocument Parse() => session!.Parse(Song);

    private BlockNode Block(string name) => Parse().Blocks.Single(b => b.Name == name);

    private Func<string, string> Reader(string name) => FuseParameters.Of(Block(name), session!.Spec, Ample.Language.AmpleVersions.Of(Parse()));

    private static double Rms(short[] x) => Math.Sqrt(x.Sum(v => (double)v * v) / Math.Max(1, x.Length));

    private static double Db(double ratio) => 20 * Math.Log10(Math.Max(1e-12, ratio));

    private async Task<(short[][] Channels, int Rate)> TakeOf(string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, Song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (2 * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) result[c][f] = BitConverter.ToInt16(bytes, ((f * channels) + c) * 2);
        }

        return (result, reader.WaveFormat.SampleRate);
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
