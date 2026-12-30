using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The rest of the DSP side of Fuse (PR C): the exact twins of meter, fade, normalize (a cached gain, W30) and the neutral pitch and stretch, the approximate pitch
/// shift and its policy (W11, W29), the reasons a block plays from its take (W24, W29), the warm-up after a seek (W66) and the residual at another device rate (W62).
/// Each exact twin is compared bit for bit with the engine's take, as <see cref="StreamingTwinTests"/> does.
/// </summary>
public sealed class FuseDspTwinTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Song = """
        composition "dsp twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        synth lead {
          from melody.notes -> notes
        }

        meter look {
          from lead.audio -> audio
        }

        fade away {
          direction out
          start 2.5
          length 1.5
          shape exp
          from lead.audio -> audio
        }

        pan wide {
          pan 30
          from away.audio -> audio
        }

        normalize level {
          peak -3
          from lead.audio -> audio
        }

        normalize loud {
          mode loudness
          loudness -20
          from lead.audio -> audio
        }

        ringmod sung {
          follow notes
          ratio auto(1:0.5, 2:2)
          mix 80 %
          from lead.audio -> audio
          from melody.notes -> notes
        }

        normalize pushed {
          mode loudness
          loudness -9
          limit on
          from lead.audio -> audio
        }

        pitch same {
          semitones 0
          from lead.audio -> audio
        }

        stretch even {
          speed 100
          from lead.audio -> audio
        }

        pitch up {
          semitones 5
          from lead.audio -> audio
        }

        reverse back {
          from lead.audio -> audio
        }

        eq tone {
          low 6
          high -9
          from lead.audio -> audio
        }

        delay echo {
          time 130
          feedback 55
          mix 60
          from tone.audio -> audio
        }

        reverb room {
          size 70
          decay 70
          mix 40
          from echo.audio -> audio
        }

        bitcrusher crush {
          bits 6
          downsample 5
          mix 80
          from lead.audio -> audio
        }

        volume gain {
          gain -4
          from lead.audio -> audio
        }

        master out {
          from room.audio -> audio
        }
        """;

    private static readonly string[] WarmChain = ["echo", "room"];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-dsp-twins-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("look", "lead")]   // W30: the meter passes its sound on
    [InlineData("away", "lead")]   // W24: the fade block, a fade-out with a shape, per song sample
    [InlineData("wide", "away")]   // the fade's output is stereo: a pan after it uses the balance table
    [InlineData("same", "lead")]   // W29: a pitch of 0 and a speed of 100 leave the sound as it is
    [InlineData("even", "lead")]
    public Task An_exact_twin_gives_the_engines_samples(string block, string source) => AssertTwin(block, source, null);

    [Theory]
    [InlineData("level")]   // W30: the peak mode
    [InlineData("loud")]   // and the loudness mode (the integrated loudness of the whole input)
    [InlineData("pushed")]   // with limit on: the gain of the rounds of the build, and its limiter
    public async Task A_normalize_with_the_gain_measured_on_its_input_take_gives_the_engines_samples(string block)
    {
        (short[][] input, int rate) = await TakeOf("lead");
        await AssertTwin(block, "lead", text => StreamingEffects.Normalize(
            text, StreamingEffects.Analyse(input, rate, Ample.Audio.Engine.SampleMath.Legacy, text), 2, FusePlan.TimingOf(Parse(), rate)));
        Assert.Null(StreamingEffects.Create("normalize", Reader(block), rate, 2));   // without the analysis there is no twin
    }

    [Fact]
    public async Task A_ring_mod_that_follows_notes_gives_the_engines_samples_and_new_notes_make_the_tree_again()
    {
        AmpleDocument doc = Parse();
        FusePlan plan = FusePlan.For(doc, session!.Spec, "sung")!;
        Assert.Contains("sung", plan.Live);
        (_, int rate) = await TakeOf("lead");
        BlockNode sung = doc.Blocks.First(b => b.Name == "sung");
        Dictionary<string, NormalizeAnalysis> found = (await FuseChainHost.AnalysesAsync(session, songPath, Song, doc, plan))!;
        Assert.NotEqual(StreamingEffects.NoHeldNotes, found["sung"].RingNotes);
        StreamTiming timing = FusePlan.TimingOf(doc, rate);
        await AssertTwin("sung", "lead", text => FuseChainHost.MakeEffect(session.Spec, sung, text, rate, 2, false, timing, false, plan, found)!);
        Assert.Null(FuseChainHost.MakeEffect(session.Spec, sung, Reader("sung"), rate, 2, false, timing, false, plan, new Dictionary<string, NormalizeAnalysis>()));   // without its notes

        // the clip feeds the synth and the ring mod: the synth alone taking the new notes would leave the tone on the old ones
        (bool done, string why) = await FuseChainHost.RenoteAsync(session, songPath, Song, doc, plan, null!, ["melody"], rate);
        Assert.False(done);
        Assert.Contains("sung", why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_limiter_switched_on_while_the_song_plays_gets_a_live_twin()
    {
        (short[][] input, int rate) = await TakeOf("lead");
        AmpleDocument doc = Parse();
        BlockNode loud = doc.Blocks.First(b => b.Name == "loud");
        FusePlan plan = FusePlan.For(doc, session!.Spec, "loud")!;
        Func<string, string> plain = FuseParameters.Of(loud, session.Spec, Ample.Language.AmpleVersions.Of(doc));
        Func<string, string> limited = name => name == "limit" ? "on" : plain(name);
        Dictionary<string, NormalizeAnalysis> measured = new() { ["loud"] = StreamingEffects.Analyse(input, rate, Ample.Audio.Engine.SampleMath.Legacy, limited) };
        Assert.Equal(0, FuseChainHost.MakeEffect(session.Spec, loud, plain, rate, 2, false, FusePlan.TimingOf(doc, rate), false, plan, measured)!.LatencyFrames);
        IStreamingEffect twin = FuseChainHost.MakeEffect(session.Spec, loud, limited, rate, 2, false, FusePlan.TimingOf(doc, rate), false, plan, measured)!;
        Assert.True(twin.Exact);
        Assert.True(twin.LatencyFrames > 0);   // the look-ahead of the limiter
    }

    [Fact]
    public async Task A_pitch_shift_runs_live_only_as_an_approximation_and_keeps_level_and_pitch()
    {
        (short[][] input, int rate) = await TakeOf("lead");
        (short[][] expected, _) = await TakeOf("up");
        Assert.Null(StreamingEffects.Create("pitch", Reader("up"), rate, 2));
        IStreamingEffect twin = StreamingEffects.Create("pitch", Reader("up"), rate, 2, approximate: true)!;
        Assert.False(twin.Exact);
        short[][] got = Run(twin, input);
        double level = Db(Rms(got[0]) / Rms(expected[0]));
        // the period of the long C5 of bar 2 (a 4096-frame window in the middle of it), by the peak of the autocorrelation
        int mid = (int)(2.25 * rate);
        double ours = Period(got[0], mid, rate), built = Period(expected[0], mid, rate), dry = Period(input[0], mid, rate);
        output.WriteLine($"approximate pitch +5: level {level:0.00} dB against the build, period {ours:0.0} (build {built:0.0}, input {dry:0.0}) frames");
        Assert.InRange(level, -3, 3);
        Assert.InRange(ours / built, 0.97, 1.03);
        Assert.InRange(dry / ours, 1.30, 1.37);   // five semitones up is x1.335: the twin moved the pitch
    }

    [Fact]
    public void The_plan_marks_an_approximation_and_a_setting_can_refuse_it()
    {
        AmpleDocument doc = Parse();
        FusePlan near = FusePlan.For(doc, session!.Spec, "up")!;
        Assert.Equal(["up"], near.Live);
        Assert.Equal(["up"], near.Approximate);
        FusePlan refused = FusePlan.For(doc, session.Spec, "up", policy: new FusePolicy(ExactBlocks: ["up"]))!;
        Assert.Equal("up", refused.Source);
        Assert.Empty(refused.Live);
        Assert.Contains("approximations are off", refused.Why, StringComparison.Ordinal);
        Assert.Empty(FusePlan.For(doc, session.Spec, "up", policy: new FusePolicy(Approximations: false))!.Live);
        FusePlan exact = FusePlan.For(doc, session.Spec, "same")!;
        Assert.Equal(["same"], exact.Live);
        Assert.Empty(exact.Approximate!);
        Assert.Equal(["level"], FusePlan.For(doc, session.Spec, "level")!.Live);   // a normalize runs live from a measured gain
    }

    [Theory]
    [InlineData("pitch", "semitones auto(1:0, 2:30)", "bends its pitch")]   // W34: further than two octaves: the approximation cannot follow it
    [InlineData("stretch", "speed 80", "another speed")]
    [InlineData("granular", "", "anywhere in the whole input")]
    public void A_block_that_needs_the_whole_input_says_why_it_plays_from_its_take(string type, string line, string reason)
    {
        string song = $$"""
            composition "why" { ample 1  tempo 120  master-seed 7 }
            midi-clip melody at 1 for 1 {
              notes 1:0:1:60:110
            }
            synth lead {
              from melody.notes -> notes
            }
            {{type}} odd {
              {{line}}
              from lead.audio -> audio
            }
            """;
        AmpleDocument doc = session!.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);   // a song that is not read says nothing about a block
        FusePlan plan = FusePlan.For(doc, session.Spec, "odd")!;
        Assert.Equal("odd", plan.Source);
        Assert.Contains(reason, plan.Why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("gain -6", false)]
    [InlineData("gain auto(1:-12, 2:0)", false)]
    [InlineData("gain fadein(1, 1)", false)]
    [InlineData("gain1 auto(1:-12, 2:0)", false)]
    [InlineData("pan1 lfo(2, -20, 20)", false)]
    [InlineData("fader 60 %", false)]
    [InlineData("fader 42.19 %  fader-curve nectar", false)]
    [InlineData("fader auto(1:100, 2:0)", false)]
    [InlineData("fader lfo(2, 20, 100)", false)]
    [InlineData("fader fadeout(1, 1)", true)]     // the build refuses it
    [InlineData("gain1 fadein(1, 1)", true)]
    public void A_bus_with_a_curve_is_summed_live_and_only_what_the_build_refuses_plays_its_take(string line, bool take)
    {
        string song = $$"""
            composition "why" { ample 1  tempo 120 }
            midi-clip melody at 1 for 1 {
              notes 1:0:1:60:110
            }

            synth lead {
              from melody.notes -> notes
            }

            bus scene {
              {{line}}
              from lead.audio -> audio1
            }
            """;
        FusePlan plan = FusePlan.For(session!.Parse(song), session.Spec, "scene")!;
        string seen = $"source {plan.Source}, live [{string.Join(",", plan.Live)}], inputs {plan.Inputs?.Count}, why: {plan.Why}";
        Assert.True(take == plan.Why.Contains("Its take plays", StringComparison.Ordinal), seen);
        if (take) Assert.Equal("scene", plan.Source);
        else Assert.Equal(1, plan.Inputs?.Count);   // a plain gain: the bus sums its input live
    }

    [Theory]
    [InlineData("bus", "-6", "75 %", "linear", 12317)]      // 16423 * 24576 / 32768, as MixFaderTests
    [InlineData("bus", "0", "42.19 %", "nectar", 5735)]
    [InlineData("mixer", null, "75 %", "linear", 24576)]
    [InlineData("mixer", null, null, "nectar", 32768)]      // a curve alone changes nothing
    public void The_live_sum_folds_a_fixed_fader_into_the_gain_of_the_mix(string type, string? gain, string? fader, string curve, long expected)
    {
        Dictionary<string, string?> values = new() { ["gain"] = gain, ["fader"] = fader, ["fader-curve"] = curve };
        Assert.Equal(expected, Ample.Serendipity.Playback.MixSource.BusLevel(type, name => values.GetValueOrDefault(name)));
    }

    [Fact]
    public async Task A_bitcrusher_holds_on_the_builds_samples_after_a_seek()
    {
        // the hold counts from the take's start, so a twin that starts at a frame that is not on the hold grid holds the same samples as the build
        (short[][] input, int rate) = await TakeOf("lead");
        (short[][] expected, _) = await TakeOf("crush");
        IStreamingEffect twin = StreamingEffects.Create("bitcrusher", Reader("crush"), rate, 2, timing: FusePlan.TimingOf(Parse(), rate))!;
        int from = 12_347;   // not a multiple of 5
        int frames = input[0].Length - from;
        int[] buffer = new int[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            buffer[2 * f] = input[0][from + f];
            buffer[(2 * f) + 1] = input[^1][from + f];
        }

        twin.Process(buffer, frames, from);
        int start = (5 - (from % 5)) % 5;   // the first hold after the seek
        int diff = Enumerable.Range(start, frames - start).FirstOrDefault(f => buffer[2 * f] != expected[0][from + f], -1);
        Assert.True(diff < 0, $"differs from the build first at frame {from + diff}");
    }

    [Fact]
    public async Task A_chain_primed_at_a_place_before_it_plays_is_warm_from_its_first_buffer()
    {
        // W66: the host starts a chain at a place (play from here, the tree made again) with Prime: the warm-up runs off the audio thread, no silence
        AmpleDocument doc = Parse();
        (short[][] expected, int rate) = await TakeOf("room");
        (WaveSource? tone, _) = await session!.BuildBlockAsync(songPath, Song, "tone");
        using TakeStream source = new(new WaveFileReader(session.OpenBlockSound(tone!, CancellationToken.None)), rate, 2, "tone");
        StreamTiming timing = FusePlan.TimingOf(doc, rate);
        List<(string, IStreamingEffect, BlockMeter)> stages = [.. WarmChain.Select(b =>
            (b, StreamingEffects.Create(Block(b).Type, Reader(b), rate, 2, timing: timing)!, new BlockMeter()))];
        FuseChainVoice voice = new(source, stages) { WarmUpFrames = 2 * rate };
        int at = 3 * rate;
        Assert.True(voice.Prime(at), "the take gave its frames for the warm-up");
        Assert.False(voice.WarmingUp);
        int window = rate;
        int[] heard = new int[window * 2];
        for (int done = 0; done < window;)
        {
            Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the take did not read ahead");
            int n = Math.Min(480, window - done);
            Assert.Equal(n, voice.Pull(heard.AsSpan(done * 2, n * 2), n));   // heard from the first buffer on
            done += n;
        }

        double residual = Db(Rms([.. Enumerable.Range(0, window).Select(i => (short)Math.Clamp(heard[2 * i] - expected[0][at + i], -32768, 32767))])
            / Rms([.. expected[0].Skip(at).Take(window)]));
        output.WriteLine($"primed at bar 3: residual {residual:0.0} dB against the build");
        Assert.True(residual < -40, $"residual {residual:0.0} dB");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_seek_warms_the_echo_and_the_room_up_so_they_ring_as_in_the_build(bool warm)
    {
        // W66: after a seek the delay and the reverb run unheard from two seconds before the place, so the first second after it is close to the build
        AmpleDocument doc = Parse();
        (short[][] expected, int rate) = await TakeOf("room");
        (WaveSource? lead, _) = await session!.BuildBlockAsync(songPath, Song, "tone");
        using TakeStream source = new(new WaveFileReader(session.OpenBlockSound(lead!, CancellationToken.None)), rate, 2, "tone");
        StreamTiming timing = FusePlan.TimingOf(doc, rate);
        List<(string, IStreamingEffect, BlockMeter)> stages = [.. WarmChain.Select(b =>
            (b, StreamingEffects.Create(Block(b).Type, Reader(b), rate, 2, timing: timing)!, new BlockMeter()))];
        int memory = stages.Max(s => StreamingEffects.MemoryOf(Block(s.Item1).Type, Reader(s.Item1), rate));
        Assert.Equal(2 * rate, memory);   // a reverb remembers the longest
        FuseChainVoice voice = new(source, stages) { WarmUpFrames = warm ? memory : 0 };
        float[] scratch = new float[960];
        for (int i = 0; i < 10; i++)
        {
            Pump(source);
            voice.Render(scratch, 480);
        }

        int at = 3 * rate;   // bar 3, where the echo and the room are full of the notes before
        source.Seek(at);
        bool warmed = false;
        int window = rate;
        float[] heard = new float[window * 2];
        int done = 0;
        for (int guard = 0; guard < 20000 && done < window; guard++)
        {
            Pump(source);
            warmed |= voice.WarmingUp;
            float[] buffer = new float[960];
            voice.Render(buffer, 480);
            if (voice.WarmingUp || (done == 0 && buffer.All(v => v == 0))) continue;   // the warm-up is silent
            int n = Math.Min(480, window - done);
            Array.Copy(buffer, 0, heard, done * 2, n * 2);
            done += n;
        }

        Assert.Equal(warm, warmed);
        double residual = Db(Rms([.. Enumerable.Range(0, window).Select(i => (short)Math.Clamp(Math.Round(heard[2 * i] * 32768f) - expected[0][at + i], -32768, 32767))])
            / Rms([.. expected[0].Skip(at).Take(window)]));
        output.WriteLine($"after a seek to bar 3 ({(warm ? "warm-up of 2 s" : "no warm-up")}): residual {residual:0.0} dB against the build");
        if (warm) Assert.True(residual < -40, $"residual {residual:0.0} dB");
        else Assert.True(residual > -20, $"without the warm-up the room starts empty: {residual:0.0} dB");
    }

    [Theory]
    [InlineData("tone", "lead")]
    [InlineData("echo", "tone")]
    [InlineData("gain", "lead")]
    [InlineData("away", "lead")]
    public async Task At_another_device_rate_a_twin_is_close_to_the_resampled_build_and_says_it_is_not_exact(string block, string source)
    {
        // W62: the song renders at its rate, the device plays at another one (44.1 or 48 kHz); the twin runs on the resampled take and is compared with the resampled build
        (short[][] songIn, int rate) = await TakeOf(source);
        int device = rate == 44100 ? 48000 : 44100;
        StreamTiming timing = FusePlan.TimingOf(Parse(), device);
        IStreamingEffect twin = StreamingEffects.Create(Block(block).Type, Reader(block), device, 2, timing: timing)!;
        Assert.False(twin.Exact);
        short[][] input = await Resampled(source, device);
        short[][] expected = await Resampled(block, device);
        _ = songIn;
        short[][] got = Run(twin, input);
        int frames = Math.Min(got[0].Length, expected[0].Length) - 64;
        short[] diff = [.. Enumerable.Range(0, frames).Select(i => (short)Math.Clamp(got[0][i] - expected[0][i], -32768, 32767))];
        double residual = Db(Rms(diff) / Rms(expected[0][..frames]));
        output.WriteLine($"{block} at {device} Hz (song {rate} Hz): residual {residual:0.0} dB against the resampled build");
        Assert.True(residual < -40, $"residual {residual:0.0} dB");
    }

    [Theory]
    [InlineData("wide")]   // a mono take through the fade: the pan after it sees a stereo input, as in the engine (WidensMono)
    [InlineData("level")]   // the host measures the normalize's input take and plays it live (W30)
    public async Task A_chain_built_by_the_host_gives_the_builds_samples(string target)
    {
        AmpleDocument parsed = Parse();
        FusePlan plan = FusePlan.For(parsed, session!.Spec, target)!;
        Assert.Equal("lead", plan.Source);
        (short[][] expected, int rate) = await TakeOf(target);
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, songPath, Song, parsed, plan, rate, 2, opened))!;
        try
        {
            int frames = expected[0].Length;
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 480)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the take did not read ahead");
                int n = Math.Min(480, frames - at);
                Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            Assert.True(diff < 0, $"{target} differs from the build first at frame {diff}");
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    // the twin of a block (or the one a factory makes) fed the take of its source in odd buffers, compared with the block's take
    private async Task AssertTwin(string block, string source, Func<Func<string, string>, IStreamingEffect>? make)
    {
        (short[][] input, int rate) = await TakeOf(source);
        (short[][] expected, _) = await TakeOf(block);
        IStreamingEffect twin = make?.Invoke(Reader(block))
            ?? StreamingEffects.Create(Block(block).Type, Reader(block), rate, 2, input.Length == 1, FusePlan.TimingOf(Parse(), rate))
            ?? throw new InvalidOperationException("no twin for " + block);
        Assert.True(twin.Exact);
        short[][] got = Run(twin, input);
        Assert.Equal(expected[0].Length, got[0].Length);
        int firstDiff = Enumerable.Range(0, got[0].Length).FirstOrDefault(i => got[0][i] != expected[0][i], -1);
        Assert.True(firstDiff < 0, $"left differs first at frame {firstDiff}");
        Assert.Equal(expected[^1], got[1]);
    }

    private static short[][] Run(IStreamingEffect twin, short[][] input)
    {
        int frames = input[0].Length, latency = twin.LatencyFrames;
        int[] buffer = new int[2 * 377];
        short[] left = new short[frames], right = new short[frames];
        for (int at = 0; at < frames + latency; at += 377)
        {
            int n = Math.Min(377, frames + latency - at);
            for (int f = 0; f < n; f++)
            {
                buffer[2 * f] = at + f < frames ? input[0][at + f] : 0;
                buffer[(2 * f) + 1] = at + f < frames ? input[^1][at + f] : 0;
            }

            twin.Process(buffer, n, at);
            for (int f = 0; f < n; f++)
            {
                int to = at + f - latency;
                if (to < 0) continue;
                left[to] = (short)buffer[2 * f];
                right[to] = (short)buffer[(2 * f) + 1];
            }
        }

        return [left, right];
    }

    private async Task<short[][]> Resampled(string block, int rate)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, Song, block);
        Assert.True(sound is not null, message);
        using TakeStream take = new(new WaveFileReader(session.OpenBlockSound(sound!, CancellationToken.None)), rate, 2, block);
        int frames = (int)take.LengthFrames;
        short[] left = new short[frames], right = new short[frames];
        float[] buffer = new float[2 * 512];
        int done = 0;
        for (int guard = 0; guard < 1_000_000 && done < frames; guard++)
        {
            Pump(take);
            Array.Clear(buffer);
            int got = take.ReadAdd(buffer, Math.Min(512, frames - done));
            for (int f = 0; f < got; f++)
            {
                left[done + f] = (short)Math.Clamp(MathF.Round(buffer[2 * f] * 32768f), short.MinValue, short.MaxValue);
                right[done + f] = (short)Math.Clamp(MathF.Round(buffer[(2 * f) + 1] * 32768f), short.MinValue, short.MaxValue);
            }

            done += Math.Max(0, got);
            if (got <= 0 && take.Contiguous() == 0 && take.NextFrame() < 0 && done > 0 && guard > 1000) break;
        }

        return [left[..done], right[..done]];
    }

    private static void Pump(TakeStream take)
    {
        for (int i = 0; i < 64 && take.Contiguous() == 0; i++) take.Pump();
        take.Pump();
    }

    private AmpleDocument Parse() => session!.Parse(Song);

    private BlockNode Block(string name) => Parse().Blocks.Single(b => b.Name == name);

    private Func<string, string> Reader(string name) => FuseParameters.Of(Block(name), session!.Spec, Ample.Language.AmpleVersions.Of(Parse()));

    private static double Rms(short[] x) => Math.Sqrt(x.Sum(v => (double)v * v) / Math.Max(1, x.Length));

    private static double Db(double ratio) => 20 * Math.Log10(Math.Max(1e-12, ratio));

    private static double Period(short[] x, int from, int rate)
    {
        int best = 0;
        double top = double.MinValue;
        for (int lag = rate / 1000; lag <= rate / 400; lag++)   // 400 to 1000 Hz: C5 and F5, no octave below or above
        {
            double sum = 0;
            for (int i = 0; i < 4096; i++) sum += (double)x[from + i] * x[from + i + lag];
            if (sum > top)
            {
                top = sum;
                best = lag;
            }
        }

        return best;
    }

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
