using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The hooks Pulse offers a player of branches it does not own (plan/native-studio-performance.md 9, for L3 Performance): a hand-over on the branch's own
/// line (H1), a branch without its placement (H2), a song on the grid that runs (H3), a project for clips (H5), the board state of such a branch (H6) and
/// a start that is taken back (H7).
/// </summary>
public sealed class PulseHooksTests
{
    [Fact]
    public void H1_a_branch_comes_in_on_its_own_line()
    {
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 99_999);
        SwapInput swap = new(Constant(Old)) { LineAfter = frame => ((frame / 1000) + 1) * 1000 + 500 };
        pulse.HandOver("clip", swap, Constant(New));
        int[] got = new int[4000 * 2];
        for (int at = 0; at < 4000; at += 100) Assert.Equal(100, swap.Pull(got.AsSpan(at * 2, 200), 100));
        AssertComesIn(got, line: 1500);   // the line of the branch (after frame 0: 1500), not the song's
    }

    [Fact]
    public void A_branch_whose_swap_reads_past_the_heard_line_comes_in_on_the_next_bar_line_after_it()
    {
        // Forever Electric (2026-12-17): the rings read more than half a second ahead, so the line half a second after what is heard lay before the
        // frame the swap played; every try was refused and the lead was thrown away without a word
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 1000);
        pulse.BranchLine = frame => FuseChainHost.PulseLine(frame, heardLine: 1000, barFrames: 1000, fromStart: false, rate: 44100);
        SwapInput swap = new(Constant(Old));
        int[] got = new int[4000 * 2];
        Assert.Equal(1200, swap.Pull(got, 1200));   // the swap played past the heard line
        pulse.HandOver("lead", swap, Constant(New));
        for (int at = 1200; at < 4000; at += 100) Assert.Equal(100, swap.Pull(got.AsSpan(at * 2, 200), 100));
        AssertComesIn(got, line: 2000);   // the first bar line after frame 1200
        Assert.Null(pulse.LastError);
    }

    [Theory]
    [InlineData(44544, 44100, false, 88200)]   // the line a half second ahead lies behind the swap: the next bar after it
    [InlineData(44544, 0, false, 88200)]   // no grid yet (0): the next bar after the swap
    [InlineData(1000, 132300, false, 132300)]   // never before the line a half second ahead of what is heard
    [InlineData(1000, 132300, true, 3205)]   // the first bar of a play from the start: at once
    [InlineData(88200, 0, false, 132300)]   // a swap on a line: the next one, not the one it plays
    public void The_line_of_a_branch_lies_after_the_frame_its_swap_plays(long frame, long heardLine, bool fromStart, long line)
    {
        Assert.Equal(line, FuseChainHost.PulseLine(frame, heardLine, barFrames: 44100, fromStart, rate: 44100));
    }

    [Fact]
    public void H1_a_project_for_clips_gives_every_branch_its_own_line()
    {
        // a Performance set does not make the swaps inside a clip's branch: the project's BranchLine stands in for their LineAfter
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 44100, 44100 * 10, nextLine: () => 99_999);
        pulse.BranchLine = frame => ((frame / 1000) + 1) * 1000 + 700;
        SwapInput swap = new(Constant(Old));
        pulse.HandOver("clip", swap, Constant(New));
        int[] got = new int[4000 * 2];
        for (int at = 0; at < 4000; at += 100) Assert.Equal(100, swap.Pull(got.AsSpan(at * 2, 200), 100));
        AssertComesIn(got, line: 1700);   // the project's line, not the song's (99999)
    }

    [Fact]
    public void A_late_part_comes_in_on_the_bar_line_or_a_moment_after_the_frame_it_plays()
    {
        const int Rate = 44100, Bar = 88200;
        Assert.Equal(FuseChainHost.PulseLine(100_000, 0, Bar, false, Rate), FuseChainHost.ComeInLine(PulseComeIn.Bar, 100_000, 0, Bar, false, Rate));
        Assert.Equal(176_400, FuseChainHost.ComeInLine(PulseComeIn.Bar, 100_000, 0, Bar, false, Rate));
        Assert.Equal(100_000 + (Rate / 20), FuseChainHost.ComeInLine(PulseComeIn.Direct, 100_000, 200_000, Bar, false, Rate));   // no bar line, no heard line
        Assert.Equal(100_000 + (Rate / 20), FuseChainHost.ComeInLine(PulseComeIn.Fade, 100_000, 200_000, Bar, false, Rate));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_part_that_comes_in_with_a_fade_rises_from_silence_over_its_frames(bool floats)
    {
        int full = floats ? BitConverter.SingleToInt32Bits(0.5f) : 10_000;
        SwapInput swap = new(floats ? new(new FloatLevel(0f), []) : Constant(0));
        Assert.Equal(floats, swap.GiveFloat());   // the swap asks every branch for floats only when the first gives them
        FuseChainVoice next = floats ? new(new FloatLevel(0.5f), []) : Constant(full);
        if (floats) Assert.True(next.GiveFloat());
        Assert.True(swap.ComeIn(next, 100, 50));
        int[] got = new int[300 * 2];
        for (int at = 0; at < 300;) at += swap.Pull(got.AsSpan(at * 2, Math.Min(30, 300 - at) * 2), Math.Min(30, 300 - at));   // it stops on the frame of the swap
        double Value(int frame) => floats ? BitConverter.Int32BitsToSingle(got[frame * 2]) : got[frame * 2];
        double top = floats ? 0.5 : full;
        Assert.Equal(0, Value(99));
        Assert.Equal(0, Value(100));   // the first frame of the fade is silent
        Assert.Equal(top * 25 / 50, Value(125), 6);   // halfway
        Assert.Equal(Value(125), floats ? BitConverter.Int32BitsToSingle(got[(125 * 2) + 1]) : got[(125 * 2) + 1], 6);   // both channels
        Assert.Equal(top, Value(150));   // full from the end of the fade on
        Assert.Equal(top, Value(299));
        for (int f = 101; f < 150; f++) Assert.True(Value(f) > Value(f - 1), $"frame {f} rises");
    }

    [Fact]
    public void A_part_that_comes_in_without_a_fade_is_full_at_once()
    {
        SwapInput swap = new(Constant(0));
        Assert.True(swap.ComeIn(Constant(10_000), 100, 0));
        int[] got = new int[200 * 2];
        Assert.Equal(100, swap.Pull(got, 100));
        Assert.Equal(100, swap.Pull(got.AsSpan(200), 100));
        Assert.Equal(0, got[99 * 2]);
        Assert.Equal(10_000, got[100 * 2]);
    }

    [Fact]
    public void H7_a_start_that_is_taken_back_never_comes_in()
    {
        SwapInput swap = new(Constant(1));
        FuseChainVoice next = Constant(2);
        Assert.True(swap.ComeIn(next, 500, 0));
        Assert.True(swap.Waiting);
        Assert.Same(next, swap.TakeBack());
        Assert.False(swap.Waiting);
        Assert.Null(swap.TakeBack());
        int[] got = new int[1000 * 2];
        Assert.Equal(1000, swap.Pull(got, 1000));
        Assert.All(got, s => Assert.Equal(1, s));
    }

    [Fact]
    public void A_branch_set_again_on_the_frame_the_audio_thread_stands_on_still_comes_in()
    {
        // the DJ lap that did not go round: the next lap waited for frame 1000, the audio thread pulled up to 1000 (it stops there for the swap), and
        // the lap was set again (a Pulse remake) while it sought. The frame was not pulled yet, but the swap took its own lap back: nothing waited,
        // the old lap ran out and the lane stayed silent.
        SwapInput swap = new(Constant(1));
        Assert.True(swap.ComeIn(Constant(2), 1000, 0));
        int[] got = new int[1400 * 2];
        Assert.Equal(900, swap.Pull(got, 900));
        FuseChainVoice again = new(new Level(3, () => Assert.Equal(100, swap.Pull(got.AsSpan(900 * 2), 100))), []);
        Assert.True(swap.ComeIn(again, 1000, 0));
        Assert.Equal(1000, swap.Frame);
        Assert.Equal(200, swap.Pull(got.AsSpan(1000 * 2), 200));
        Assert.Equal(1, got[999 * 2]);
        Assert.Equal(3, got[1000 * 2]);   // the lap set again comes in on its frame

        // a branch for the frame the audio thread stands on comes in from that very frame; one for a frame that went by does not
        Assert.True(swap.ComeIn(Constant(4), 1200, 0));
        Assert.False(swap.ComeIn(Constant(5), 1199, 0));
        Assert.Equal(200, swap.Pull(got.AsSpan(1200 * 2), 200));
        Assert.Equal(4, got[1200 * 2]);
    }

    [Fact]
    public void H5_a_project_for_clips_knows_its_rate_length_playhead_and_line()
    {
        PulseProject pulse = PulseProject.ForClips(new NoProject(), 48000, 1234, () => 77, () => 88);
        Assert.Equal(48000, pulse.SilentRate);
        Assert.Equal(1234, pulse.SilentFrames);
        Assert.Equal(77, pulse.Playhead());
        Assert.Equal(88, pulse.NextLine());
    }

    [Fact]
    public void H3_a_song_starts_on_the_next_bar_line_of_the_grid_that_runs()
    {
        static long Bars(long frame) => ((frame + 999) / 1000) * 1000;
        Assert.Equal(10_000, FuseChainHost.OnGridStart(true, Bars, 5000, 44100));   // a tenth of a second ahead (4410), then the bar line
        Assert.Equal(QuantizedStart.Now, FuseChainHost.OnGridStart(false, Bars, 5000, 44100));
    }

    [Fact]
    public void H6_the_states_of_a_branch_follow_the_rule_of_the_song()
    {
        FusePlan plan = new("tone", "lead", ["tone"], string.Empty, NotesFrom: ("melody", "notes"));
        IReadOnlyDictionary<string, FuseKind> live = FuseChainHost.BranchStates(plan);
        Assert.Equal(FuseKind.Realtime, live["tone"]);
        Assert.Equal(FuseKind.Realtime, live["lead"]);
        Assert.Equal(FuseKind.Realtime, FuseChainHost.BranchState(live));
        IReadOnlyDictionary<string, FuseKind> took = FuseChainHost.BranchStates(plan, toTake: new Dictionary<string, string> { ["lead"] = "no twin" });
        Assert.Equal(FuseKind.Cached, FuseChainHost.BranchState(took));
        IReadOnlyDictionary<string, FuseKind> waiting = FuseChainHost.BranchStates(
            plan, new Dictionary<string, PulseTake> { ["lead"] = PulseTake.Rendering }, toTake: new Dictionary<string, string> { ["lead"] = "later" });
        Assert.Equal(FuseKind.Rendering, waiting["lead"]);
        Assert.Equal(FuseKind.Rendering, FuseChainHost.BranchState(waiting));
    }

    [Fact]
    public void H6_a_branch_shows_its_most_urgent_state_first()
    {
        // the order of the pad: RENDER before STALE before TAKE before APPROX, LIVE only when all of it is live (a mutation of the order was not caught before)
        static FuseKind Of(params FuseKind[] kinds) =>
            FuseChainHost.BranchState(kinds.Select((k, i) => ("b" + i, k)).ToDictionary(p => p.Item1, p => p.k));
        Assert.Equal(FuseKind.Rendering, Of(FuseKind.Cached, FuseKind.Rendering, FuseKind.Stale, FuseKind.Approximation));
        Assert.Equal(FuseKind.Stale, Of(FuseKind.Cached, FuseKind.Stale, FuseKind.Approximation, FuseKind.Realtime));
        Assert.Equal(FuseKind.Cached, Of(FuseKind.Approximation, FuseKind.Cached, FuseKind.Realtime));
        Assert.Equal(FuseKind.Approximation, Of(FuseKind.Realtime, FuseKind.Approximation));
        Assert.Equal(FuseKind.Realtime, Of(FuseKind.Realtime, FuseKind.Realtime));
    }

    [Fact]
    public async Task H2_a_branch_without_its_placement_sounds_from_its_first_frame()
    {
        const string song = """
            composition "clip" { ample 1  tempo 120  master-seed 7 }

            midi-clip early at 1 for 4 {
              notes 1:0:1:60:110 3:0:1:64:100
            }

            synth lead {
              from early.notes -> notes
            }

            midi-clip mid at 3 for 2 {
              notes 1:0:2:67:110 2:0:1:69:90
            }

            synth chime at 3 for 2 {
              wave triangle
              from mid.notes -> notes
            }

            mixer blend {
              inputs 2
              from lead.audio -> audio1
              from chime.audio -> audio2
            }

            master final {
              from blend.audio -> audio
            }
            """;
        string folder = Path.Combine(Path.GetTempPath(), "ample-hooks-" + Guid.NewGuid().ToString("N"));
        StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        try
        {
            AmpleDocument parsed = session.Parse(song);
            int rate = FuseChainHost.ChainRate(parsed);
            int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
            PulseProject pulse = PulseProject.ForClips(session, rate, 8L * spb);
            await pulse.Prepare(session.FirstSong, song, FuseChainHost.NotesOf(parsed));
            FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
            FusePlan chime = plan.Inputs!.Values.Single(p => p.Source == "chime");
            Assert.Equal(3, chime.PlacedBar);
            int[] placed = await FirstBarAsync(pulse, session.FirstSong, song, parsed, chime, rate, spb, unplaced: false);
            int[] own = await FirstBarAsync(pulse, session.FirstSong, song, parsed, chime, rate, spb, unplaced: true);
            Assert.All(placed, s => Assert.Equal(0, s));   // placed at bar 3: silent in bar 1
            Assert.Contains(own, s => s != 0);   // on its own time: its first note at once
        }
        finally
        {
            session.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<int[]> FirstBarAsync(
        PulseProject pulse, string path, string song, AmpleDocument parsed, FusePlan plan, int rate, int spb, bool unplaced)
    {
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(pulse, path, song, parsed, plan, rate, 2, opened, unplaced: unplaced))!;
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[spb * 2];
            for (int at = 0; at < spb; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the branch did not read ahead");
                int n = Math.Min(441, spb - at);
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

    // a branch that gives one value in both channels
    private const int Old = 1000, New = 2000;

    // the old branch alone up to the line, then the two over each other in a straight line for a hundredth of a second, then the new one alone
    private static void AssertComesIn(int[] got, int line)
    {
        const int Fade = 44100 / 100;
        for (int frame = line - 500; frame < line + Fade + 500; frame++)
        {
            double share = Math.Clamp((frame - line) / (double)Fade, 0, 1), want = (Old * (1 - share)) + (New * share);
            double off = share is 0 or 1 ? 0 : 1;   // a step of rounding on the way
            Assert.True(Math.Abs(got[frame * 2] - want) <= off, $"frame {frame} is {got[frame * 2]}, not {want:0.0}: the line is {line}");
        }
    }

    private static FuseChainVoice Constant(int value) => new(new Level(value), []);

    // a constant level as float bit patterns (ample 2)
    private sealed class FloatLevel(float value) : IFuseInput
    {
        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 4096;

        public long NextFrame() => 0;

        public bool GiveFloat() => true;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Fill(BitConverter.SingleToInt32Bits(value));
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to)
        {
        }
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    // a constant level; onSeek runs on its first seek (the audio thread pulling while a branch is sought off it)
    private sealed class Level(int value, Action? onSeek = null) : IFuseInput
    {
        private long frame;
        private Action? seek = onSeek;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Fill(value);
            frame += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to)
        {
            frame = to;
            Action? run = seek;
            seek = null;
            run?.Invoke();
        }
    }

    // a project that has nothing (the hooks that do not build)
    private sealed class NoProject : IFuseProject
    {
        public string ProjectRoot => string.Empty;

        public SpecData Spec => throw new NotSupportedException();

        public IReadOnlySet<string> StaleBlocks => new HashSet<string>();

        public AmpleDocument Parse(string text) => throw new NotSupportedException();

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            Task.FromResult<(WaveSource?, string)>((null, "none"));

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<WaveSource?>(null);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            Task.FromResult<(byte[]?, int, string)>((null, 0, "none"));

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
