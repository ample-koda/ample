using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The twins of the blocks that move the sound in time (Z63): the scratch with a look-ahead, the shift later as a delay line and the denoise from a noise floor
/// measured on its input take, each bit for bit against the engine's take, alone and in a branch the host builds; and a chain primed at a place (Z40, W66).
/// </summary>
public sealed class FuseTimeTwinTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Song = """
        composition "time twins" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        synth lead {
          from melody.notes -> notes
        }

        scratch scrub {
          from lead.audio -> audio
        }

        scratch pull {
          pattern x.b.f.c.-...x.b.|..r.x...
          depth 40 ms
          bars 1, 3, 4
          mix 70%
          from lead.audio -> audio
        }

        shift later {
          seconds 0.3
          from lead.audio -> audio
        }

        shift beat {
          beats 1.5
          from lead.audio -> audio
        }

        shift sooner {
          seconds -0.2
          from lead.audio -> audio
        }

        shift long {
          seconds -4.5
          from lead.audio -> audio
        }

        scratch swept {
          pattern x.b.f.c.-...r.b.
          depth auto(1:20, 3:90, 4:35.5)
          mix auto(1:100, 2:30, 4:85)
          from lead.audio -> audio
        }

        volume afterswept {
          gain -1
          from swept.audio -> audio
        }

        volume aftersooner {
          gain -1
          from sooner.audio -> audio
        }

        shift far {
          seconds 3
          from lead.audio -> audio
        }

        denoise clean {
          reduction 18
          sensitivity 70
          from lead.audio -> audio
        }

        denoise learnt {
          noise start
          learn 0.4
          learn_from 1.7
          reduction 30
          from lead.audio -> audio
        }

        import-audio hiss {
          file hiss.wav
        }

        mixer noisy {
          from lead.audio -> audio1
          from hiss.audio -> audio2
        }

        denoise hushed {
          reduction 18
          from noisy.audio -> audio
        }

        volume afterscrub {
          gain -3
          from scrub.audio -> audio
        }

        eq aftershift {
          low 4
          high -6
          from later.audio -> audio
        }

        volume afterclean {
          gain 2
          from clean.audio -> audio
        }

        delay echo {
          time 130
          feedback 55
          mix 60
          from lead.audio -> audio
        }

        limiter wall {
          ceiling -9
          lookahead 4
          release 80
          from echo.audio -> audio
        }

        master out {
          from wall.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-time-twins-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
        uint state = 99;
        short[] hiss = new short[8 * 44100];
        for (int i = 0; i < hiss.Length; i++)
        {
            state = (state * 1664525) + 1013904223;
            hiss[i] = (short)((int)(state >> 20) % 801 - 400);
        }

        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "hiss.wav"), Ample.Audio.Engine.Wav.Encode(hiss, 44100));
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("scrub")]   // the default pattern: a spin back reads four times the depth ahead
    [InlineData("pull")]   // every move, two groups, some bars only, a mix
    [InlineData("later")]   // the shift later by seconds: a delay line
    [InlineData("beat")]   // and by beats
    [InlineData("sooner")]   // earlier: read ahead
    [InlineData("swept")]   // a scratch whose depth and mix move
    [InlineData("clean")]   // the denoise from the quietest frames of the whole input
    [InlineData("learnt")]   // and from a marked stretch
    public async Task A_time_twin_gives_the_engines_samples(string block)
    {
        (short[][] input, int rate) = await TakeOf("lead");
        (short[][] expected, _) = await TakeOf(block);
        IStreamingEffect twin = Twin(block, input, rate);
        Assert.True(twin.Exact);
        if (block is "scrub") Assert.Equal((4 * 120 * rate / 1000) + 1, twin.LatencyFrames);
        short[][] got = Run(twin, input, withFrames: block != "beat");   // the beat case counts the frames itself
        Assert.Equal(expected[0].Length, got[0].Length);
        int firstDiff = Enumerable.Range(0, got[0].Length).FirstOrDefault(i => got[0][i] != expected[0][i] || got[1][i] != expected[^1][i], -1);
        Assert.True(firstDiff < 0, $"{block} differs from the build first at frame {firstDiff}");
        Assert.NotEqual(input[0], got[0]);   // it did something
    }

    [Theory]
    [InlineData("long", "more than four seconds earlier")]
    [InlineData("far", "more than two seconds")]
    public void A_shift_earlier_or_far_later_plays_from_its_take_and_says_why(string block, string reason)
    {
        FusePlan plan = FusePlan.For(Parse(), session!.Spec, block)!;
        Assert.Equal(block, plan.Source);
        Assert.Contains(reason, plan.Why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("afterscrub")]   // the scratch's look-ahead under a live volume
    [InlineData("afterswept")]
    [InlineData("aftersooner")]
    [InlineData("aftershift")]   // the delay line under an eq
    [InlineData("afterclean")]   // the host measures the denoise's input take and plays it live
    public async Task A_branch_with_a_time_twin_gives_the_builds_samples(string target)
    {
        AmpleDocument parsed = Parse();
        FusePlan plan = FusePlan.For(parsed, session!.Spec, target)!;
        Assert.Equal("lead", plan.Source);
        Assert.Equal(2, plan.Live.Count);
        (short[][] expected, int rate) = await TakeOf(target);
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, songPath, Song, parsed, plan, rate, 2, opened))!;
        try
        {
            int frames = expected[0].Length - voice.LatencyFrames;   // the last look-ahead frames need what comes after the take
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 480)
            {
                int n = Math.Min(480, frames - at);
                Assert.True(SpinWait.SpinUntil(() => ChainWait.Holds(voice, n), 5000), "the take did not read ahead");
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

    [Theory]
    [InlineData("scrub", 0.0, 2.28)]   // the whole state is the input of the last second: exact again after the warm-up
    [InlineData("pull", 0.0, 2.28)]
    [InlineData("swept", 0.0, 2.28)]
    [InlineData("sooner", 0.0, 2.28)]
    [InlineData("later", 0.0, 2.28)]
    [InlineData("clean", 0.0, 2.28)]   // the gains of a frame fall slowly and forget where they came from within 32 hops
    [InlineData("hushed", 0.0, 3.6)]   // and in the hiss after a note, where they are low and a cold start (all 1) would be heard
    [InlineData("wall", -51.0, 2.28)]   // Z40: a look-ahead limiter after a delay, within the bound measured for the warm-up (W66)
    public async Task A_chain_primed_at_a_place_lines_up_with_the_build_from_there(string block, double boundDb, double seconds)
    {
        // W66, Z40: the host starts a chain at a place with Prime (the takes seek back by the chain's memory, the chain runs there unheard); what is heard
        // from the first buffer on is the build from that frame, so the look-ahead of the scratch, the denoise and the limiter stays in line after a seek
        AmpleDocument doc = Parse();
        (short[][] expected, int rate) = await TakeOf(block);
        string below = block == "hushed" ? "noisy" : "lead";
        (short[][] lead, _) = await TakeOf(below);
        (WaveSource? source, _) = await session!.BuildBlockAsync(songPath, Song, below);
        using TakeStream take = new(new WaveFileReader(session.OpenBlockSound(source!, CancellationToken.None)), rate, 2, below);
        string[] chain = block == "wall" ? ["echo", "wall"] : [block];
        List<(string, IStreamingEffect, BlockMeter)> stages = [.. chain.Select(b => (b, Twin(b, lead, rate), new BlockMeter()))];
        int memory = chain.Max(b => StreamingEffects.MemoryOf(Block(b).Type, Reader(b), rate));
        FuseChainVoice voice = new(take, stages) { WarmUpFrames = Math.Min(2 * rate, memory) };
        int at = (int)(seconds * rate) + 7;   // not on a hop or a step
        Assert.True(voice.Prime(at), "the take gave its frames for the warm-up");
        Assert.Equal(at, voice.Position);
        Assert.Equal(at + voice.LatencyFrames, voice.Input.NextFrame());   // the look-ahead is read before anything is heard: the audio thread does not have to
        int window = rate;
        int[] heard = new int[window * 2];
        for (int done = 0; done < window;)
        {
            int n = Math.Min(480, window - done);
            Assert.True(SpinWait.SpinUntil(() => ChainWait.Holds(voice, n), 5000), "the take did not read ahead");
            Assert.Equal(n, voice.Pull(heard.AsSpan(done * 2, n * 2), n));
            done += n;
        }

        Assert.Equal(at, voice.Position - window);
        Assert.Equal(at + window, voice.NextFrame());   // where what comes out is, not how far the input has been read
        Assert.Equal(0, ((TakeInput)voice.Input).Padded);   // no frame of the window was silence for a take that was late (Z110)
        int diffs = Enumerable.Range(0, window).Count(i => heard[2 * i] != expected[0][at + i] || heard[(2 * i) + 1] != expected[^1][at + i]);
        double residual = Db(Rms([.. Enumerable.Range(0, window).Select(i => (short)Math.Clamp(heard[2 * i] - expected[0][at + i], -32768, 32767))])
            / Rms([.. expected[0].Skip(at).Take(window)]));
        output.WriteLine($"{block} primed at frame {at} (warm-up {voice.WarmUpFrames} frames): {diffs} frames differ, residual {residual:0.0} dB");
        if (boundDb == 0) Assert.Equal(0, diffs);
        else Assert.True(residual < boundDb, $"residual {residual:0.0} dB");
    }

    [Fact]
    public async Task A_chain_over_the_look_ahead_limit_is_made_again_with_its_lowest_blocks_from_their_take()
    {
        // Z38 (W8): the scratch reads half a second ahead, more than the 100 ms of the settings less the device's 10 ms; the restart plays it from its take
        // and keeps the volume above it live, and that chain gives the build's samples with no look-ahead (no audio device: the decision and the chain)
        AmpleDocument parsed = Parse();
        FusePlan plan = FusePlan.For(parsed, session!.Spec, "afterscrub")!;
        (short[][] lead, int rate) = await TakeOf("lead");
        int[] latencies = [.. plan.Live.Select(b => Twin(b, lead, rate).LatencyFrames)];
        (int cut, string reason) = FuseChainHost.OverBudget(plan, latencies, rate, 100, TimeSpan.FromMilliseconds(10))!.Value;
        Assert.Equal(1, cut);
        Assert.StartsWith("scrub and the blocks before it play from their take: its live chain needs 48", reason, StringComparison.Ordinal);
        Assert.Contains("more than the 90 ms", reason, StringComparison.Ordinal);
        FusePlan again = FuseSettings.Cut(plan, cut, reason);
        Assert.Equal("scrub", again.Source);
        Assert.Equal(["afterscrub"], again.Live);
        Assert.Null(FuseChainHost.OverBudget(plan, latencies, rate, 4000, TimeSpan.FromMilliseconds(10)));   // a limit of 4 s fits

        (short[][] expected, _) = await TakeOf("afterscrub");
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, songPath, Song, parsed, again, rate, 2, opened))!;
        try
        {
            Assert.Equal(0, voice.LatencyFrames);
            int frames = expected[0].Length;
            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 480)
            {
                int n = Math.Min(480, frames - at);
                Assert.True(SpinWait.SpinUntil(() => ChainWait.Holds(voice, n), 5000), "the take did not read ahead");
                Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[^1][i], -1);
            Assert.True(diff < 0, $"the chain made again differs from the build first at frame {diff}");
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public void A_song_that_plays_may_look_further_ahead_than_what_is_played_live()
    {
        // the scratch reads 481 ms ahead: a song keeps it live, a clip that is started by hand plays its take; neither limit changes the other
        AmpleDocument parsed = Parse();
        FusePlan Plan(bool song, FuseSettings settings) =>
            FuseChainHost.PlayedPlan(parsed, session!.Spec, "afterscrub", new FuseChainHost.Played(44100, 10) { Song = song }, settings)!.Plan;
        Assert.Contains("scrub", Plan(true, new FuseSettings()).Live);
        Assert.DoesNotContain("scrub", Plan(false, new FuseSettings()).Live);
        Assert.DoesNotContain("scrub", Plan(true, new FuseSettings { SongLatencyMs = 200 }).Live);
        FuseSettings apart = new() { SongLatencyMs = 200, MaxLatencyMs = 1000 };
        Assert.DoesNotContain("scrub", Plan(true, apart).Live);
        Assert.Contains("scrub", Plan(false, apart).Live);
        FuseSettings odd = new() { SongLatencyMs = double.NaN };
        odd.Normalize();
        Assert.Equal(2000, odd.SongLatencyMs);
    }

    [Fact]
    public void The_device_buffer_comes_off_the_limit_and_a_chain_with_nothing_left_plays_its_target_from_its_take()
    {
        // Z37, Z38: 4 ms of limiter fits in 20 ms, but not in the 3 ms that a device buffer of 17 ms leaves; the delay under it has no look-ahead
        FusePlan plan = FusePlan.For(Parse(), session!.Spec, "wall")!;
        Assert.Equal(["echo", "wall"], plan.Live);
        int[] latencies = [0, 4 * 44100 / 1000];
        Assert.Null(FuseChainHost.OverBudget(plan, latencies, 44100, 20, TimeSpan.Zero));
        (int cut, string reason) = FuseChainHost.OverBudget(plan, latencies, 44100, 20, TimeSpan.FromMilliseconds(17))!.Value;
        Assert.Equal(2, cut);
        Assert.StartsWith("wall and the blocks before it", reason, StringComparison.Ordinal);
        FusePlan again = FuseSettings.Cut(plan, cut, reason);
        Assert.Equal("wall", again.Source);
        Assert.Empty(again.Live);
    }

    [Theory]
    [InlineData(0L, 48000, 0.0)]
    [InlineData(48000L, 48000, 1.0)]
    [InlineData(66150L, 44100, 1.5)]
    [InlineData(-5L, 48000, 0.0)]   // never before the start
    [InlineData(100L, 0, 0.0)]   // no device yet
    public void The_transport_shows_the_fuse_position_in_seconds_of_the_device(long frames, int rate, double seconds)
    {
        // W13: the slider shows FuseChainVoice.Position by the device rate, and a release seeks to the frame its seconds start in
        Assert.Equal(seconds, FuseChainHost.SecondsOf(frames, rate), 9);
        if (frames >= 0 && rate > 0) Assert.Equal(frames, FuseChainHost.FrameOf(FuseChainHost.SecondsOf(frames, rate), rate));
    }

    [Theory]
    [InlineData(-1.0, 0L)]
    [InlineData(double.NaN, 0L)]
    [InlineData(double.PositiveInfinity, 0L)]
    [InlineData(2.99999, 143999L)]   // the frame the time is in, not the next one
    [InlineData(1e9, 86_400L * 48000)]   // a day at most
    public void A_seek_from_the_slider_goes_to_a_frame_of_the_take(double seconds, long frame) => Assert.Equal(frame, FuseChainHost.FrameOf(seconds, 48000));

    [Fact]
    public void The_plan_runs_the_time_blocks_live()
    {
        AmpleDocument doc = Parse();
        foreach (string block in new[] { "scrub", "later", "clean" })
        {
            FusePlan plan = FusePlan.For(doc, session!.Spec, block)!;
            Assert.Equal([block], plan.Live);
            Assert.Empty(plan.Approximate!);
        }

        Assert.True(StreamingEffects.WidensMono("shift", Reader("later")));   // the engine writes the shift's take as stereo
        Assert.Null(StreamingEffects.Create("scratch", Reader("scrub"), 48000, 2));   // without the song's clock there is no grid
    }

    // the twin of a block: the denoise from its measured input take, every other one from the factory with the song's clock
    private IStreamingEffect Twin(string block, short[][] input, int rate)
    {
        StreamTiming timing = FusePlan.TimingOf(Parse(), rate);
        BlockNode node = Block(block);
        if (node.Type == "denoise") return StreamingEffects.Denoise(Reader(block), new DenoiseInput(input, rate), 2, timing);
        return StreamingEffects.Create(node.Type, Reader(block), rate, 2, input.Length == 1, timing) ?? throw new InvalidOperationException("no twin for " + block);
    }

    // the twin fed the input in odd buffers (with the take frame of each, or counting itself), its look-ahead let out by silence after the take
    private static short[][] Run(IStreamingEffect twin, short[][] input, bool withFrames)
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

            if (withFrames) twin.Process(buffer, n, at);
            else twin.Process(buffer, n);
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
