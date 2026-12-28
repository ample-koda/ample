using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The meters of the blocks in branches under Pulse jam, through the whole Play path of the Studio (<see cref="FuseChainHost.PlayPulse"/>, ListenCoreAsync on
/// the WPF thread, the shared output with the device silenced): what a meter shows is compared with the level the output mixes at the same moment. A branch
/// whose notes come late, a first branch made after the start deadline (also one inside another branch), a branch used by two mixers and a tree made again
/// while a branch of the old tree still waits.
/// </summary>
[Collection(MeasuredAlone.Name)]
public sealed class PulseMetersHeardTests : IAsyncLifetime
{
    // one sustained note per bar through a compressor on the only input of a mixer: the output is the compressor's output
    private const string Solo = """
        composition "solo" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 8 {
          notes 1:0:4:60:110 2:0:4:62:110 3:0:4:64:110 4:0:4:65:110 5:0:4:67:110 6:0:4:69:110 7:0:4:71:110 8:0:4:72:110
        }

        synth lead {
          from melody.notes -> notes
        }

        compressor comp {
          threshold -20
          ratio 4
          from lead.audio -> audio
        }

        mixer mix {
          inputs 1
          from comp.audio -> audio1
        }

        master final {
          from mix.audio -> audio
        }
        """;

    // the same, one mixer deeper: the compressor's branch is a branch inside a branch
    private const string Deep = """
        composition "deep" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 8 {
          notes 1:0:4:60:110 2:0:4:62:110 3:0:4:64:110 4:0:4:65:110 5:0:4:67:110 6:0:4:69:110 7:0:4:71:110 8:0:4:72:110
        }

        synth lead {
          from melody.notes -> notes
        }

        compressor comp {
          threshold -20
          ratio 4
          from lead.audio -> audio
        }

        mixer inner {
          inputs 1
          from comp.audio -> audio1
        }

        mixer outer {
          inputs 1
          from inner.audio -> audio1
        }

        master final {
          from outer.audio -> audio
        }
        """;

    // the compressor feeds two mixers: its branch is made once and read in two places
    private const string Shared = """
        composition "shared" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 8 {
          notes 1:0:4:60:110 2:0:4:62:110 3:0:4:64:110 4:0:4:65:110 5:0:4:67:110 6:0:4:69:110 7:0:4:71:110 8:0:4:72:110
        }

        synth lead {
          from melody.notes -> notes
        }

        compressor comp {
          threshold -20
          ratio 4
          from lead.audio -> audio
        }

        mixer near {
          inputs 1
          from comp.audio -> audio1
        }

        mixer far {
          inputs 1
          gains "-6"
          from comp.audio -> audio1
        }

        mixer blend {
          inputs 2
          from near.audio -> audio1
          from far.audio -> audio2
        }

        master final {
          from blend.audio -> audio
        }
        """;

    private const float Loud = 0.01f;   // -40 dBFS: a note sounds
    private const float Quiet = 0.0001f;   // -80 dBFS: nothing sounds

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-pulse-meters-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;
    private int ringWas;

    public async Task InitializeAsync()
    {
        ringWas = FuseBranch.BackgroundMs;
        FuseBranch.BackgroundMs = PlaybackSettings.RingMs(PlaybackSettings.DefaultStartBufferMs);   // the start buffer a person has, not the short one of a bare process
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        FuseBranch.BackgroundMs = ringWas;
        session?.Dispose();
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a take still open by the output thread: the temp folder is left
        }

        return Task.CompletedTask;
    }

    [AudioDeviceFact]
    public async Task A_branch_whose_notes_come_late_is_metered_as_it_is_heard()
    {
        Gate gate = await GateFor(Solo);
        Play(Solo, gate, (host, watch) =>
        {
            List<Sample> before = watch.For(1500);
            Assert.All(before, s => Assert.True(s.Output < Quiet, $"the output sounds before the notes came ({s})"));
            Assert.All(before, s => Assert.True(s.InTree, $"the meter is not one of the tree that plays ({s})"));
            Assert.All(before, s => Assert.True(s.Meter is null or < Quiet, $"the meter shows sound that is not heard ({s})"));
            gate.Hand("melody.notes");
            List<Sample> after = watch.For(9000);
            Agrees(after, "comp");
        });
        gate.Open();
    }

    // issue 3309: the strips of the mixer stood still while a song played live
    [AudioDeviceFact]
    public async Task A_strip_of_the_mixer_is_metered_as_it_is_heard_also_when_its_sound_comes_late()
    {
        Gate gate = await GateFor(Deep);
        Play(Deep, gate, (host, watch) =>
        {
            watch.Strip = ("inner", 0);
            List<Sample> before = watch.For(1000);
            Assert.All(before, s => Assert.True(s.Meter is null or < Quiet, $"the strip shows sound that is not heard ({s})"));
            gate.Hand("melody.notes");
            Agrees(watch.For(9000), "strip 1 of inner");
            Assert.NotNull(FuseChainHost.LaneMeter("outer", 0));
            Assert.Null(FuseChainHost.LaneMeter("outer", 1));   // nothing plays into it
        });
        gate.Open();
    }

    [AudioDeviceFact]
    public async Task A_first_branch_made_after_the_start_deadline_is_metered_once_it_comes_in()
    {
        Gate gate = await GateFor(Solo);
        gate.Open();
        gate.SlowMs = 5000;   // every live instrument takes 5 s to make: the branch misses the start (1.5 s) and comes in on a bar line
        Play(Solo, gate, (host, watch) =>
        {
            gate.SlowMs = 0;
            Assert.Contains("comp", host.PulseNotReady);   // it plays a stand-in now (the branch ends in comp)
            List<Sample> all = watch.For(14_000);
            Agrees(all, "comp");
        });
    }

    [AudioDeviceFact]
    public async Task A_late_first_branch_inside_another_branch_is_metered_once_it_comes_in()
    {
        Gate gate = await GateFor(Deep);
        gate.Open();
        gate.SlowMs = 5000;
        Play(Deep, gate, (host, watch) =>
        {
            gate.SlowMs = 0;
            List<Sample> all = watch.For(14_000);
            Agrees(all, "comp");
        });
    }

    [AudioDeviceFact]
    public async Task A_branch_read_by_two_mixers_is_metered_as_it_is_heard()
    {
        Gate gate = await GateFor(Shared);
        Play(Shared, gate, (host, watch) =>
        {
            watch.For(1000);
            gate.Hand("melody.notes");
            List<Sample> after = watch.For(9000);
            // the output is the compressor twice (0 dB and -6 dB): 1.5 times its level, +3.5 dB
            Agrees(after, "comp", outputOverMeterDb: 20 * Math.Log10(1.5));
        });
        gate.Open();
    }

    [AudioDeviceFact]
    public async Task A_tree_made_again_while_a_branch_of_the_old_one_waits_keeps_the_meters_of_the_new_tree()
    {
        Gate gate = await GateFor(Solo);
        Play(Solo, gate, (host, watch) =>
        {
            watch.For(1000);
            FuseChainVoice old = watch.Voice!;
            BlockMeter? first = FuseChainHost.Meter("comp");
            Assert.NotNull(first);
            // the pass lands (the branch of the old tree is made again and waits for its bar line) and at once an edit makes the tree again beside
            // the one that plays (Relisten, as TextChanged does): the old tree's branch comes in while the new tree is made or after it took over
            gate.Open();
            typeof(FuseChainHost).GetMethod("Relisten", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(host, ["a test made the tree again", null]);
            List<Sample> swapping = watch.Until(() => !ReferenceEquals(watch.Voice, old), 30_000);
            Assert.NotSame(first, FuseChainHost.Meter("comp"));
            List<Sample> after = watch.For(9000);
            Agrees(after, "comp");
            Assert.True(Longest(swapping, s => !s.InTree) <= 200, "while the tree was made again the meter was of no tree that plays\n" + Table(swapping));
        });
    }

    // another tempo was heard only after a stop and a new Play (2026-12-27): the tree is made again, at the bar that is heard
    [AudioDeviceFact]
    public async Task Another_tempo_is_heard_while_the_song_plays_and_the_bar_goes_on()
    {
        Gate gate = await GateFor(Solo);
        gate.Open();
        Play(Solo, gate, (host, watch) =>
        {
            watch.For(3000);
            FuseChainVoice old = watch.Voice!;
            double before = 1 + (host.PositionSeconds / 2);   // 120 bpm: a bar of 2 s
            Stopwatch took = Stopwatch.StartNew();
            Assert.True(host.PlayingSong!.SetSongTempo("60"));
            watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, old), 20_000);
            double after = 1 + (host.PositionSeconds / 4), most = before + (took.Elapsed.TotalSeconds / 2) + 0.15;   // 60 bpm: a bar of 4 s
            Assert.InRange(after, before, most);
            double at = host.PositionSeconds;
            watch.For(1000);
            Assert.InRange(host.PositionSeconds, at + 0.7, at + 1.5);
            Assert.Contains(watch.For(4000), s => s.Output > Loud);

            // paused: it stays paused, at its bar
            Assert.True(host.TogglePause());
            watch.For(500);
            double held = 1 + (host.PositionSeconds / 4);
            old = watch.Voice!;
            Assert.True(host.PlayingSong!.SetSongTempo("120"));
            watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, old), 20_000);
            Assert.False(watch.Voice!.Playing);
            Assert.InRange(1 + (host.PositionSeconds / 2), held - 0.05, held + 0.05);
        });
    }

    // a seek while paused stays paused: only the place moves; a seek that lands late cannot undo a newer pause or resume
    [AudioDeviceFact]
    public async Task A_seek_while_paused_stays_paused_and_a_late_seek_cannot_undo_a_newer_resume()
    {
        Gate gate = await GateFor(Solo);
        gate.Open();
        Play(Solo, gate, (host, watch) =>
        {
            watch.For(1500);
            Assert.True(host.TogglePause());   // paused
            watch.For(1000);   // a remake of the tree that was on its way settles first
            FuseChainVoice old = watch.Voice!;
            Assert.False(old.Playing, "a remake of the tree while paused made a voice that plays (not the seek)");
            host.SeekSeconds(6.0);
            List<Sample> landing = watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, old), 30_000);
            Assert.False(watch.Voice!.Playing, "the voice made for the seek plays although the transport was paused");
            landing.AddRange(watch.For(500));
            Assert.True(landing.TrueForAll(s => s.Output < Loud), "the seek's tree was heard while paused: " + Table(landing));
            double held = host.PositionSeconds;
            Assert.InRange(held, 5.9, 6.3);
            watch.For(800);
            Assert.Equal(held, host.PositionSeconds, 0.05);   // the place holds while paused
            Assert.False(host.TogglePause());   // plays on
            watch.For(800);
            Assert.InRange(host.PositionSeconds, held + 0.4, held + 1.6);   // from the new place
            Assert.True(host.TogglePause());
            FuseChainVoice second = watch.Voice!;
            host.SeekSeconds(3.0);
            Assert.False(host.TogglePause());   // resumed before the seek lands: the newer resume wins
            watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, second), 30_000);
            Assert.True(watch.Voice!.Playing);

            // the pause and the resume that come while the seek's tree is made (no voice then) are the ones it starts with
            FuseChainVoice third = watch.Voice!;
            Assert.True(WhileTheTreeIsMade(host, watch, 4.0), "a pause while the seek's tree is made was not taken");
            watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, third), 30_000);
            Assert.False(watch.Voice!.Playing, "a seek that landed after a newer pause started the voice");
            FuseChainVoice fourth = watch.Voice!;
            Assert.False(WhileTheTreeIsMade(host, watch, 2.0), "a resume while the seek's tree is made was not taken");
            watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, fourth), 30_000);
            Assert.True(watch.Voice!.Playing, "a seek that landed after a newer resume kept the pause");
        });
    }

    // seeks, and turns the pause at the moment the tree of the seek is made: the old voice is gone and the new one is not there yet. The host says when that is
    // (a look every 10 ms can miss it when the tree is made fast); what TogglePause answered
    private static bool WhileTheTreeIsMade(FuseChainHost host, Watch watch, double seconds)
    {
        bool? paused = null;
        FuseChainHost.Trace = step =>
        {
            if (step == "core: start") paused ??= host.TogglePause();
        };
        try
        {
            host.SeekSeconds(seconds);
            watch.Until(() => paused is not null, 30_000);
        }
        finally
        {
            FuseChainHost.Trace = null;
        }

        return paused!.Value;
    }

    // a jump while the tree of another jump is made (no voice then) was lost: the place went back to the first jump (Transcendence, 2026-12-18)
    [AudioDeviceFact]
    public async Task A_jump_while_the_tree_of_another_jump_is_made_is_where_it_plays()
    {
        Gate gate = await GateFor(Solo);
        gate.Open();
        Play(Solo, gate, (host, watch) =>
        {
            watch.For(1500);
            FuseChainVoice first = watch.Voice!;
            bool second = false;
            FuseChainHost.Trace = step =>
            {
                // the second jump at the moment the first jump's tree is made: the old voice is gone, the new one is not there yet
                if (step != "core: start" || second) return;
                second = true;
                host.SeekSeconds(7.0);
            };
            try
            {
                host.SeekSeconds(3.0);
                watch.Until(() => second, 10_000);
            }
            finally
            {
                FuseChainHost.Trace = null;
            }

            Assert.True(second, "the tree of the first jump was not made");
            watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, first) && host.PositionSeconds is < 2.9 or > 3.1, 30_000);
            watch.For(500);
            Assert.InRange(host.PositionSeconds, 7.0, 8.2);   // from the second jump on, not from the first (that would be about 3.5)
        });
    }

    // a pause stays a pause until the person resumes: the tree made again while paused (an edit, a remake) waits at the paused place, and resume goes on from there;
    // made again while playing it still hands over (a new voice that plays)
    [AudioDeviceFact]
    public async Task A_remake_while_paused_keeps_the_pause_and_a_remake_while_playing_hands_over()
    {
        Gate gate = await GateFor(Solo);
        gate.Open();
        Play(Solo, gate, (host, watch) =>
        {
            MethodInfo relisten = typeof(FuseChainHost).GetMethod("Relisten", BindingFlags.Instance | BindingFlags.NonPublic)!;
            watch.For(1500);
            FuseChainVoice first = watch.Voice!;
            relisten.Invoke(host, ["a test made the tree again while it plays", null]);
            List<Sample> around = watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, first), 30_000);
            Assert.True(watch.Voice!.Playing, "a remake while playing must play");
            around.AddRange(watch.For(500));   // the hand-over comes a moment after the new voice is the host's
            double silent = Longest(around, s => s.Output < Quiet);   // sustained notes: the output never falls silent, also not where the trees hand over
            Assert.True(silent <= 50, $"the output was silent for {silent:0} ms around the remake while playing\n{Table(around)}");
            Assert.True(host.TogglePause());
            watch.For(300);
            FuseChainVoice before = watch.Voice!;
            double held = host.PositionSeconds;
            relisten.Invoke(host, ["a test made the tree again while paused", null]);
            watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, before), 30_000);
            Assert.False(watch.Voice!.Playing, "a remake while paused started the voice");
            watch.For(800);
            Assert.Equal(held, host.PositionSeconds, 0.3);   // the place holds while paused
            Assert.False(host.TogglePause());
            watch.For(800);
            Assert.InRange(host.PositionSeconds, held + 0.3, held + 1.6);   // from the paused place
        });
    }

    // the time from the resume to the first sound after a seek while paused (the tree was made and warmed up at the new place while paused), against the
    // time a seek takes to make that tree (what a resume would wait for without the pre-buffer); both are written to seek-resume-timing.txt in the temp folder
    [AudioDeviceFact]
    public async Task A_resume_after_a_paused_seek_is_heard_at_once_because_the_tree_was_made_while_paused()
    {
        Gate gate = await GateFor(Solo);
        gate.Open();
        Play(Solo, gate, (host, watch) =>
        {
            List<string> lines = [];
            for (int round = 0; round < 3; round++)
            {
                watch.For(1500);
                Assert.True(host.TogglePause());
                FuseChainVoice old = watch.Voice!;
                Stopwatch made = Stopwatch.StartNew();
                host.SeekSeconds(6.0 + round);
                watch.Until(() => watch.Voice is not null && !ReferenceEquals(watch.Voice, old), 30_000);
                double makeMs = made.Elapsed.TotalMilliseconds;   // what a resume would have waited for without the pre-buffer
                watch.For(500);
                Stopwatch resumed = Stopwatch.StartNew();
                Assert.False(host.TogglePause());
                watch.Until(() => StudioAudioOutput.Shared.Peak >= Loud, 10_000);
                double heardMs = resumed.Elapsed.TotalMilliseconds;
                lines.Add($"round {round}: tree made in {makeMs:0} ms; resume to first sound {heardMs:0} ms");
                Assert.True(heardMs < 1000, "the resume waited for sound after a paused seek: " + string.Join("; ", lines));
            }

            File.WriteAllLines(Path.Combine(Path.GetTempPath(), "seek-resume-timing.txt"), lines);
        });
    }

    // what the meter of a block showed against what the output mixed: no long stretch where the meter shows a meter of no tree that plays, sound that is not
    // heard or silence where sound is heard, and the level within 3 dB where both sound
    private static void Agrees(List<Sample> samples, string block, double outputOverMeterDb = 0)
    {
        Assert.NotEmpty(samples);
        string table = Table(samples);
        double longestOut = Longest(samples, s => !s.InTree);
        double longestWrong = Longest(samples, s => (s.Meter ?? 0f) >= Loud != s.Output >= Loud);
        Assert.True(longestOut <= 200, $"the meter of {block} was not one of the tree that plays for {longestOut:0} ms\n{table}");
        Assert.True(longestWrong <= 700, $"the meter of {block} and the output disagreed (sound or not) for {longestWrong:0} ms\n{table}");
        List<double> diffs = [.. samples.Where(s => s.Meter >= Loud && s.Output >= Loud).Select(s => (20 * Math.Log10(s.Output / s.Meter!.Value)) - outputOverMeterDb)];
        Assert.True(diffs.Count >= samples.Count / 3, $"the output and the meter of {block} sounded together in {diffs.Count} of {samples.Count} samples\n{table}");
        diffs.Sort();
        double median = diffs[diffs.Count / 2];
        Assert.True(Math.Abs(median) <= 3, $"the meter of {block} is {median:0.0} dB off the output (median)\n{table}");
    }

    private static double Longest(List<Sample> samples, Func<Sample, bool> wrong)
    {
        double longest = 0;
        double? since = null;
        foreach (Sample s in samples)
        {
            if (wrong(s)) since ??= s.Ms;
            else since = null;
            if (since is { } from) longest = Math.Max(longest, s.Ms - from);
        }

        return longest;
    }

    private static string Table(List<Sample> samples) =>
        string.Join('\n', samples.Where((_, i) => i % 10 == 0).Select(s => s.ToString()));

    private async Task<Gate> GateFor(string text)
    {
        await File.WriteAllTextAsync(songPath, text);
        AmpleDocument parsed = session!.Parse(text);
        PulsePass whole = (await session.PulsePassAsync(songPath, text, FuseChainHost.NotesOf(parsed)))!;
        return new Gate(session, whole);
    }

    // Play in Pulse as the window does, on the WPF thread with its dispatcher as the context of the awaits; the device gets silence
    private void Play(string text, Gate gate, Action<FuseChainHost, Watch> scenario)
    {
        WpfThread.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            FuseChainHost? before = FuseChainHost.Shared;
            StudioAudioOutput.Shared.SilentDevice = true;
            FuseChainHost host = new(() => gate, () => { });
            List<string> said = [];
            host.StatusChanged += line => said.Add(line);
            FuseChainHost.Shared = host;
            SongDocument song = new(session!, songPath, text);
            try
            {
                Assert.True(host.PlayPulse(song));
                Watch watch = new(host);
                watch.Until(() => host.Playing || said.Any(l => l.StartsWith("No sound device", StringComparison.Ordinal)), 60_000);
                Assert.True(host.Playing, "Pulse did not play: " + string.Join(" | ", said));
                scenario(host, watch);
            }
            finally
            {
                host.Stop();
                FuseChainHost.Shared = before;
                StudioAudioOutput.Shared.SilentDevice = false;
            }
        });
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    // one look, every 10 ms on the WPF thread: the meter the panels get, whether it is one of the tree that plays, and the peak of the output's last buffer
    private readonly record struct Sample(double Ms, float? Meter, float Output, bool InTree)
    {
        public override string ToString() => string.Create(
            CultureInfo.InvariantCulture, $"{Ms,7:0} ms  meter {(Meter is { } m ? m.ToString("0.0000", CultureInfo.InvariantCulture) : "none"),7}  output {Output:0.0000}  in tree {InTree}");
    }

    private sealed class Watch(FuseChainHost host)
    {
        private static readonly FieldInfo VoiceField = typeof(FuseChainHost).GetField("voice", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private readonly Stopwatch clock = Stopwatch.StartNew();

        public FuseChainVoice? Voice => VoiceField.GetValue(host) as FuseChainVoice;

        public string Block { get; set; } = "comp";

        public (string Mixer, int Lane)? Strip { get; set; }   // looked at in place of the block

        public List<Sample> For(int ms)
        {
            double end = clock.Elapsed.TotalMilliseconds + ms;
            return Until(() => clock.Elapsed.TotalMilliseconds >= end, ms + 1000);
        }

        public List<Sample> Until(Func<bool> done, int limitMs)
        {
            List<Sample> seen = [];
            Stopwatch waited = Stopwatch.StartNew();
            while (!done())
            {
                if (waited.ElapsedMilliseconds > limitMs) throw new TimeoutException($"not done after {limitMs} ms");
                DispatcherFrame frame = new();
                DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(10) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    frame.Continue = false;
                };
                timer.Start();
                Dispatcher.PushFrame(frame);
                BlockMeter? meter = Strip is { } strip ? FuseChainHost.LaneMeter(strip.Mixer, strip.Lane) : FuseChainHost.Meter(Block);
                bool inTree = meter is not null && Voice is { } v && MetersOf(v).Contains(meter);
                seen.Add(new Sample(clock.Elapsed.TotalMilliseconds, meter?.PeakOut, StudioAudioOutput.Shared.Peak, meter is null || inTree));
            }

            return seen;
        }

        // every meter of the tree that plays now: through the inputs of the mixers, the branch that plays in each swap and the branch under a shared tap
        private static HashSet<BlockMeter> MetersOf(FuseChainVoice root)
        {
            HashSet<BlockMeter> all = new(ReferenceEqualityComparer.Instance);
            HashSet<FuseChainVoice> seen = new(ReferenceEqualityComparer.Instance);
            void Walk(FuseChainVoice v)
            {
                if (!seen.Add(v)) return;
                foreach ((_, BlockMeter m) in v.AllMeters()) all.Add(m);
                foreach ((_, BlockMeter m) in (v.Input as MixSource)?.Lanes ?? []) all.Add(m);
                IReadOnlyList<FuseChainVoice> under = v.Input switch { MixSource mix => mix.Voices, SendSource send => send.Voices, _ => [] };
                foreach (FuseChainVoice u in under) Walk(u);
                if (v.Input is SwapInput swap) Walk(swap.Current);
                if (SharedBranch.Under(v) is { } shared) Walk(shared.Branch);
            }

            Walk(root);
            return all;
        }
    }

    // a project whose one pass hands on notes when the test says so and ends when it opens; its live instruments can be made slow
    private sealed class Gate(IFuseProject inner, PulsePass whole) : IFuseProject
    {
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action<string, byte[]>? ready;

        public int SlowMs { get; set; }

        public void Hand(string key)
        {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref ready) is not null, 10000), "the pass did not start");
            ready!(key, whole.Notes[key]);
        }

        public void Open() => open.TrySetResult();

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public Ample.Audio.Streaming.TwinMeasures? Measures
        {
            get
            {
                if (SlowMs > 0) Thread.Sleep(SlowMs);   // read where a live instrument is made (off the UI thread)
                return inner.Measures;
            }
        }

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public AmpleDocument ParseForPlay(string text) => inner.ParseForPlay(text);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            inner.CachedBlockAsync(songPath, text, block, port, cancellationToken);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);

        public async Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default)
        {
            Volatile.Write(ref this.ready, ready);
            await open.Task;
            return whole;
        }
    }
}
