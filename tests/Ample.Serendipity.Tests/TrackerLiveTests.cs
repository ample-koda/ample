using System.Diagnostics;
using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Language;
#if EXPERIMENTAL
using Ample.Serendipity.Performance;
#endif
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A tracker block in the live tree of the Studio: every block after it is the build bit for bit, a worker plays the module and never the audio thread, its lanes share one
/// player, and a key is heard while the take on the disk stays as it was.
/// </summary>
public sealed class TrackerLiveTests : IAsyncLifetime
{
    private const string Song = """
        composition "tracker live" { ample 4  tempo 125  master-seed 7 }

        tracker t {
          file trackers/two.ampletracker
          lanes lane1=1 lane2=2 lane3=3
        }

        reverb hall {
          mix 30 %
          from t.lane1 -> audio
        }

        compressor pumped {
          threshold -30 dB
          ratio 4
          from t.lane2 -> audio
          from t.lane3 -> key
        }

        mixer blend {
          inputs 3
          gains "0 -3 -6"
          from hall.audio -> audio1
          from pumped.audio -> audio2
          from t.lane3 -> audio3
        }

        volume out {
          gain -3 dB
          from blend.audio -> audio
        }

        master final {
          from out.audio -> audio
        }
        """;

    private const string Bare = """
        composition "tracker alone" { ample 4  tempo 125  master-seed 7 }

        tracker t {
          file trackers/two.ampletracker
        }

        volume out {
          gain -3 dB
          from t.audio -> audio
        }

        master final {
          from out.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-tracker-live-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        string root = global::Ample.Testing.RepoRoot.Folder, project = Path.Combine(folder, "project"), from = Path.Combine(root, "spec-tests", "tracker-block", "fixtures");
        session = await StudioSession.OpenAsync(project, root);
        songPath = session.FirstSong;
        Directory.CreateDirectory(Path.Combine(project, "trackers", "samples"));
        File.Copy(Path.Combine(from, "two.ampletracker"), Path.Combine(project, "trackers", "two.ampletracker"));
        File.Copy(Path.Combine(from, "seven.ampletracker"), Path.Combine(project, "trackers", "seven.ampletracker"));
        foreach (string wav in Directory.GetFiles(Path.Combine(from, "samples"))) File.Copy(wav, Path.Combine(project, "trackers", "samples", Path.GetFileName(wav)));
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private (AmpleDocument Parsed, FusePlan Plan, int Rate) PlanOf(string song, string target)
    {
        AmpleDocument parsed = session!.Parse(song);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);
        return (parsed, plan, rate);
    }

    private async Task<FuseChainVoice> VoiceAsync(string song, string target, List<Stream> opened)
    {
        (AmpleDocument parsed, FusePlan plan, int rate) = PlanOf(song, target);
        FuseChainHost.ShareTrackers(new TrackerTileTable());
        return (await FuseChainHost.SubVoiceAsync(session!, songPath, song, parsed, plan, rate, 2, opened))!;
    }

    private static bool PlaysTracker(FuseChainVoice voice) => (voice.Input is PlacedInput p ? p.Inner : voice.Input) is InstrumentInput { Instrument.BlockType: "tracker" };

    [Theory]
    [InlineData("hall")]
    [InlineData("pumped")]
    [InlineData("blend")]
    [InlineData("out")]
    [Trait("Tracker", "V-09")]
    public Task Every_block_after_the_lanes_is_the_build(string target) => IsTheBuildAsync(Song, target);

    /// <summary>
    /// A tracker without a placement is as long as its module, and a tremolo behind it as long as that, by the clock of a song whose tempo changes. The chain asked the length
    /// without the templates of the project and got 8 bars (-53 dB off the take).
    /// </summary>
    /// <param name="lines">The settings of the tracker.</param>
    /// <param name="mixer">Whether a mixer stands between the two.</param>
    /// <returns>The task.</returns>
    [Theory]
    [InlineData("", false)]
    [InlineData("  repeats 6\n", false)]
    [InlineData("  repeats 6\n", true)]
    [Trait("Tracker", "V-09")]
    public Task An_effect_behind_a_tracker_that_is_not_placed_is_the_build_when_the_tempo_changes(string lines, bool mixer) => IsTheBuildAsync(
        "composition \"t\" { ample 4  tempo 120  tempo 151.3 at 2  tempo 90 at 3 over 1  meter 7/8 at 4  master-seed 1 }\n\n"
        + $"tracker t {{\n  file trackers/seven.ampletracker\n  tempo song\n{lines}}}\n\n" + (mixer ? "mixer mix {\n  from t.audio -> audio1\n}\n\n" : string.Empty)
        + $"tremolo gate {{\n  sync 1/8\n  depth 100 %\n  shape gate\n  from {(mixer ? "mix" : "t")}.audio -> audio\n}}\n\nmaster final {{\n  tail off\n  from gate.audio -> audio\n}}\n",
        "gate");

    private async Task IsTheBuildAsync(string song, string target)
    {
        (float[] want, bool wasFloat) = await TakeOf(song, target);
        Assert.True(wasFloat);
        List<Stream> opened = [];
        FuseChainVoice voice = await VoiceAsync(song, target, opened);
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            Assert.True(voice.GiveFloat());
            Assert.Contains(voice.Tree(), PlaysTracker);
            int frames = want.Length / 2;
            int[] got = new int[2 * 441];
            for (int at = 0; at < frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the tracker did not play ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, voice.Pull(got.AsSpan(0, 2 * n), n));
                for (int i = 0; i < 2 * n; i++)
                {
                    float live = BitConverter.Int32BitsToSingle(got[i]);
                    if (live != want[(2 * at) + i]) Assert.Fail($"{target}, frame {at + (i / 2)}, side {i % 2}: live {live:R}, build {want[(2 * at) + i]:R}");
                }
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            Retire(voice, opened);
        }
    }

    [Fact]
    [Trait("Tracker", "V-06")]
    public async Task Six_busy_threads_do_not_make_it_skip_and_the_reader_never_plays_it()
    {
        List<Stream> opened = [];
        FuseChainVoice voice = await VoiceAsync(Song, "final", opened);
        using CancellationTokenSource stop = new();
        Thread[] busy = [.. Enumerable.Range(0, 6).Select(_ => new Thread(() =>
        {
            while (!stop.IsCancellationRequested) Thread.SpinWait(1000);
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal })];
        try
        {
            // each chain that plays the tracker itself is under a ring, so only a worker pulls it
            Assert.All(voice.Tree().Where(PlaysTracker), v => Assert.True(FuseBranch.Heavy(v)));
            Assert.True(voice.Branches().Count >= 3, $"{voice.Branches().Count} rings");
            Assert.True(voice.Prime(0));
            foreach (Thread t in busy) t.Start();
            const int buffer = 441, rate = 44_100;
            float[] into = new float[2 * buffer];
            long step = Stopwatch.Frequency * buffer / rate, due = Stopwatch.GetTimestamp();
            long early = 0;
            for (int k = 0; k < 3 * rate / buffer; k++)
            {
                // it plays the part of a sound card, in real time: a card asks for a buffer when it played one, never for two at once to catch up. A sleep of
                // 1 ms lasts 15 ms on Windows, so it spins
                while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                due = Math.Max(due + step, Stopwatch.GetTimestamp() + (step / 2));
                Array.Clear(into);
                voice.Render(into, buffer);
                if (k == rate / buffer) early = voice.Branches().Sum(b => b.Underruns + b.Resyncs);   // the first second is the start
            }

            Assert.Equal(early, voice.Branches().Sum(b => b.Underruns + b.Resyncs));
        }
        finally
        {
            stop.Cancel();
            foreach (Thread t in busy.Where(b => b.IsAlive)) t.Join();
            Retire(voice, opened);
        }
    }

    [Fact]
    [Trait("Tracker", "V-06")]
    public void A_tracker_right_under_the_whole_chain_is_played_ahead_by_a_worker()
    {
        FakeTracker twin = new();
        using FuseWorkers pool = new(1);
        AheadInput ahead = new(new FuseChainVoice(new InstrumentInput(twin, 44_100, 2), [], workers: pool), pool);
        FuseChainVoice voice = new(ahead, []);
        try
        {
            Assert.Single(voice.Branches());
            Assert.True(SpinWait.SpinUntil(voice.Ready, 5000));
            int[] got = new int[2 * 480];
            Assert.Equal(480, voice.Pull(got, 480));
            for (int i = 0; i < 480; i++) Assert.Equal(i % 1000, got[2 * i]);
            Assert.NotEqual(Environment.CurrentManagedThreadId, twin.Thread);
            Assert.NotEqual(0, twin.Thread);
        }
        finally
        {
            voice.RetireAll();
        }

        Assert.True(twin.WasLetGo);
    }

    [Fact]
    [Trait("Tracker", "V-10")]
    public async Task A_key_is_heard_and_the_take_stays_as_it_was()
    {
        (float[] before, _) = await TakeOf(Bare, "t");
        List<Stream> plainOpened = [], keyedOpened = [];
        FuseChainVoice plain = await VoiceAsync(Bare, "out", plainOpened), keyed = await VoiceAsync(Bare, "out", keyedOpened);
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            bool sounded = false;
            foreach (Ample.Audio.Streaming.IStreamingInstrument i in keyed.Instruments()) sounded |= i.NoteOn(72, 120);
            Assert.True(sounded);
            int[] a = new int[2 * 441], b = new int[2 * 441];
            int other = 0;
            for (int k = 0; k < 100; k++)
            {
                Assert.True(SpinWait.SpinUntil(() => plain.Ready() && keyed.Ready(), 5000));
                plain.Pull(a, 441);
                keyed.Pull(b, 441);
                if (!a.AsSpan().SequenceEqual(b)) other++;
            }

            Assert.True(other > 2, $"{other} buffers differ");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            Retire(plain, plainOpened);
            Retire(keyed, keyedOpened);
        }

        (float[] after, _) = await TakeOf(Bare, "t");
        Assert.True(before.AsSpan().SequenceEqual(after));
    }

#if EXPERIMENTAL
    [Fact]
    [Trait("Tracker", "V-11")]
    public async Task Two_pads_on_two_lanes_are_in_phase_and_share_a_player()
    {
        (float[] kick, _) = await TakeOf(Song, "t", "lane3");
        ClipBranches clips = new(session!, PlayMode.Pulse);
        await clips.PrepareAsync(songPath, Song);
        (ClipSound? hall, string why) = await clips.MakeAsync(songPath, Song, "hall");
        Assert.True(hall is not null, why);
        (ClipSound? pumped, why) = await clips.MakeAsync(songPath, Song, "pumped");
        Assert.True(pumped is not null, why);
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            Assert.Equal(1, clips.TrackerPlayers);
            int[] a = new int[2 * 441], b = new int[2 * 441];
            for (int k = 0; k < 60; k++)   // less than the ring keeps: the branches of the second lap wait at the start
            {
                Assert.True(SpinWait.SpinUntil(() => hall!.First.Ready() && pumped!.First.Ready(), 5000));
                Assert.Equal(441, hall!.First.Pull(a, 441));
                Assert.Equal(441, pumped!.First.Pull(b, 441));
                Assert.Equal(hall.First.Position, pumped.First.Position);
            }

            Assert.Equal(1, clips.TrackerPlayers);
            Assert.Equal(hall!.Length, pumped!.Length);
            Assert.Equal(kick.Length / 2, hall.Length);
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            hall?.Retire();
            pumped?.Retire();
            clips.Cancel();
        }
    }
#endif

    [Fact]
    [Trait("Tracker", "V-23")]
    public async Task An_edit_reaches_every_lane_of_the_tree_and_the_tree_stays()
    {
        List<Stream> opened = [];
        FuseChainVoice voice = await VoiceAsync(Song, "blend", opened);
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            Assert.True(voice.GiveFloat());
            int[] got = new int[2 * 441];
            for (int k = 0; k < 50; k++)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000));
                voice.Pull(got, 441);
            }

            string path = Path.Combine(session!.ProjectRoot, "trackers", "two.ampletracker");
            File.WriteAllText(path, File.ReadAllText(path).Replace("  12  1 C-5 01", "  12  1 E-5 01", StringComparison.Ordinal));
            IReadOnlyList<InstrumentInput> places = voice.PlacesOf("t");
            Assert.True(places.Count >= 3, $"{places.Count} places");
            Assert.All(places, p => Assert.True(TrackerLiveEdit.Shared(places[0].Instrument, p.Instrument)));
            (AmpleDocument parsed, _, int rate) = PlanOf(Song, "blend");
            Ample.Audio.Streaming.IStreamingInstrument? fresh = FuseInstruments.Create(
                session.Spec, session.ProjectRoot, parsed, parsed.Blocks.Single(b => b.Name == "t"), null, rate, output: places[0].Output);
            Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(places[0].Instrument, fresh!, CancellationToken.None).Outcome);

            FuseWorkers.EndWait(waiting);   // the wait belongs to a thread, and the build can come back on another one
            (float[] want, _) = await TakeOf(Song, "blend");
            waiting = FuseWorkers.BeginWait();
            int at = 50 * 441, settle = Math.Max(at + 44_100, 13 * 5_292);   // the rings above it play what they had first; the change itself is at row 12
            long end = Math.Min(want.Length / 2, voice.LoopFrames);   // behind its end the live song begins again, where the build rings out
            while (at + 441 <= end)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000));
                voice.Pull(got, 441);
                for (int i = 0; i < got.Length && at >= settle; i++)
                {
                    float live = BitConverter.Int32BitsToSingle(got[i]), build = want[(2 * at) + i];
                    if (Math.Abs(live - build) > 2e-3f) Assert.Fail($"frame {at + (i / 2)}: live {live:R}, build {build:R}");   // the compressor remembers the bar before
                }

                at += 441;
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            Retire(voice, opened);
        }
    }

    [Fact]
    [Trait("Tracker", "V-27")]
    public void An_edit_that_was_read_for_another_song_or_an_older_text_is_not_applied()
    {
        Assert.True(FuseChainHost.EditCurrent(5, 5, 3, 3, "same text", "same text"));
        Assert.False(FuseChainHost.EditCurrent(5, 6, 3, 3, "same text", "same text"));   // another song was opened with the same text: the chain is another one
        Assert.False(FuseChainHost.EditCurrent(5, 5, 3, 4, "same text", "same text"));   // a newer edit
    }

    [Fact]
    [Trait("Tracker", "V-24")]
    public void A_tracker_that_plays_reads_an_edit_after_forty_milliseconds() => Assert.Equal(40, FuseChainHost.TrackerEditDelay.TotalMilliseconds);

#if EXPERIMENTAL
    [Fact]
    public void A_tracker_is_a_live_instrument_a_lead_and_has_its_words_in_the_lists()
    {
        Assert.Contains("tracker", PlaybackCapabilities.Types);
        Assert.Equal(PerformanceRole.Lead, PerformanceRoles.Guess("anything", "tracker"));
        Assert.Contains("mute", FuseCapabilities.TrackerNote, StringComparison.Ordinal);
    }
#endif

    private static void Retire(FuseChainVoice voice, List<Stream> opened)
    {
        voice.RetireAll();
        foreach (Stream s in opened) s.Dispose();
    }

    private async Task<(float[] Sound, bool Float)> TakeOf(string song, string block, string? port = null)
    {
        (WaveSource? sound, string message) = await ((IFuseProject)session!).BuildBlockAsync(songPath, song, block, port, CancellationToken.None, null);
        Assert.True(sound is not null, message);
        using Stream wav = session!.OpenBlockSound(sound!, CancellationToken.None);
        using MemoryStream copy = new();
        await wav.CopyToAsync(copy);
        byte[] bytes = copy.ToArray();
        (float[] left, float[] right, _, _) = FloatTake.Decode(bytes);
        float[] both = new float[2 * left.Length];
        for (int i = 0; i < left.Length; i++) (both[2 * i], both[(2 * i) + 1]) = (left[i], right[i]);
        return (both, FloatTake.Is(bytes));
    }

    // a twin that counts, and says who played it
    private sealed class FakeTracker : Ample.Audio.Streaming.ISeekableInstrument
    {
        private int thread, letGo;

        public int Thread => Volatile.Read(ref thread);

        public bool WasLetGo => Volatile.Read(ref letGo) != 0;

        public string BlockType => "tracker";

        public int Channels => 2;

        public long LengthFrames => 1_000_000;

        public long Position { get; private set; }

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            Volatile.Write(ref thread, Environment.CurrentManagedThreadId);
            for (int f = 0; f < frames; f++, Position++) interleaved.Slice(f * channels, channels).Fill((int)(Position % 1000));
        }

        public void Restart() => Position = 0;

        public bool SkipTo(long frame)
        {
            Position = frame;
            return true;
        }

        public long[] SaveState() => [Position];

        public void RestoreState(long[] state) => Position = state[0];

        public void LetGo() => Volatile.Write(ref letGo, 1);

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }
    }
}
