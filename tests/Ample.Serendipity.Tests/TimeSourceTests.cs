using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The blocks that play their input in another order (reverse, rewind, chop, trim, a cut that loops) in the live tree, against the take of the build: from the start, after a
/// jump, in the second lap, with live effects before them, and with a knob that is turned under them while they play.
/// </summary>
public sealed class TimeSourceTests(Xunit.Abstractions.ITestOutputHelper output) : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-time-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    // three bars of a synth, blocks between it and the turned block, and blocks after it
    private static string Song(int ample, string type, string values, string before = "", string reads = "one", string after = "", string place = "") => $$"""
        composition "turned" { ample {{ample}}  tempo 120  master-seed 7 }

        midi-clip low at 1 for 3 {
          notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120 3:1:2:50:110
        }

        midi-clip high at 1 for 3 {
          notes 1:0.5:0.5:79:90 1:1.5:0.5:76:100 1:3:1:84:110 2:1:1:72:100
        }

        synth one at 1 for 3 {
          wave saw
          from low.notes -> notes
        }

        synth two at 1 for 3 {
          wave square
          from high.notes -> notes
        }
        {{before}}
        {{type}} turned{{place}} {
          {{values}}
          from {{reads}}.audio -> audio
        }
        {{after}}
        """;

    public static TheoryData<int, string, string> Turns() => new()
    {
        { 2, "reverse", "" },
        { 4, "reverse", "" },
        { 4, "reverse", "channels mono" },
        { 4, "cut", "start 0.7\n  loop on" },
        { 4, "cut", "last 1.3" },
        { 2, "cut", "start 1.5" },
        { 4, "rewind", "events \"at 1.5s scratch 0.4s back 0.8s; at 3.5s scratch 0.3s back -1.1s\"" },
        { 2, "rewind", "events \"at 1.5s scratch 0.4s back 0.8s\"\n  hardness 20%\n  smear 200 ms" },
        { 4, "chop", "slices \"0 0.5 1.5 2.5\"\n  pattern \"4 2*2 1 3\"\n  repeat 2" },
        { 4, "chop", "" },
        { 2, "chop", "" },
        { 4, "trim", "fadein 100 ms\n  fadeout 25%" },
        { 2, "trim", "sections first" },
    };

    [Theory]
    [MemberData(nameof(Turns))]
    public async Task The_live_sound_is_the_take_of_the_build_from_the_start_after_a_jump_and_in_the_second_lap(int ample, string type, string values)
    {
        await using Tree tree = await TreeOf(Song(ample, type, values), "turned");
        Assert.IsType<TimeSource>(tree.Voice.Input);
        Assert.Empty(tree.ToTake);
        int[] take = await TakeOf(tree.Song, "turned", tree.Floats);
        Loud(take, tree.Floats);
        int frames = take.Length / 2;
        Assert.Equal(frames, tree.Voice.LoopFrames);
        Same(take, tree.Play(frames + 30_000), 0);   // the whole of it, and into the second lap
        foreach (long to in new[] { frames - 9000L, frames / 3, 5L, 0L })
        {
            tree.Voice.SeekTo(to);
            Same(take, tree.Play(20_000), to);
        }
    }

    [Theory]
    [InlineData("reverse", "")]
    [InlineData("rewind", "events \"at 1.5s scratch 0.4s back 0.8s; at 3.5s scratch 0.3s back -1.1s\"")]
    [InlineData("chop", "slices \"0 0.5 1.5 2.5\"\n  pattern \"4 2*2 1 3\"")]
    [InlineData("trim", "")]
    [InlineData("cut", "start 0.7\n  loop on")]
    public async Task Live_effects_before_and_after_it_and_a_mixer_under_it_are_played(string type, string values)
    {
        const string Before = """
            volume quiet {
              gain -6 dB
              from one.audio -> audio
            }

            mixer sum {
              inputs 2
              from quiet.audio -> audio1
              from two.audio -> audio2
            }
            """;
        const string After = """
            volume last {
              gain -3 dB
              from turned.audio -> audio
            }
            """;
        await using Tree tree = await TreeOf(Song(4, type, values, Before, "sum", After), "last");
        Assert.IsType<TimeSource>(tree.Voice.Input);
        Assert.Contains("quiet", tree.Plan.AllLive());
        Assert.Contains("last", tree.Plan.AllLive());
        Assert.Empty(tree.ToTake);
        int[] take = await TakeOf(tree.Song, "last", tree.Floats);
        Loud(take, tree.Floats);
        Same(take, tree.Play((take.Length / 2) + 10_000), 0);
    }

    [Fact]
    public async Task An_effect_with_a_memory_under_a_reverse_is_close_to_the_build()
    {
        // each run back starts the filter again some time before the place: what it remembers from before that is missing, and no step is heard where two runs meet
        const string Before = """
            filter dark {
              cutoff auto(1:300, 4:4000)
              from one.audio -> audio
            }
            """;
        await using Tree tree = await TreeOf(Song(4, "reverse", string.Empty, Before, "dark"), "turned");
        Assert.IsType<TimeSource>(tree.Voice.Input);
        Assert.Contains("dark", tree.Plan.AllLive());
        int[] take = await TakeOf(tree.Song, "turned", tree.Floats), got = tree.Play(take.Length / 2);
        Loud(take, tree.Floats);
        double worst = 0;
        for (int i = 0; i < take.Length; i++) worst = Math.Max(worst, Math.Abs((double)BitConverter.Int32BitsToSingle(take[i]) - BitConverter.Int32BitsToSingle(got[i])));
        Assert.True(worst < 1e-4, $"the largest difference is {worst}");   // -80 dB
    }

    [Fact]
    public async Task Two_knobs_that_are_turned_under_a_reverse_are_heard_soon_and_then_it_is_the_build_with_those_values()
    {
        static string Text(string gain, string other) => Song(4, "reverse", string.Empty, $$"""
            volume quiet {
              gain {{gain}}
              from one.audio -> audio
            }

            volume soft {
              gain {{other}}
              from two.audio -> audio
            }

            mixer sum {
              inputs 2
              from quiet.audio -> audio1
              from soft.audio -> audio2
            }
            """, "sum");
        await using Tree tree = await TreeOf(Text("-3 dB", "-6 dB"), "turned");
        int[] take = await TakeOf(tree.Song, "turned", tree.Floats), later = await TakeOf(Text("-12 dB", "-2 dB"), "turned", tree.Floats);
        Same(take, tree.Play(60_000), 0);
        AmpleDocument next = session!.Parse(Text("-12 dB", "-2 dB"));
        foreach (string name in new[] { "quiet", "soft" })
        {
            BlockNode node = next.Blocks.First(b => b.Name == name);
            Assert.True(tree.Voice.Turn(node, FuseParameters.Of(node, session.Spec, songVersion: 4), "auto"));
        }

        int[] rest = tree.Play((take.Length / 2) - 60_000);
        int heard = -1;
        for (int i = rest.Length - 1; i >= 0 && rest[i] == later[i + 120_000]; i--) heard = i / 2;
        Assert.True(heard is >= 0 and < 9600, $"the new values are there after {heard} frames");   // 200 ms, and from there on bit for bit
        for (int f = 1; f < rest.Length / 2; f++)
        {
            // no step where the sound goes over: between two frames it moves no more than one of the two takes does there, and a little for the way over
            double step = Math.Abs(One(rest[2 * f]) - One(rest[(2 * f) - 2]));
            double most = Math.Max(Math.Abs(One(take[120_000 + (2 * f)]) - One(take[119_998 + (2 * f)])), Math.Abs(One(later[120_000 + (2 * f)]) - One(later[119_998 + (2 * f)])));
            Assert.True(step <= most + 0.02, $"a step of {step} at frame {f}, the takes have {most}");
        }
    }

    [Fact]
    public async Task Listening_to_the_block_itself_plays_it_from_a_ring_that_follows_a_jump_and_a_knob()
    {
        static string Text(string gain) => Song(4, "reverse", string.Empty, $$"""
            volume quiet {
              gain {{gain}}
              from one.audio -> audio
            }
            """, "quiet");
        await using Tree tree = await TreeOf(Text("-3 dB"), "turned");
        int[] take = await TakeOf(tree.Song, "turned", tree.Floats), later = await TakeOf(Text("-12 dB"), "turned", tree.Floats);
        AheadInput ring = Assert.IsType<AheadInput>(FuseChainHost.PlayedAhead(tree.Voice.Input, mono: false, "turned"));
        await using Tree top = new(tree.Song, tree.Plan, new FuseChainVoice(ring, []), tree.Floats, [], []);
        Assert.True(top.Voice.GiveFloat());
        Assert.Equal(take.Length / 2, top.Voice.LoopFrames);
        Same(take, top.Play(40_000), 0);
        top.Voice.SeekTo(150_000);
        Same(take, top.Play(40_000), 150_000);
        BlockNode node = session!.Parse(Text("-12 dB")).Blocks.First(b => b.Name == "quiet");
        Assert.True(top.Voice.Turn(node, FuseParameters.Of(node, session.Spec, songVersion: 4), "auto"));
        int[] rest = top.Play(60_000);
        int heard = 0;
        for (int i = 0; i < rest.Length; i++) if (rest[i] != later[380_000 + i]) heard = (i / 2) + 1;
        Assert.True(heard < 22_050, $"the knob is heard after {heard} frames");   // half a second, the ring included; a take of this sound had to be made again before
    }

    [Fact]
    public async Task A_turned_block_under_a_turned_block_and_in_a_mixer_plays_the_build()
    {
        const string After = """
            rewind again {
              events "at 1.5s scratch 0.4s back 0.8s"
              from turned.audio -> audio
            }

            mixer all {
              inputs 2
              from again.audio -> audio1
              from two.audio -> audio2
            }
            """;
        await using Tree tree = await TreeOf(Song(4, "reverse", string.Empty, after: After), "all");
        Assert.Equal(2, tree.Voice.Tree().Count(v => (v.Input is PlacedInput placed ? placed.Inner : v.Input) is TimeSource));
        int[] take = await TakeOf(tree.Song, "all", tree.Floats);
        Loud(take, tree.Floats);
        Same(take, tree.Play(take.Length / 2), 0);
    }

    [Fact]
    public async Task A_reverse_plays_the_output_that_its_line_names()
    {
        const string Before = """
            pan aside {
              pan R30
              from one.audio -> audio
            }

            splitter two-sides {
              from aside.audio -> audio
            }
            """;
        await using Tree tree = await TreeOf(Song(4, "reverse", string.Empty, Before, "two-sides").Replace("two-sides.audio", "two-sides.left", StringComparison.Ordinal), "turned");
        Assert.IsType<TimeSource>(tree.Voice.Input);
        Assert.Contains("two-sides", tree.Plan.AllLive());
        int[] take = await TakeOf(tree.Song, "turned", tree.Floats);
        Loud(take, tree.Floats);
        Same(take, tree.Play(take.Length / 2), 0);
    }

    [Fact]
    public async Task An_echo_that_rings_on_under_a_reverse_begins_with_its_tail()
    {
        const string Before = """
            delay echo {
              time 250
              feedback 50
              from one.audio -> audio
            }
            """;
        await using Tree tree = await TreeOf(Song(4, "reverse", string.Empty, Before, "echo"), "turned");
        Assert.IsType<TimeSource>(tree.Voice.Input);
        int[] take = await TakeOf(tree.Song, "turned", tree.Floats);
        Loud(take, tree.Floats);
        Assert.Equal(take.Length / 2, tree.Voice.LoopFrames);   // the build's length, the bars of the tail included
        int[] got = tree.Play(take.Length / 2);
        double worst = Enumerable.Range(0, take.Length).Max(i => Math.Abs((double)One(take[i]) - One(got[i])));
        Assert.True(worst < 0.01, $"the largest difference is {worst}");
    }

    [Fact]
    public async Task A_reverse_with_a_place_of_its_own_plays_its_own_bars()
    {
        await using Tree tree = await TreeOf(Song(4, "reverse", string.Empty, place: " at 2 for 1"), "turned");
        Assert.IsType<TimeSource>(tree.Voice.Input);
        int[] take = await TakeOf(tree.Song, "turned", tree.Floats);
        Loud(take, tree.Floats);
        Same(take, tree.Play(take.Length / 2), 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // at a bar of its own in a mixer: silent before it
    public void It_gets_a_ring_of_its_own_so_the_audio_thread_never_plays_its_sound_ahead(bool placed)
    {
        TimeSource source = Turned(new FuseChainVoice(new Level(500), []));
        FuseChainVoice bare = new(placed ? new PlacedInput(source, 88_200, 200_000) : source, []);
        Assert.True(FuseBranch.Heavy(bare));
    }

    // Pins: a page that was late twice was kept for good. Nothing asked it again, so nothing counted it either: it was silent in every lap, also when the worker was in time by then
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_a_late_worker_left_silent_is_played_again_and_not_kept_for_the_next_lap(bool wholeLap)
    {
        // the ring under the block gives silence when its worker is too late; the pages are kept, so that gap would be heard in every lap
        Level late = new(500) { Asleep = TimeSpan.FromDays(1) };   // until a gap was counted, or for the whole first lap
        AheadInput ring = new(PulseProject.Outer("late", new SwapInput(new FuseChainVoice(late, [])), mono: false), FuseWorkers.ForStudio!);
        TimeSource source = Turned(new FuseChainVoice(ring, []));
        bool waiting = FuseWorkers.BeginWait(patienceMs: 20);
        try
        {
            int[] got = new int[2 * 512];
            for (int lap = 0; lap < 3; lap++)
            {
                for (int at = 0; at < 200_000;)
                {
                    int n = source.Pull(got, 512);
                    Assert.True(n > 0);
                    bool silent = got.AsSpan(0, n * 2).Contains(0);
                    if (silent) Assert.True(Gaps() > 0, $"a silence that nothing counted, lap {lap}, frame {at}");
                    if (lap > (wholeLap ? 1 : 0)) Assert.True(!got.AsSpan(0, n * 2).ContainsAnyExcept(500), $"silent, or the edge of a silence, in lap {lap} at frame {at}; {Gaps()} counted");
                    if (Gaps() > 0 && !wholeLap) InTimeAgain();
                    at += n;
                }

                InTimeAgain();
            }

            Assert.True(Gaps() > 0, "the worker was not late, so nothing was tried");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            source.RetireAll();
        }

        // the worker plays, and from here on this thread waits long enough for a busy machine
        void InTimeAgain()
        {
            if (late.Asleep == TimeSpan.Zero) return;
            late.Asleep = TimeSpan.Zero;
            FuseWorkers.EndWait(waiting);
            waiting = FuseWorkers.BeginWait(patienceMs: 5000);
        }

        long Gaps() => ring.Rings[0]!.Underruns + ring.Rings[0]!.SeekGaps;
    }

    // One place of the sound is late every time the chain comes there. Only that page may be heard wrong, and it is asked a few times in a lap and not all the time
    [Fact]
    public void A_page_that_is_late_in_every_lap_leaves_the_others_whole()
    {
        const int Page = PagedChain.PageFrames, Late = 5;
        LateAt late = new(Late * Page, (Late + 1) * Page);
        AheadInput ring = new(PulseProject.Outer("late", new SwapInput(new FuseChainVoice(late, [])), mono: false), FuseWorkers.ForStudio!);
        late.Gaps = () => ring.Rings[0]!.Underruns + ring.Rings[0]!.SeekGaps;
        TimeSource source = Turned(new FuseChainVoice(ring, []));
        bool waiting = FuseWorkers.BeginWait(patienceMs: 250);
        try
        {
            int[] got = new int[2 * 512];
            for (int lap = 0; lap < 4; lap++)
            {
                (long before, int silent) = (late.Gaps(), 0);
                for (int at = 0; at < 200_000;)
                {
                    int n = source.Pull(got, 512);
                    Assert.True(n > 0);
                    for (int f = 0; f < n; f++)
                    {
                        long place = 199_999 - (at + f);   // backwards
                        if (place / Page == Late) silent += got[2 * f] == 0 ? 1 : 0;
                        else Assert.True(got[2 * f] == 500, $"lap {lap}, frame {place} of the sound is {got[2 * f]}; {late.Gaps()} counted");
                    }

                    at += n;
                }

                long counted = late.Gaps() - before;
                output.WriteLine($"lap {lap}: {silent} silent frames, {counted} counted");
                Assert.InRange(counted, lap == 0 ? 1 : 0, 24);   // the page, and the ones beside it whose first or last frames lie in it, each a few times
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            source.RetireAll();
        }
    }

    [Theory]
    [InlineData(true, false, true, 0, 1, true)]   // marked for a gap before its first frame, whole itself
    [InlineData(true, false, true, 1, 1, false)]
    [InlineData(true, false, true, 2, 1, false)]
    [InlineData(true, false, false, 0, 0, true)]   // no gap at all, and it was made again in the run of another page
    [InlineData(false, false, true, 0, 1, false)]   // an edit came between them
    [InlineData(true, true, true, 0, 1, false)]   // a count was behind: kept, it would be asked again at every look
    [InlineData(true, true, false, 0, 1, false)]
    public void Which_page_stays_after_a_try_with_a_gap(bool sameValues, bool loose, bool gap, long missed, long missedNow, bool stays) =>
        Assert.Equal(stays, PagedChain.Stays(sameValues, loose, gap, missed, missedNow));

    // Pins: a page that was marked for a gap before its first frame, and is whole itself, was replaced by a later try with a real silence in it.
    // No pool: this thread plays all of it, so the order is the same every time. The page before is late twice and kept, its run goes on and marks the last page, which is whole;
    // every later try of the last page is late inside it
    [Fact]
    public void A_whole_page_is_not_replaced_by_a_try_with_a_silence()
    {
        const int Last = 12 * PagedChain.PageFrames;
        using FuseWorkers none = new(0);
        LateTries late = new(before: Last - 8000, inside: Last + 2000);
        AheadInput ring = new(PulseProject.Outer("late", new SwapInput(new FuseChainVoice(late, [])), mono: false), none);
        late.Gaps = () => ring.Rings[0]!.Underruns + ring.Rings[0]!.SeekGaps;
        TimeSource source = Turned(new FuseChainVoice(ring, []));
        bool waiting = FuseWorkers.BeginWait(patienceMs: 20);
        try
        {
            int[] got = new int[2 * 512];
            for (int at = 0; at < 600_000;)
            {
                int n = source.Pull(got, 512);
                Assert.True(n > 0);
                for (int f = 0; f < n; f++)
                {
                    int place = 199_999 - ((at + f) % 200_000);   // backwards
                    if (place >= Last) Assert.True(got[2 * f] == 500, $"frame {place} is {got[2 * f]} in lap {at / 200_000}; {late.Gaps()} counted, late in the page {late.Inside} times");
                }

                at += n;
            }

            Assert.True(late.Inside > 0, $"no try was late inside the page, so nothing was tried; {late.Gaps()} counted");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            source.RetireAll();
        }
    }

    // Pins: a gap in the warm-up was not seen, as the page itself had none; an effect that remembers it then sounded wrong in that page, for every lap
    [Fact]
    public void A_gap_in_the_warm_up_of_a_page_is_not_kept_in_what_an_effect_remembers()
    {
        Level late = new(500) { Asleep = TimeSpan.FromDays(1) };
        AheadInput ring = new(PulseProject.Outer("late", new SwapInput(new FuseChainVoice(late, [])), mono: false), FuseWorkers.ForStudio!);
        Remembers effect = new(() => late.Asleep = TimeSpan.Zero);   // the worker is late once: the first piece of the first warm-up
        TimeSource source = Turned(new FuseChainVoice(ring, [("remembers", effect, new BlockMeter())]), warm: 20_000);
        bool waiting = FuseWorkers.BeginWait(patienceMs: 500);
        try
        {
            int[] got = new int[2 * 512];
            for (int at = 0; at < 200_000;)
            {
                int n = source.Pull(got, 512);
                Assert.True(n > 0);
                Assert.All(got[..(n * 2)], s => Assert.Equal(500, s));
                at += n;
            }

            Assert.InRange(effect.LastGap, 1, 20_000);   // frames since the move: all of it was before the page
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            source.RetireAll();
        }
    }

    // Pins: what a ring gives while its chain is still on its way to the place is silence that no underrun counts; the page kept it, and all that came after it in that run was late
    [Theory]
    [InlineData(300)]
    [InlineData(1500)]
    public void A_chain_that_is_long_on_its_way_to_the_place_leaves_no_silence_in_a_page(int milliseconds)
    {
        SlowToMove slow = new(milliseconds);
        AheadInput ring = new(PulseProject.Outer("slow", new SwapInput(new FuseChainVoice(slow, [])), mono: false), FuseWorkers.ForStudio!);
        TimeSource source = Turned(new FuseChainVoice(ring, []));
        AssertFrames(source, 400_000, frame => 199_999 - (frame % 200_000));   // two laps, backwards
    }

    // Pins: a ring took silence from a ring under it that was on its way, and gave that as its sound; and a cut under a page that begins its next lap moves its sound too
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_sound_two_rings_down_that_is_long_on_its_way_leaves_no_silence_in_a_page(bool cut)
    {
        FuseChainVoice slow = new(new SlowToMove(1000, slow: 4), [Nothing()]);
        IFuseInput inner = cut ? new CutSource(slow, skip: 30_000, length: 60_000, inputFrames: long.MaxValue, warm: 0, FuseWorkers.ForStudio) : new AheadInput(slow, FuseWorkers.ForStudio!);
        AheadInput ring = new(new FuseChainVoice(inner, [Nothing()]), FuseWorkers.ForStudio!);
        AssertFrames(Turned(new FuseChainVoice(ring, [])), 400_000, frame => cut ? 30_000 + ((199_999 - (frame % 200_000)) % 60_000) : 199_999 - (frame % 200_000));
    }

    private static (string, IStreamingEffect, BlockMeter) Nothing() => ("nothing", new Remembers(() => { }), new BlockMeter());

    // Pins: the silence of a chain that threw is no miss of the machine, and the page kept it for every lap; it is made once more
    [Fact]
    public void A_page_in_which_the_chain_threw_is_made_once_more()
    {
        ThrowsOnce effect = new();
        AheadInput ring = new(new FuseChainVoice(new Level(500), [("throws once", effect, new BlockMeter())]), FuseWorkers.ForStudio!);
        PagedChain pages = new(new FuseChainVoice(ring, []), 200_000, 0, floats: false);
        bool waiting = FuseWorkers.BeginWait(patienceMs: 5000);
        try
        {
            for (int i = 0; i < 100 && !pages.Fresh(0); i++) pages.Work(0, 2 * PagedChain.PageFrames);
            Assert.True(pages.Fresh(0), "the page was never made");
            Assert.True(effect.Threw);
            for (long frame = 0; frame < PagedChain.PageFrames; frame += 64) Assert.NotEqual(0, pages.At(0, frame));
            Assert.Equal(0, ring.Rings.Sum(r => r!.Underruns));   // and the digits stay as they are
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            ring.RetireAll();
        }
    }

    private sealed class ThrowsOnce : IStreamingEffect
    {
        private int calls;

        public string BlockType => "throws once";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool Threw => Volatile.Read(ref calls) >= 2;

        public void Process(Span<int> interleaved, int frames)
        {
            if (Interlocked.Increment(ref calls) == 2) throw new InvalidOperationException("this effect fails once");
        }

        public void Reset()
        {
        }
    }

    // Pins: after a turn of a knob the reader went over to the page that was made again, also when that one had a gap and was to be made once more
    [Fact]
    public void A_page_with_a_gap_does_not_take_the_place_of_the_one_that_is_heard()
    {
        Level input = new(500);
        FuseChainVoice under = new(input, [("nothing", new Remembers(() => { }), new BlockMeter())]);
        AheadInput ring = new(under, FuseWorkers.ForStudio!);
        PagedChain pages = new(new FuseChainVoice(ring, []), 200_000, 0, floats: false);
        bool waiting = FuseWorkers.BeginWait(patienceMs: 250);
        try
        {
            Make();
            pages.Hear([(0, 0, 4096)], 0);
            pages.Changed();
            Assert.True(pages.Look());
            input.Asleep = TimeSpan.FromDays(1);   // no worker is in time for this one
            Make();
            Assert.False(pages.Renewed);
            input.Asleep = TimeSpan.Zero;
            for (int i = 0; i < 100 && !pages.Fresh(0); i++) Make();
            Assert.True(pages.Renewed);
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            ring.RetireAll();
        }

        void Make() => pages.Work(0, 2 * PagedChain.PageFrames);
    }

    // Pins: the same silence was counted as the warm-up of a cut, so its first lap came late
    [Theory]
    [InlineData(300)]
    [InlineData(1500)]
    public void A_cut_of_a_chain_that_is_long_on_its_way_begins_in_time(int milliseconds)
    {
        FuseChainVoice under = new(new SlowToMove(milliseconds), [("nothing", new Remembers(() => { }), new BlockMeter())]);
        CutSource source = new(under, skip: 30_000, length: 60_000, inputFrames: long.MaxValue, warm: 5000, FuseWorkers.ForStudio);
        AssertFrames(source, 120_000, frame => 30_000 + (frame % 60_000));
    }

    // Pins: a cut made only the ring right under it wait, so a ring two further down gave its silence, and all that came after it was late
    [Fact]
    public void A_cut_of_a_sound_three_rings_down_begins_in_time()
    {
        CutSource source = new(new FuseChainVoice(ThreeRings(), [Nothing()]), skip: 30_000, length: 100_000, inputFrames: long.MaxValue, warm: 5000, FuseWorkers.ForStudio);
        AssertFrames(source, 300_000, frame => 30_000 + (frame % 100_000));
    }

    // Pins: the rings a cut waits for were those of the moment it was made; the rings of a branch that came in later were not among them
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_branch_that_comes_in_later_under_a_cut_is_in_time_from_its_first_frame(bool atAnyFrame)
    {
        SwapInput swap = new(new FuseChainVoice(new Level(StandIn), [])) { AtAnyFrame = atAnyFrame };
        CutSource source = new(new FuseChainVoice(swap, [Nothing()]), skip: 30_000, length: 100_000, inputFrames: long.MaxValue, warm: 5000, FuseWorkers.ForStudio);
        bool came = false;
        AssertFrames(source, 400_000, frame => 30_000 + (frame % 100_000), silentUntil: 200_000, at =>
        {
            if (came || at < 20_000) return;
            came = true;
            Assert.True(swap.ComeIn(new FuseChainVoice(ThreeRings(), []), swap.Frame + 20_000, 0));
        });
        Assert.True(came);
    }

    // Pins: a ring said that it is kept whole before the lists of what is under it were there, and a worker that filled it at that moment read one list with the length of the other
    [Fact]
    public void A_ring_that_is_filled_while_it_is_asked_to_keep_whole_goes_on()
    {
        using FuseWorkers none = new(0);
        Exception? failed = null;
        for (int i = 0; i < 3000 && failed is null; i++)
        {
            SwapInput swap = new(new FuseChainVoice(new Level(StandIn), []));
            FuseBranch ring = new(new FuseChainVoice(swap, [Nothing()]), none, FuseBranch.ChunkFrames * 64);
            using Barrier start = new(2);
            Thread writer = new(() =>
            {
                start.SignalAndWait();
                try
                {
                    for (int k = 0; k < 40; k++) ring.TryFill();
                }
                catch (Exception ex)
                {
                    failed = ex;
                }
            });
            writer.Start();
            start.SignalAndWait();
            ring.KeepWhole();
            writer.Join();
            ring.RetireAll();
        }

        Assert.Null(failed);
    }

    // Pins: the branch of a swap was read three times while the ring was asked to keep whole, and the swap was marked after the first read. A branch that the writer took in
    // between was remembered as looked at, with the rings of the branch before it: its own rings were never asked to keep whole
    [Fact]
    public void A_branch_that_comes_in_while_its_ring_is_asked_to_keep_whole_is_kept_whole_too()
    {
        using FuseWorkers none = new(0);
        int missed = 0;
        for (int i = 0; i < 3000; i++)
        {
            SwapInput swap = new(new FuseChainVoice(new Level(StandIn), [])) { AtAnyFrame = true };
            FuseBranch ring = new(new FuseChainVoice(swap, [Nothing()]), none, FuseBranch.ChunkFrames * 64);
            AheadInput ahead = new(new FuseChainVoice(new Level(7), [Nothing()]), none);
            FuseBranch under = Assert.IsType<FuseBranch>(ahead.Rings[0]);
            Assert.True(swap.ComeIn(new FuseChainVoice(ahead, []), 0, 0));
            using Barrier start = new(2);
            Thread writer = new(() =>
            {
                start.SignalAndWait();
                ring.TryFill();
            });
            writer.Start();
            start.SignalAndWait();
            ring.KeepWhole();
            writer.Join();
            ring.TryFill();   // the writer looks once more before its next pull
            if (!under.KeepsWhole) missed++;
            ring.RetireAll();
            under.RetireAll();
        }

        Assert.Equal(0, missed);
    }

    // Pins: a ring that is kept whole gave fewer frames while a ring under it was moved, and a sum threw the count away: the sum went on, the ring did not, so that input was late from then on
    [Fact]
    public void An_input_of_a_sum_that_was_on_its_way_is_in_time_when_it_comes()
    {
        using ManualResetEventSlim go = new(false);
        SlowToMove moved = new(0) { Before = to => { if (to == 10_000) go.Wait(TimeSpan.FromSeconds(20)); } };
        AheadInput under = new(new FuseChainVoice(moved, [Nothing()]), FuseWorkers.ForStudio!);
        Dictionary<string, FuseChainVoice> inputs = new() { ["in1"] = new FuseChainVoice(under, [Nothing()]) };
        SendSource send = new(new BlockNode { Type = "send", Name = "s" }, inputs, sendOutput: false, workers: FuseWorkers.ForStudio);
        try
        {
            FuseBranch ring = Assert.IsType<FuseBranch>(send.Rings[0]);
            ring.KeepWhole();   // as a cut or a page does that reads this branch in another place
            send.SeekTo(10_000);
            Assert.True(SpinWait.SpinUntil(() => !ring.Seeking, TimeSpan.FromSeconds(20)));   // it is there itself; the ring under it is not, and it waits for that one
            Assert.True(under.Rings[0]!.Seeking);
            int[] got = new int[2 * 512];
            int at = 0;
            for (int i = 0; i < 4; i++, at += 512)
            {
                Assert.Equal(512, send.Pull(got, 512));   // heard meanwhile: the sum goes on
                Assert.All(got, x => Assert.Equal(0, x));
            }

            go.Set();
            Assert.True(SpinWait.SpinUntil(() => !ring.Seeking && ring.FillShare > 0.2, TimeSpan.FromSeconds(20)));
            bool sounds = false;
            for (int i = 0; i < 40; i++, at += 512)
            {
                // no faster than the worker fills: a pull from an empty ring is one more miss, which is not what is looked at here
                Assert.True(SpinWait.SpinUntil(() => ring.FillShare > 0.2, TimeSpan.FromSeconds(20)));
                Assert.Equal(512, send.Pull(got, 512));
                for (int f = 0; f < 512; f++)
                {
                    if (got[2 * f] == 0) continue;
                    sounds = true;
                    Assert.True(got[2 * f] == SlowToMove.ValueAt(10_000 + at + f), $"frame {at + f} is {got[2 * f]}, not {SlowToMove.ValueAt(10_000 + at + f)}");
                }
            }

            Assert.True(sounds);
        }
        finally
        {
            go.Set();
            send.RetireAll();
        }
    }

    // Pins: a thread that may wait looked again for as long as the next run had no pages, no chain was moving and every voice said it was ready. A voice that says so
    // and gives nothing (a swap that leaves its branch to the writer above, a ring that waits for one under it) kept that thread there at full speed
    [Theory]
    [InlineData(false, 512)]   // a map that reads past the end of its input: those frames are silence, the run comes
    [InlineData(true, 0)]
    public void A_run_whose_pages_do_not_come_does_not_keep_the_thread_that_pulls(bool givesNothing, int frames)
    {
        IFuseInput input = givesNothing ? new SaysReady() : new Level(StandIn);
        TimeSource source = new(new Later(givesNothing ? 0 : 150_000), [(new FuseChainVoice(input, []), 100_000, 0)], floats: false, mono: false);
        int got = -1;
        Thread pulls = new(() =>
        {
            bool waiting = FuseWorkers.BeginWait(patienceMs: 250);
            try
            {
                got = source.Pull(new int[2 * 512], 512);
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }
        })
        { IsBackground = true };
        pulls.Start();
        Assert.True(pulls.Join(TimeSpan.FromSeconds(20)), "the pull never came back");
        Assert.Equal(frames, got);
        source.RetireAll();
    }

    // ready whenever it is asked, and it never gives a frame
    private sealed class SaysReady : IFuseInput
    {
        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 4096;

        public long NextFrame() => 0;

        public int Pull(Span<int> into, int frames) => 0;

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

    // every frame is the frame of its input that many frames on
    private sealed class Later(long by) : TimeMap
    {
        public override long Length => 100_000;

        public override void Reads(long at, int frames, List<(int Input, long From, long To)> into) => into.Add((0, by + at, by + at + frames));

        public override void Render(long at, int channel, ITimeFrames source, Span<double> into) => into.Clear();
    }

    private const int StandIn = 5;   // what plays before a branch is in: no silence, which would be a gap

    private static AheadInput ThreeRings()
    {
        AheadInput last = new(new FuseChainVoice(new SlowToMove(1000, slow: 4), [Nothing()]), FuseWorkers.ForStudio!);
        AheadInput middle = new(new FuseChainVoice(last, [Nothing()]), FuseWorkers.ForStudio!);
        return new AheadInput(new FuseChainVoice(middle, [Nothing()]), FuseWorkers.ForStudio!);
    }

    // every frame a source gives, read by a thread that may wait: nothing for a while is fine, a frame of another place is not
    // (silentUntil: up to there a branch may not be in yet; once it sounds it stays, and is where it should be)
    private static void AssertFrames(IFuseInput source, int frames, Func<int, int> place, int silentUntil = 0, Action<int>? before = null)
    {
        bool waiting = FuseWorkers.BeginWait(patienceMs: 250);
        try
        {
            int[] got = new int[2 * 512];
            int empty = 0;   // each one waited a while already
            bool sounds = false;
            for (int at = 0; at < frames;)
            {
                before?.Invoke(at);
                int n = source.Pull(got, 512);
                if (n == 0) Assert.True(++empty < 1000, $"nothing came at frame {at}");
                for (int f = 0; f < n; f++)
                {
                    sounds |= got[2 * f] != StandIn;
                    if (!sounds && at + f < silentUntil) continue;
                    int want = SlowToMove.ValueAt(place(at + f));
                    if (got[2 * f] != want) Wrong($"frame {at + f} is {got[2 * f]}, not {want}");
                }

                at += n;
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            source.RetireAll();
        }

        // what the rings counted, to read a red by. Underruns alone do not say that the machine was late: a ring that is read while one under it is still being moved counts the
        // same. So nothing is tried again here: that made this test green on the fault it is for. HeldRingTests shows what a late worker does
        void Wrong(string what)
        {
            IReadOnlyList<FuseBranch> rings = new FuseChainVoice(source, []).Branches(throughSwaps: true);
            (long late, long gaps, long faults) = (rings.Sum(r => r.Underruns), rings.Sum(r => r.SeekGaps), rings.Sum(r => r.Faults));
            Assert.Fail($"{what}; {rings.Count} rings, {late} underruns, {gaps} gaps after a seek, {faults} faults");
        }
    }

    // every frame has a value of its own, never silence; its first moves take long, as that of an instrument that plays up to a far place
    private sealed class SlowToMove(int milliseconds, int slow = 1) : IFuseInput
    {
        private long frame;
        private int moves;

        public static int ValueAt(long frame) => 1 + (int)(frame % 30_011);

        public Action<long>? Before { get; init; }   // runs in a move, before it

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            for (int f = 0; f < frames; f++) into[2 * f] = into[(2 * f) + 1] = ValueAt(frame + f);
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
            Before?.Invoke(to);

            // test-pattern-ok: this input is slow on purpose; no result depends on how long it takes
            if (Interlocked.Increment(ref moves) <= slow && milliseconds > 0) Thread.Sleep(milliseconds);
            frame = to;
        }
    }

    // after silence in its sound everything it gives is louder, until it is emptied: an echo or a compressor that never lets go
    private sealed class Remembers(Action gap) : IStreamingEffect
    {
        private bool heard;
        private long frames;

        public long LastGap { get; private set; }

        public string BlockType => "remembers";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int n)
        {
            for (int f = 0; f < n; f++)
            {
                frames++;
                if (interleaved[2 * f] == 0)
                {
                    if (!heard) gap();
                    heard = true;
                    LastGap = frames;
                }

                if (heard) (interleaved[2 * f], interleaved[(2 * f) + 1]) = (interleaved[2 * f] + 7, interleaved[(2 * f) + 1] + 7);
            }
        }

        public void Reset() => (heard, frames) = (false, 0);
    }

    private static TimeSource Turned(FuseChainVoice under, int warm = 0)
    {
        Func<string, string> none = _ => string.Empty;
        TimeMap map = TimeMap.Of("reverse", none, 200_000, -1, new StreamTiming(1, 88200, 44100, 44100, 4, 2, false, false), Ample.Audio.Engine.SampleMath.Precise, floats: false)!;
        return new TimeSource(map, [(under, 200_000, warm)], floats: false, mono: false);
    }

    [Theory]
    [InlineData("reverse", "")]
    [InlineData("rewind", "events \"at 1.5s scratch 0.4s back 0.8s\"")]
    [InlineData("chop", "slices \"0 0.5\"")]
    public void In_a_song_with_another_tempo_later_a_block_plays_its_take_and_says_that_this_is_why(string type, string values)
    {
        string song = Song(4, type, values).Replace("tempo 120", "tempo 120  tempo 90 at 3", StringComparison.Ordinal);
        AmpleDocument parsed = session!.Parse(song);
        Assert.NotNull(parsed.Project?.Timeline);
        FusePlan plan = PlanOf(parsed, "turned");
        Assert.Null(plan.Timed);
        Assert.Contains("The tempo or the meter of this song changes later", plan.Why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("reverse", "enabled off")]
    [InlineData("cut", "end 2")]
    [InlineData("rewind", "")]
    public void A_block_that_reads_every_frame_at_its_own_place_keeps_its_own_twin(string type, string values)
    {
        AmpleDocument parsed = session!.Parse(Song(4, type, values));
        FusePlan plan = PlanOf(parsed, "turned");
        Assert.Null(plan.Timed);
        Assert.Contains("turned", plan.Live);
    }

    [Fact]
    public void A_branch_that_comes_in_later_under_a_reverse_is_heard_wherever_it_plays()
    {
        // Pulse: the sound under the block is not made yet when it begins to play. The line it would wait for is behind the reader, which reads backwards
        SwapInput swap = new(new FuseChainVoice(new Level(0), []));
        TimeSource source = Turned(new FuseChainVoice(swap, []));
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[2 * 512];
            for (int at = 0; at < 50_000;) at += Pulled(source, got);
            Assert.All(got, s => Assert.Equal(0, s));
            Assert.True(swap.ComeIn(new FuseChainVoice(new Level(500), []), 88200, 0));
            int until = 0;
            while (got[^1] != 500 && until < 50_000) until += Pulled(source, got);
            Assert.True(until < 5000, $"it is heard after {until} frames");
            for (int at = until; at < 140_000;)
            {
                at += Pulled(source, got);
                Assert.All(got, s => Assert.Equal(500, s));
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
        }

        static int Pulled(TimeSource source, int[] into)
        {
            int n = source.Pull(into, 512);
            Assert.True(n > 0);
            into.AsSpan(n * 2).Fill(into[(n * 2) - 1]);
            return n;
        }
    }

    [Theory]
    [InlineData("trim", "", 1)]
    [InlineData("chop", "", 1)]
    [InlineData("chop", "slices \"0 0.5\"", 0)]
    [InlineData("reverse", "", 0)]
    public void The_blocks_that_measure_their_sound_first_are_known(string type, string values, int count)
    {
        AmpleDocument parsed = session!.Parse(Song(4, type, values));
        Assert.Equal(count, FuseChainHost.MeasuredTimes(PlanOf(parsed, "turned"), parsed, session.Spec).Count());
    }

    [Fact]
    public async Task Values_the_build_refuses_play_from_the_take_with_the_reason()
    {
        string song = Song(4, "rewind", "events \"at 1.5s scratch 0.4s back 0.8s\"\n  sound fx");
        AmpleDocument parsed = session!.Parse(song);
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, PlanOf(parsed, "turned"), FuseChainHost.ChainRate(parsed), 2, [], toTake);
        Assert.Contains("fx input", toTake["turned"], StringComparison.Ordinal);
    }

    private FusePlan PlanOf(AmpleDocument parsed, string target) =>
        FuseChainHost.PlayedPlan(parsed, session!.Spec, target, new FuseChainHost.Played(FuseChainHost.ChainRate(parsed), 0), new FuseSettings())!.Plan;

    private static float One(int sample) => BitConverter.Int32BitsToSingle(sample);

    private static void Loud(int[] take, bool floats) => Assert.Contains(take, s => floats ? Math.Abs(One(s)) > 0.01 : Math.Abs(s) > 300);

    // the frames that were played against those of the take from a place on, round its end
    private static void Same(int[] take, int[] got, long from)
    {
        for (int i = 0; i < got.Length; i++)
        {
            long at = ((from * 2) + i) % take.Length;
            if (got[i] != take[at]) Assert.Fail($"frame {i / 2} after {from} of {take.Length / 2}: live {got[i]}, build {take[at]}");
        }
    }

    private async Task<Tree> TreeOf(string song, string target)
    {
        AmpleDocument parsed = session!.Parse(song);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        FusePlan plan = PlanOf(parsed, target);
        List<Stream> opened = [];
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        FuseChainVoice? voice = await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, FuseChainHost.ChainRate(parsed), 2, opened, toTake);
        Assert.NotNull(voice);
        return new Tree(song, plan, voice, voice.GiveFloat(), toTake, opened);
    }

    private async Task<int[]> TakeOf(string song, string block, bool floats)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels, width = floats ? 4 : 2;
        Assert.Equal(floats, reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat);
        byte[] bytes = new byte[reader.Length];
        int frames = reader.Read(bytes, 0, bytes.Length) / (width * channels);
        int[] result = new int[frames * 2];
        for (int i = 0; i < result.Length; i++)
        {
            int at = (((i / 2) * channels) + Math.Min(i % 2, channels - 1)) * width;
            result[i] = floats ? BitConverter.ToInt32(bytes, at) : BitConverter.ToInt16(bytes, at);
        }

        return result;
    }

    // it has nothing each time it comes to a place, until whoever reads it has counted a gap: late by the count and not by a clock
    private sealed class LateAt(long from, long to) : IFuseInput
    {
        private long frame;
        private long since = -1;   // the gaps at the moment it came there

        public Func<long> Gaps { get; set; } = () => 0;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous()
        {
            if (frame < from) return (int)Math.Min(4096, from - frame);
            if (frame >= to) return 4096;
            if (since < 0) since = Gaps();
            return Gaps() > since ? 4096 : 0;
        }

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            int n = Math.Min(frames, Contiguous());
            into[..(n * 2)].Fill(500);
            frame += n;
            if (frame >= to) since = -1;
            return n;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long place) => (frame, since) = (place, -1);
    }

    // late at a place before the page the first two times, and inside the page every time but the first; each time until a gap was counted
    private sealed class LateTries(long before, long inside) : IFuseInput
    {
        private long frame;
        private long since = -1;   // the gaps when it began to wait, or -1
        private int early;   // how often it was late before the page
        private bool passed;   // the first time through the page
        private bool done;   // it waited at this place already
        private int insides;

        public int Inside => Volatile.Read(ref insides);

        public Func<long> Gaps { get; set; } = () => 0;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous()
        {
            bool waits = !done && ((frame == before && early < 2) || (frame == inside && passed));
            if (waits)
            {
                if (since < 0) since = Gaps();
                if (Gaps() <= since) return 0;
                (since, done) = (-1, true);
                if (frame == before) early++;
                else Interlocked.Increment(ref insides);
            }

            return (int)Math.Min(4096, frame < before ? before - frame : frame < inside ? inside - frame : 4096);
        }

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            int n = Math.Min(frames, Contiguous());
            into[..(n * 2)].Fill(500);
            if (n > 0 && frame == inside) passed = true;
            if (n > 0) done = false;
            frame += n;
            return n;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long place) => (frame, since, done) = (place, -1, false);
    }

    private sealed class Level(int value) : IFuseInput
    {
        private long frame;
        private System.Diagnostics.Stopwatch? since;

        public TimeSpan Asleep { get; set; }   // it has nothing this long from the first time it is asked

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 44100;

        public int Contiguous() => (since ??= System.Diagnostics.Stopwatch.StartNew()).Elapsed < Asleep ? 0 : 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            if (Contiguous() == 0) return 0;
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

        public void SeekTo(long to) => frame = to;
    }

    private sealed class Tree(string song, FusePlan plan, FuseChainVoice voice, bool floats, Dictionary<string, string> toTake, List<Stream> opened) : IAsyncDisposable
    {
        public string Song => song;

        public FusePlan Plan => plan;

        public FuseChainVoice Voice => voice;

        public bool Floats => floats;

        public IReadOnlyDictionary<string, string> ToTake => toTake;

        public int[] Play(int frames)
        {
            int[] got = new int[frames * 2];
            bool waiting = FuseWorkers.BeginWait();
            try
            {
                for (int at = 0; at < frames;)
                {
                    Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), $"nothing is ready at frame {at}");
                    at += voice.Pull(got.AsSpan(at * 2, Math.Min(441, frames - at) * 2), Math.Min(441, frames - at));
                }
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }

            return got;
        }

        public ValueTask DisposeAsync()
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
