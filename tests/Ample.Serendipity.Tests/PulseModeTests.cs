using System.IO;
using System.Security.Cryptography;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Pulse, the third mode (plan/native-studio-fuse.md 1, plan/pulse/README.md): a song with live blocks, a take-only block whose take is in the cache and
/// one whose take is missing plays at once (nothing is rendered in the caller's time), the missing one plays silent and is built in the background, and
/// comes in on a bar line; Pulse writes nothing a Build would not write (the bytes of a later Build are the same); the mode choice offers Pulse.
/// </summary>
public sealed class PulseModeTests : IAsyncLifetime
{
    private const string Song = """
        composition "pulse" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        midi-clip low at 1 for 4 {
          notes 1:0:2:36:110 2:0:2:43:100 3:0:2:41:120 4:0:2:38:100
        }

        synth lead {
          from melody.notes -> notes
        }

        eq tone {
          low 6
          high -9
          from lead.audio -> audio
        }

        synth pad {
          wave saw
          from low.notes -> notes
        }

        pitch back {
          semitones auto(1:0, 2:30)
          from pad.audio -> audio
        }

        synth bell {
          wave square
          from melody.notes -> notes
        }

        pitch gone {
          semitones auto(1:0, 2:30)
          from bell.audio -> audio
        }

        mixer blend {
          inputs 3
          from tone.audio -> audio1
          from back.audio -> audio2
          from gone.audio -> audio3
        }

        master final {
          from blend.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-pulse-" + Guid.NewGuid().ToString("N"));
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
        TestFolders.DeleteWhenFree(folder);
        return Task.CompletedTask;
    }

    [Fact]
    public void The_mode_choice_offers_Pulse_beside_Build_and_Fuse()
    {
        Assert.Equal([PlayMode.Build, PlayMode.Fuse, PlayMode.Pulse], PlayModes.Available);
        Assert.Equal(PlayMode.Pulse, PlayModes.Of(fuse: false, pulse: true));
        Assert.Equal(PlayMode.Fuse, PlayModes.Of(fuse: true, pulse: false));
        Assert.Equal(PlayMode.Build, PlayModes.Of(fuse: false, pulse: false));
        string xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Serendipity", "MainWindow.xaml"));
        Assert.Contains("x:Name=\"PulseModeButton\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Click=\"ModeClick\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_song_with_live_cached_and_missing_takes_plays_at_once()
    {
        AmpleDocument parsed = session!.Parse(Song);
        int rate = FuseChainHost.ChainRate(parsed);
        (WaveSource? built, string why) = await session.BuildBlockAsync(songPath, Song, "back");   // the take-only block whose take is in the cache (a pitch over two octaves has no live form, W34)
        Assert.True(built is not null, why);
        Assert.Null(await session.CachedBlockAsync(songPath, Song, "gone"));   // the dry run renders nothing

        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        Assert.Equal(["tone"], plan.Inputs!["in1"].Live);   // live: the eq, fed by the synth that plays its notes
        Assert.Equal("back", plan.Inputs["in2"].Source);   // take-only blocks are sources
        Assert.Equal("gone", plan.Inputs["in3"].Source);

        Counting counted = new(session);
        PulseProject pulse = new(counted) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };
        string? landed = null;
        using SemaphoreSlim landing = new(0);
        pulse.Landed += b =>
        {
            landed = b;
            landing.Release();
        };
        pulse.Hold(true);   // as the host: no background build while the tree is made
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(pulse, songPath, Song, parsed, plan, rate, 2, opened))!;
        try
        {
            Assert.Equal(0, counted.Builds);   // nothing was rendered to start: the tree plays at once
            IReadOnlyDictionary<string, PulseTake> takes = pulse.States();
            Assert.Equal(PulseTake.Ready, takes["back"]);
            Assert.Equal(PulseTake.Rendering, takes["gone"]);
            Assert.Equal(1, pulse.Waiting);

            // the board says RENDER for the missing take, a take for the cached one, LIVE for the rest
            Dictionary<string, FuseKind> states = FuseChainHost.WithPulseTakes(
                FuseChainHost.StatesOf(plan, new HashSet<string>(), new Dictionary<string, string>()), takes);
            Assert.Equal(FuseKind.Rendering, states["gone"]);
            Assert.Equal(FuseKind.Cached, states["back"]);
            Assert.Equal(FuseKind.Realtime, states["tone"]);
            Assert.Equal(FuseKind.Realtime, states["lead"]);

            // it sounds (the live lead and the cached take) while the missing take is silent
            int[] got = new int[4410 * 2];
            bool waiting = FuseWorkers.BeginWait();
            try
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes did not read ahead");
                voice.Pull(got, 4410);
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }

            Assert.Contains(got, s => s != 0);

            pulse.Hold(false);   // the tree plays: the missing take is built in the background
            Assert.True(await landing.WaitAsync(TimeSpan.FromSeconds(60)), "the missing take was not built in the background");
            Assert.Equal("gone", landed);
            Assert.Equal(1, counted.Builds);
            Assert.NotNull(await session.CachedBlockAsync(songPath, Song, "gone"));
            Assert.Equal(PulseTake.Ready, pulse.States()["gone"]);
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public void A_take_that_lands_comes_in_on_the_next_bar_line()
    {
        // the hand-over the host uses when a take lands (Z44): the tree made again starts on the next bar line of the grid, the old one ends on that frame
        const int bar = 1000;
        StudioTransport.Start(0, bar);
        try
        {
            long line = StudioTransport.NextBarLine(1234);
            Assert.Equal(2000, line);
            QuantizedStart old = new(new Constant(0.25f), QuantizedStart.Now, 2);
            QuantizedStart next = new(new Constant(1f), line, 2);
            old.StopAt(line);
            float[] heard = new float[3000 * 2];
            for (long at = 0; at < 3000; at += 256)
            {
                int n = (int)Math.Min(256, 3000 - at);
                Span<float> buffer = heard.AsSpan((int)at * 2, n * 2);
                old.BufferStartsAt(at);
                next.BufferStartsAt(at);
                old.Render(buffer, n);
                next.Render(buffer, n);
            }

            Assert.Equal(0.25f, heard[(1999 * 2) + 1]);   // the silent tree of before (here a constant) up to the line
            Assert.Equal(1f, heard[2000 * 2]);   // the tree with the take from the line on, never both
            Assert.All(heard.Skip(2000 * 2), s => Assert.Equal(1f, s));
        }
        finally
        {
            StudioTransport.Stop();
        }
    }

    [Fact]
    public async Task A_later_Build_gives_the_same_bytes_after_Pulse()
    {
        // Pulse in this project: the dry runs and the background build of a missing take
        PulseProject pulse = new(session!);
        using SemaphoreSlim landing = new(0);
        pulse.Landed += _ => landing.Release();
        (WaveSource? silent, _) = await pulse.BuildBlockAsync(songPath, Song, "gone");
        Assert.StartsWith(PulseProject.SilentPrefix, silent!.DataId, StringComparison.Ordinal);
        Assert.True(await landing.WaitAsync(TimeSpan.FromSeconds(60)), "the background build did not land");
        string afterPulse = await MasterHash(session!);

        // a fresh project builds the same song without Pulse
        using StudioSession fresh = await StudioSession.OpenAsync(Path.Combine(folder, "fresh"), RepoRoot());
        Assert.Equal(await MasterHash(fresh), afterPulse);
    }

    [Fact]
    public async Task A_look_in_the_cache_is_answered_by_the_pass_of_the_text_not_by_a_dry_run_of_its_own()
    {
        const string song = """
            composition "looks" { ample 1  tempo 120  master-seed 7 }
            midi-clip n at 1 for 2 {
              notes 1:0:1:60:110
            }
            synth s {
              from n.notes -> notes
            }
            reverse r {
              from s.audio -> audio
            }
            """;
        (WaveSource? built, string message) = await session!.BuildBlockAsync(songPath, song, "r");   // a take in the cache
        Assert.True(built is not null, message);
        Looking looking = new(session);
        PulseProject pulse = new(looking);
        Task prepared = pulse.Prepare(songPath, song, FuseChainHost.NotesOf(session.Parse(song)));
        WaveSource? early = await pulse.CachedBlockAsync(songPath, song, "r");   // while the pass runs: not known yet, and no dry run of its own
        await prepared;
        WaveSource? found = await pulse.CachedBlockAsync(songPath, song, "r");   // from the pass
        Assert.True(early is null || early.DataId == built.DataId);   // the pass may have ended already
        Assert.Equal(built.DataId, found?.DataId);
        Assert.Equal(0, looking.Looks);
        WaveSource? other = await pulse.CachedBlockAsync(songPath, song + "\n", "r");   // another text has no pass: the project looks
        Assert.Equal(1, looking.Looks);
        Assert.Equal(built.DataId, other?.DataId);
    }

    [Fact]
    public async Task Background_builds_run_side_by_side_on_shares_of_one_budget()
    {
        const string song = """
            composition "side by side" { ample 1  tempo 120  master-seed 7 }
            midi-clip notes1 at 1 for 4 {
              notes 1:0:1:60:110
            }
            synth one {
              from notes1.notes -> notes
            }
            reverse r1 {
              from one.audio -> audio
            }
            reverse r2 {
              from one.audio -> audio
            }
            reverse r3 {
              from one.audio -> audio
            }
            """;
        SideBySide gated = new(session!);
        PulseProject pulse = new(gated);
        foreach (string block in new[] { "r1", "r2", "r3" }) _ = await pulse.BuildBlockAsync(songPath, song, block);
        int jobs = Math.Min(3, PulseProject.BackgroundJobs);
        Assert.True(PulseProject.BackgroundParallelism < 4 || jobs >= 2, "a budget of four cores or more runs two builds at once");
        Assert.True(SpinWait.SpinUntil(() => gated.Running == jobs, 10_000), $"{gated.Running} builds ran, {jobs} were expected");
        Assert.Equal(3, pulse.Waiting);   // the ones that build and the one that waits for a place
        gated.Go();
        Assert.True(SpinWait.SpinUntil(() => pulse.Waiting == 0, 10_000), "the queue did not empty");
        Assert.Equal(3, gated.Builds);
        Assert.Equal(jobs, gated.Most);   // never more at once than the budget has places for
        Assert.All(gated.Shares, s => Assert.Equal(Math.Max(1, PulseProject.BackgroundParallelism / PulseProject.BackgroundJobs), s));
        Assert.True(gated.Shares.Sum() / 3 * jobs <= Math.Max(jobs, PulseProject.BackgroundParallelism), "the shares together are over the budget");
    }

    [Fact]
    public async Task A_build_of_an_older_text_that_still_runs_keeps_its_place_in_the_budget()
    {
        // review of #3630: the build of the newer text took the entry of the older one, so the older one was not counted while it ran
        const string song = """
            composition "older" { ample 1  tempo 120  master-seed 7 }
            midi-clip notes1 at 1 for 4 {
              notes 1:0:1:60:110
            }
            synth one {
              from notes1.notes -> notes
            }
            reverse r1 {
              from one.audio -> audio
            }
            reverse r2 {
              from one.audio -> audio
            }
            """;
        SideBySide gated = new(session!) { Deaf = true };
        PulseProject pulse = new(gated);
        int budget = PulseProject.BackgroundParallelism;
        PulseProject.BackgroundParallelism = 4;   // two builds at once
        try
        {
            _ = await pulse.BuildBlockAsync(songPath, song, "r1");
            Assert.True(SpinWait.SpinUntil(() => gated.Running == 1, 10_000), "the first build did not start");
            string newer = song + "\n";
            foreach (string block in new[] { "r1", "r2" }) _ = await pulse.BuildBlockAsync(songPath, newer, block);
            Assert.True(SpinWait.SpinUntil(() => gated.Running == 2, 10_000), $"{gated.Running} builds ran, 2 were expected");
            gated.Go();
            Assert.True(SpinWait.SpinUntil(() => pulse.Waiting == 0 && gated.Running == 0, 10_000), "the queue did not empty");
        }
        finally
        {
            gated.Go();
            PulseProject.BackgroundParallelism = budget;
        }

        Assert.Equal(3, gated.Builds);
        Assert.Equal(2, gated.Most);
    }

    [Fact]
    public async Task While_the_live_tree_is_behind_the_background_builds_run_one_at_a_time_on_one_core()
    {
        // making room (owner, 2026-12-17): while a ring missed its reader a moment ago (the red time), one build at a time on one core
        const string song = """
            composition "room" { ample 1  tempo 120  master-seed 7 }
            midi-clip notes1 at 1 for 4 {
              notes 1:0:1:60:110
            }
            synth one {
              from notes1.notes -> notes
            }
            reverse r1 {
              from one.audio -> audio
            }
            reverse r2 {
              from one.audio -> audio
            }
            """;
        SideBySide gated = new(session!);
        PulseProject pulse = new(gated);
        int budget = PulseProject.BackgroundParallelism;
        PulseProject.BackgroundParallelism = 8;   // room for four builds at once, so one at a time is the rule and not the machine
        FuseWorkers.Pressed = true;
        try
        {
            foreach (string block in new[] { "r1", "r2" }) _ = await pulse.BuildBlockAsync(songPath, song, block);
            Assert.True(SpinWait.SpinUntil(() => gated.Running == 1, 10_000), $"{gated.Running} builds ran");
            gated.Go();
            Assert.True(SpinWait.SpinUntil(() => pulse.Waiting == 0, 10_000), "the queue did not empty");
        }
        finally
        {
            FuseWorkers.Pressed = false;
            PulseProject.BackgroundParallelism = budget;
        }

        Assert.Equal(1, gated.Most);
        Assert.All(gated.Shares, s => Assert.Equal(1, s));
    }

    [Fact]
    public async Task Background_builds_go_nearest_the_playhead_and_smallest_first()
    {
        const string song = """
            composition "order" { ample 1  tempo 120  master-seed 7 }
            midi-clip early at 1 for 4 {
              notes 1:0:1:60:110
            }
            midi-clip late at 9 for 4 {
              notes 1:0:1:60:110
            }
            synth a {
              from early.notes -> notes
            }
            eq a2 {
              from a.audio -> audio
            }
            reverse big {
              from a2.audio -> audio
            }
            synth b {
              from early.notes -> notes
            }
            reverse small {
              from b.audio -> audio
            }
            synth c {
              from late.notes -> notes
            }
            reverse later {
              from c.audio -> audio
            }
            """;
        AmpleDocument parsed = session!.Parse(song);
        Assert.Equal((9, 3), PulseProject.Reach(parsed, "later"));
        Assert.Equal((1, 4), PulseProject.Reach(parsed, "big"));
        Held held = new(session);
        PulseProject pulse = new(held);
        pulse.Hold(true);
        foreach (string block in new[] { "later", "big", "small" }) _ = await pulse.BuildBlockAsync(songPath, song, block);
        Assert.Equal(["small", "big", "later"], pulse.Queue());   // from the start: what sounds at bar 1, the smallest first, then bar 9

        pulse.Playhead = () => 8L * FusePlan.TimingOf(parsed, 44100).SamplesPerBar;   // at bar 9: what sounds now comes first, the one at bar 9 too
        _ = await pulse.BuildBlockAsync(songPath, song + "\n", "big");   // another text: the builds of the old one are dropped
        _ = await pulse.BuildBlockAsync(songPath, song + "\n", "later");
        Assert.Equal(["later", "big"], pulse.Queue());
        Assert.Equal(0, held.Builds);
    }

    [Fact]
    public void Autotune_and_granular_run_live_as_approximations_in_Pulse_only()
    {
        const string song = """
            composition "approx" { ample 1  tempo 120  master-seed 7 }
            midi-clip m at 1 for 4 {
              notes 1:0:4:57:110
            }
            synth voice {
              from m.notes -> notes
            }
            autotune tuned {
              key "A minor"
              method spectral
              from voice.audio -> audio
            }
            granular cloud {
              from tuned.audio -> audio
            }
            master final {
              from cloud.audio -> audio
            }
            """;
        AmpleDocument parsed = session!.Parse(song);
        FusePlan fuse = FusePlan.For(parsed, session.Spec, "final")!;
        Assert.DoesNotContain("tuned", fuse.Live);
        Assert.DoesNotContain("cloud", fuse.Live);
        FusePlan pulse = FusePlan.For(parsed, session.Spec, "final", policy: FusePolicy.Default with { Pulse = true })!;
        Assert.Equal(["tuned", "cloud", "final"], pulse.Live);   // the voice plays live from its notes, the master as its twin
        Assert.Equal("voice", pulse.Source);
        Assert.Equal(["cloud", "tuned"], pulse.Approximate!.Order(StringComparer.Ordinal));
        FusePlan refused = FusePlan.For(parsed, session.Spec, "final", policy: new FusePolicy(Approximations: false, Pulse: true))!;
        Assert.DoesNotContain("tuned", refused.Live);   // approximations off: the take, as in Fuse
    }

    [Fact]
    public void The_live_autotune_pulls_a_detuned_voice_to_the_scale()
    {
        const int rate = 44100;
        Func<string, string> values = n => n switch { "key" => "A minor", "speed" => "0", "amount" => "100%", _ => string.Empty };
        IStreamingEffect tune = StreamingEffects.PulseApproximation("autotune", values, rate, 1)!;
        Assert.False(tune.Exact);
        double hz = 440 * Math.Pow(2, 0.4 / 12);   // 0.4 semitone sharp of A4
        int frames = rate * 2;
        int[] x = new int[frames];
        for (int i = 0; i < frames; i++) x[i] = (int)(12000 * Math.Sin(2 * Math.PI * hz * i / rate));
        for (int at = 0; at < frames; at += 512) tune.Process(x.AsSpan(at, Math.Min(512, frames - at)), Math.Min(512, frames - at));
        double heard = Frequency(x.AsSpan(rate, rate), rate);
        Assert.InRange(heard, 436, 444);   // A4, not 450 Hz
        double untouched = Frequency(Sine(hz, rate, rate), rate);
        Assert.InRange(untouched, hz - 2, hz + 2);   // the measure itself: the sharp tone measures sharp
    }

    [Fact]
    public void The_live_granular_keeps_the_level_of_its_input()
    {
        const int rate = 44100;
        IStreamingEffect cloud = StreamingEffects.PulseApproximation("granular", _ => string.Empty, rate, 1)!;
        int frames = rate * 2;
        int[] x = Sine(220, rate, frames);
        double input = Rms(x.AsSpan(rate));
        for (int at = 0; at < frames; at += 480) cloud.Process(x.AsSpan(at, Math.Min(480, frames - at)), Math.Min(480, frames - at));
        double output = Rms(x.AsSpan(rate));
        Assert.InRange(output / input, 0.3, 3.0);   // grains of the recent input, the gain of Build: the same order of level
        Assert.InRange(cloud.LatencyFrames, 1, rate / 20);
    }

    private const string Placed = """
        composition "placed" { ample 1  tempo 120  master-seed 7 }

        midi-clip early at 1 for 8 {
          notes 1:0:1:60:110 3:0:2:64:100 6:0:1:67:100 8:0:1:62:90
        }

        midi-clip late at 5 for 4 {
          notes 1:0:1:72:110 2:2:1:76:100 4:0:2:79:120
        }

        synth lead {
          from early.notes -> notes
        }

        midi-clip mid at 3 for 2 {
          notes 1:0:1:67:100 2:2:1:69:90
        }

        synth chime at 3 for 2 {
          wave triangle
          from mid.notes -> notes
        }

        synth bell at 5 for 4 {
          wave square
          from late.notes -> notes
        }

        chorus wide {
          from bell.audio -> audio
        }

        volume soft {
          gain -4
          from wide.audio -> audio
        }

        pitch back {
          semitones auto(1:0, 2:30)
          from lead.audio -> audio
        }

        mixer blend {
          inputs 4
          from lead.audio -> audio1
          from soft.audio -> audio2
          from back.audio -> audio3
          from chime.audio -> audio4
        }

        master final {
          from blend.audio -> audio
        }
        """;

    [Fact]
    public async Task A_block_placed_at_bar_5_is_silent_before_it_and_the_tree_is_the_build()
    {
        AmpleDocument parsed = session!.Parse(Placed);
        int rate = FuseChainHost.ChainRate(parsed);
        short[][] expected = await TakeOf(Placed, "final");   // builds every take, so Pulse finds them all in its one pass
        PulseProject pulse = Pulse(parsed, rate);
        await pulse.Prepare(songPath, Placed, FuseChainHost.NotesOf(parsed));
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        Assert.Equal(5, plan.Inputs!["in2"].PlacedBar);   // the build places the bell's chain at bar 5
        Assert.Equal("bell", plan.Inputs["in2"].Source);   // placed once where its notes start: it plays live from its notes
        Assert.True(plan.Inputs["in1"].PlacedBar <= 1);
        Assert.Equal(3, plan.Inputs["in4"].PlacedBar);   // an input with a part of its own joins the live sum, placed
        int[] got = await PullAsync(pulse, parsed, plan, rate, 0, expected[0].Length);
        Assert.All(pulse.States().Values, s => Assert.Equal(PulseTake.Ready, s));
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        int diff = FirstDiff(got, expected, 0);
        Assert.True(diff < 0, $"Pulse differs from the build first at frame {diff} (bar {(diff / spb) + 1})");
    }

    [Fact]
    public async Task With_takes_float_the_float_mixer_volume_and_master_of_the_Pulse_tree_are_the_build()
    {
        // the same tree under ample 2 with takes float: the volume after a 16-bit chorus, the mixer of a take, live and placed inputs and the master run live in float
        string song = Placed.Replace("{ ample 1 ", "{ ample 2  takes float ", StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        short[][] expected = await TakeOf(song, "final");
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        // ample 2 has the master's tail on: the block's take runs over every tail bar, the song's take is cut where it is quiet (BuildEngine.TailCutAsync)
        long songEnd = (long)FuseChainHost.SongBars(parsed) * spb;
        Assert.Equal(songEnd + ((long)Ample.Audio.Engine.MasterTail.Bars(rate, spb) * spb), expected[0].Length);
        int cut = (int)Ample.Audio.Engine.MasterTail.End(expected, songEnd, rate);
        expected = [.. expected.Select(c => c[..cut])];
        PulseProject pulse = Pulse(parsed, rate);
        await pulse.Prepare(songPath, song, FuseChainHost.NotesOf(parsed));
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);
        Assert.Equal("blend", plan.Source);   // the live sum
        Assert.Contains("soft", plan.AllLive());
        int[] got = await PullAsync(pulse, parsed, plan, rate, 0, expected[0].Length, song);
        Assert.All(pulse.States().Values, s => Assert.Equal(PulseTake.Ready, s));

        // the master looks 5 ms ahead: in its last look-ahead the build sees silence, the live take the start of its next lap
        int seam = expected[0].Length - Ample.Audio.Engine.FloatMaster.LookFrames(rate);
        int diff = FirstDiff(got[..(seam * 2)], expected, 0);
        Assert.True(diff < 0, $"Pulse differs from the build first at frame {diff} (bar {(diff / spb) + 1})");
    }

    [Fact]
    public async Task A_missing_take_that_lands_comes_in_and_the_tree_is_the_build_from_the_bar_line()
    {
        AmpleDocument parsed = session!.Parse(Placed);
        int rate = FuseChainHost.ChainRate(parsed);
        PulseProject pulse = Pulse(parsed, rate);
        string? landed = null;
        using SemaphoreSlim landing = new(0);
        pulse.Landed += b =>
        {
            landed = b;
            landing.Release();
        };
        pulse.Hold(true);
        await pulse.Prepare(songPath, Placed, FuseChainHost.NotesOf(parsed));   // an empty cache: only the notes are made
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        int[] before = await PullAsync(pulse, parsed, plan, rate, 0, spb);
        Assert.Equal(PulseTake.Rendering, pulse.States()["back"]);   // the pitch plays silent while it is built
        Assert.Contains(before, s => s != 0);   // the live lead sounds at once
        pulse.Hold(false);
        Assert.True(await landing.WaitAsync(TimeSpan.FromSeconds(60)), "the missing take was not built");
        Assert.Equal("back", landed);

        // the tree made again comes in on a bar line (here bar 3): from there it is the build's master, frame for frame
        short[][] expected = await TakeOf(Placed, "final");
        long line = 2L * spb;
        int[] after = await PullAsync(pulse, parsed, plan, rate, line, expected[0].Length - (int)line);
        Assert.Equal(PulseTake.Ready, pulse.States()["back"]);
        int diff = FirstDiff(after, expected, (int)line);
        Assert.True(diff < 0, $"after the bar line Pulse differs from the build first at frame {diff + line}");
    }

    // a filter whose cutoff reads a follow and a curve, and a volume whose gain reads the follow (Transcendence's bass, acid and duck, 2026-12-16)
    private const string Controlled = """
        composition "controlled" { ample 1  tempo 120  master-seed 7 }

        midi-clip n at 1 for 4 {
          notes 1:0:1:48:110 1:2:1:55:90 2:0:2:51:100 3:1:1:43:120 4:0:1:48:80
        }

        synth s {
          wave saw
          from n.notes -> notes
        }

        follow env {
          attack 1 ms
          release 30 ms
          normalize on
          from s.audio -> audio
        }

        curve sweep {
          value auto(1:0, 2:300, 3:900, 4:100)
        }

        filter lp {
          type lowpass
          slope 24
          resonance 40 %
          cutoff 150 Hz + 2600 * sweep.level + 1700 * env.level
          from s.audio -> audio
        }

        volume duck {
          gain -9 dB * env.level
          from lp.audio -> audio
        }

        master final {
          from duck.audio -> audio
        }
        """;

    [Theory]
    [InlineData(0, true, null)]
    [InlineData(2, true, null)]
    [InlineData(2, false, null)]
    [InlineData(2, true, "-3 dB")]
    [InlineData(2, false, "auto(1:-9, 3:0, 4:-6)")]
    public async Task A_filter_and_a_volume_that_read_controls_play_live_and_are_the_build(int fromBar, bool cutoff, string? gain)
    {
        string song = Controlled;
        if (!cutoff) song = song.Replace("150 Hz + 2600 * sweep.level + 1700 * env.level", "700 Hz", StringComparison.Ordinal);
        if (gain is not null) song = song.Replace("-9 dB * env.level", gain, StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        short[][] expected = await TakeOf(song, "final");   // builds every take, the controls' too
        PulseProject pulse = Pulse(parsed, rate);
        await pulse.Prepare(songPath, song, FuseChainHost.NotesOf(parsed));
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        Assert.Contains("lp", plan.AllLive());
        Assert.Contains("duck", plan.AllLive());
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        long from = (long)fromBar * spb;
        int[] got = await PullAsync(pulse, parsed, plan, rate, from, (int)(expected[0].Length - from), song);
        int diff = FirstDiff(got, expected, (int)from);
        Assert.True(diff < 0, $"Pulse differs from the build first at frame {diff + from} (bar {((diff + from) / spb) + 1})");
    }

    private PulseProject Pulse(AmpleDocument parsed, int rate) =>
        new(session!) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };

    // the tree of a plan from a song frame, pulled off the audio thread (it waits for its rings), as many frames as asked
    private async Task<int[]> PullAsync(PulseProject pulse, AmpleDocument parsed, FusePlan plan, int rate, long from, int frames, string song = Placed)
    {
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(pulse, songPath, song, parsed, plan, rate, 2, opened))!;
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            // a seek warms the tree up as the Studio does (W66): from its longest memory before the place, unheard
            long warm = Math.Min(from, FuseChainHost.WarmUpOf(pulse, parsed, plan, rate));
            if (from > 0) Assert.True(voice.Prime(from - warm, 10000), "the warm-up did not get its frames");
            int[] unheard = new int[441 * 2];
            for (long at = 0; at < warm; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes did not read ahead");
                int n = (int)Math.Min(441, warm - at);
                Assert.Equal(n, voice.Pull(unheard.AsSpan(0, n * 2), n));
            }

            int[] got = new int[frames * 2];
            for (int at = 0; at < frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
            }

            return got;
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    private static int FirstDiff(int[] got, short[][] expected, int offset)
    {
        int frames = got.Length / 2;
        for (int i = 0; i < frames; i++)
        {
            if (got[2 * i] != expected[0][offset + i] || got[(2 * i) + 1] != expected[^1][offset + i]) return i;
        }

        return -1;
    }

    private async Task<short[][]> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using NAudio.Wave.WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (2 * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) result[c][f] = BitConverter.ToInt16(bytes, ((f * channels) + c) * 2);
        }

        return result;
    }

    [Fact]
    public async Task A_missing_take_comes_in_on_its_own_on_a_bar_line_and_the_rest_plays_on()
    {
        // one tree, never made again: the pitch has no take, plays silent, is built in the background and comes in at bar 3
        AmpleDocument parsed = session!.Parse(Placed);
        int rate = FuseChainHost.ChainRate(parsed);
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        PulseProject pulse = Pulse(parsed, rate);
        pulse.NextLine = () => 2L * spb;
        pulse.Hold(true);
        await pulse.Prepare(songPath, Placed, FuseChainHost.NotesOf(parsed));
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(pulse, songPath, Placed, parsed, plan, rate, 2, opened))!;
        PulseProject still = Pulse(parsed, rate);   // the same tree where nothing comes in: what the first bars must be
        still.Hold(true);
        await still.Prepare(songPath, Placed, FuseChainHost.NotesOf(parsed));
        FuseChainVoice control = (await FuseChainHost.SubVoiceAsync(still, songPath, Placed, parsed, plan, rate, 2, opened))!;
        try
        {
            Assert.Equal(1, pulse.Late);
            using SemaphoreSlim came = new(0);
            pulse.CameIn += _ => came.Release();
            int frames = 8 * spb;
            int[] heard = new int[frames * 2];
            Pull(voice, heard, 0, spb);   // bar 1 plays while the take is built
            pulse.Hold(false);
            Assert.True(await came.WaitAsync(TimeSpan.FromSeconds(60)), "the take did not come in");
            Assert.Equal(PulseTake.Ready, pulse.States()["back"]);
            Pull(voice, heard, spb, frames - spb);   // the same voice plays on: no restart

            int[] before = new int[2 * spb * 2];
            Pull(control, before, 0, 2 * spb);
            Assert.True(heard.AsSpan(0, before.Length).SequenceEqual(before), "the other branches changed before the bar line");
            short[][] expected = await TakeOf(Placed, "final");
            int[] after = heard[(2 * spb * 2)..];
            int diff = FirstDiff(after, expected, 2 * spb);
            Assert.True(diff < 0, $"from the bar line on the tree differs from the build first at frame {diff + (2 * spb)}");
        }
        finally
        {
            voice.RetireAll();
            control.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // under a reverse, which plays the instrument from its end
    public async Task An_instrument_whose_notes_come_later_comes_in_on_its_own_and_is_the_build(bool turned)
    {
        // the pass is held back: every instrument starts silent (RENDER); when its notes come, each comes in at bar 3 without the tree being made again
        string song = turned ? Placed.Replace("pitch back {\n  semitones auto(1:0, 2:30)", "reverse back {", StringComparison.Ordinal) : Placed;
        Assert.Equal(turned, song != Placed);
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        short[][] expected = await TakeOf(song, "final");   // every take is in the cache: only the notes are late
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        Gated gated = new(session);
        PulseProject pulse = new(gated) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * spb, NextLine = () => 2L * spb };
        _ = pulse.Prepare(songPath, song, FuseChainHost.NotesOf(parsed));
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(pulse, songPath, song, parsed, plan, rate, 2, opened))!;
        try
        {
            Assert.Equal(PulseTake.Rendering, pulse.States()["chime"]);
            // every branch that is not there yet says so once; the lead inside a branch that is made again as a whole goes with it, and says nothing
            int late = pulse.States().Count(b => b.Value == PulseTake.Rendering);
            Assert.True(late >= 3 && pulse.Late >= late, $"{late} branches wait");   // lead, chime, bell and what plays the lead another way
            using SemaphoreSlim came = new(0);
            pulse.CameIn += _ => came.Release();
            int frames = expected[0].Length;
            int[] heard = new int[frames * 2];
            Pull(voice, heard, 0, spb / 2);
            Assert.All(heard.AsSpan(0, spb).ToArray(), s => Assert.Equal(0, s));   // nothing is there yet: silence, not a wait
            gated.Open();
            for (int i = 0; i < late; i++) Assert.True(await came.WaitAsync(TimeSpan.FromSeconds(60)), "a branch did not come in");
            Pull(voice, heard, spb / 2, frames - (spb / 2));
            int diff = FirstDiff(heard[(2 * spb * 2)..], expected, 2 * spb);
            Assert.True(diff < 0, $"from the bar line on the tree differs from the build first at frame {diff + (2 * spb)}");
            Assert.All(heard.AsSpan(0, 2 * spb * 2).ToArray(), s => Assert.Equal(0, s));   // and nothing came in before its bar line
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    // pulls a voice off the audio thread (it waits for its rings) into a buffer from a frame
    private static void Pull(FuseChainVoice voice, int[] into, int from, int frames)
    {
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            for (int at = from; at < from + frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, from + frames - at);
                Assert.Equal(n, voice.Pull(into.AsSpan(at * 2, n * 2), n));
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
        }
    }

    // a project whose one pass waits until the test opens it (the notes come later)
    private sealed class Gated(IFuseProject inner) : Counting(inner), IFuseProject
    {
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Open() => open.TrySetResult();

        public async Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, CancellationToken cancellationToken = default)
        {
            await open.Task;
            return await Inner.PulsePassAsync(songPath, text, notes, cancellationToken);
        }
    }

    private static int[] Sine(double hz, int rate, int frames)
    {
        int[] x = new int[frames];
        for (int i = 0; i < frames; i++) x[i] = (int)(12000 * Math.Sin(2 * Math.PI * hz * i / rate));
        return x;
    }

    private static double Rms(ReadOnlySpan<int> x)
    {
        double sum = 0;
        foreach (int v in x) sum += (double)v * v;
        return Math.Sqrt(sum / x.Length);
    }

    // the frequency of a tone by its rising zero crossings, between the first and the last one
    private static double Frequency(ReadOnlySpan<int> x, int rate)
    {
        int first = -1, last = -1, count = 0;
        for (int i = 1; i < x.Length; i++)
        {
            if (x[i - 1] < 0 && x[i] >= 0)
            {
                if (first < 0) first = i;
                last = i;
                count++;
            }
        }

        return count < 2 ? 0 : (count - 1) * (double)rate / (last - first);
    }

    private static async Task<string> MasterHash(StudioSession on)
    {
        BuildOutcome outcome = await on.BuildAsync(on.FirstSong, Song);
        Assert.True(outcome.Audio is not null, outcome.Message);
        await using Stream audio = outcome.Audio!;
        return Convert.ToHexString(await SHA256.HashDataAsync(audio));
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private sealed class Constant(float value) : IAudioVoice
    {
        public string Name => "constant";

        public bool Render(Span<float> interleaved, int frames)
        {
            interleaved[..(frames * 2)].Fill(value);
            return true;
        }
    }

    // the project of a test that counts the builds that render (a dry run is not one)
    private class Counting(IFuseProject inner) : IFuseProject
    {
        private int builds;

        public int Builds => Volatile.Read(ref builds);

        protected IFuseProject Inner => inner;

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public virtual Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            Count();
            return inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);
        }

        protected void Count() => Interlocked.Increment(ref builds);

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            inner.CachedBlockAsync(songPath, text, block, port, cancellationToken);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);
    }

    // a project that counts its own dry runs (CachedBlockAsync)
    private sealed class Looking(IFuseProject inner) : IFuseProject
    {
        private int looks;

        public int Looks => Volatile.Read(ref looks);

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref looks);
            return inner.CachedBlockAsync(songPath, text, block, port, cancellationToken);
        }

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, CancellationToken cancellationToken = default) =>
            inner.PulsePassAsync(songPath, text, notes, cancellationToken);

        public Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default) =>
            inner.PulsePassAsync(songPath, text, notes, ready, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);
    }

    // a project whose background builds wait until they are let go: how many run at once, and on what share of the cores
    private sealed class SideBySide(IFuseProject inner) : Counting(inner)
    {
        private readonly TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<int> shares = [];
        private int now;
        private int most;

        public int Running => Volatile.Read(ref now);

        public int Most => Volatile.Read(ref most);

        public IReadOnlyList<int> Shares
        {
            get
            {
                lock (shares) return [.. shares];
            }
        }

        /// <summary>Gets or sets a value indicating whether a build goes on after it was told to stop, as a long one does for a while.</summary>
        public bool Deaf { get; set; }

        public void Go() => go.TrySetResult();

        public override async Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            Count();
            lock (shares) shares.Add(PulseProject.BackgroundShare);
            int running = Interlocked.Increment(ref now);
            int seen;
            while ((seen = Volatile.Read(ref most)) < running && Interlocked.CompareExchange(ref most, running, seen) != seen)
            {
            }

            try
            {
                await (Deaf ? go.Task : go.Task.WaitAsync(cancellationToken));
                return (null, "gated");
            }
            finally
            {
                Interlocked.Decrement(ref now);
            }
        }
    }

    // a project whose dry runs find nothing and whose builds never run (the order of the queue is all that is looked at)
    private sealed class Held(IFuseProject inner) : Counting(inner)
    {
        public override Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            Count();
            return Task.FromResult<(WaveSource?, string)>((null, "held"));
        }
    }
}
