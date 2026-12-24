using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the Delay Llama (plan/pulse/segments-on-demand.md T6): the formant voice, played by the notes, sample for sample as Build makes it. Every
/// case builds the song fresh and compares the twin's frames with the take, bit for bit: the whole take, a start in the middle from a saved state, the planner's
/// ranges and the segments the jobs make; and the segment keys must change whenever the sound does.
/// </summary>
public sealed class PulseLlamaTwinTests(ITestOutputHelper output)
{
    private const int Bars = 6;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    // a line that wanders: notes that touch (a glide), notes that overlap (the last one wins), a gap (bar 3 is empty: the release and the idle voice), a note across a bar line,
    // an odd length and a velocity that moves; an edited bar changes its pitch
    private static string Melody(int bars, int? editBar = null)
    {
        List<string> notes = [];
        for (int b = 1; b <= bars; b++)
        {
            if (b == 3) continue;
            int shift = b - 1 == editBar ? 5 : 0;
            notes.Add($"{b}:0:1.5:{57 + ((b * 3) % 7) + shift}:{70 + (b * 5)}");
            notes.Add($"{b}:1:1:{60 + ((b * 5) % 9)}:100");
            notes.Add($"{b}:2.5:0.75:{55 + (b % 5)}:{60 + (b * 7)}");
            if (b % 2 == 1) notes.Add($"{b}:3.25:0.75:{64 + (b % 4)}:90");
        }

        return string.Join(' ', notes);
    }

    private static string Song(string llama, int bars = Bars, int? editBar = null, string header = "", string extra = "", string notesLine = "") =>
        (header.Length == 0 ? P.Header() : header)
        + $"midi-clip tune at 1 for {bars} {{\n  notes \"{(notesLine.Length == 0 ? Melody(bars, editBar) : notesLine)}\"\n}}\n"
        + $"delay-llama llama at 1 for {bars} {{\n{llama}  from tune.notes -> notes\n}}\n{extra}"
        + "master master {\n  from llama.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Llama, short[][] Master, int Channels);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["tune"] = P.NotesOf(rig, report, "tune") };
        return new Built(doc, notes, P.Take(rig, report, "llama"), P.Take(rig, report, "master"), 2);
    }

    [Fact]
    public async Task A_quick_start_in_the_middle_of_a_llama_take_is_Builds_take()
    {
        // its voices, random stream and echo lines build up from frame 0: a quick start plays it from there, once, and goes on from where it stood
        Built built = await BuildAsync(Song(string.Empty));
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 28, P.Bar, maxSegmentBars: 1), new StateLedger());
        foreach ((long a, long b) in new[] { (3L * P.Bar + 123, 4L * P.Bar), (4L * P.Bar, 5L * P.Bar), (1L * P.Bar + 7, 2L * P.Bar) })
        {
            Assert.Equal(0, P.Differ(planner.ApproxRange("llama", a, b, 1, 2, null, CancellationToken.None).Frames, built.Llama, a, b));
        }
    }

    private static IStreamingInstrument Twin(Built built, string block = "llama", int bars = Bars)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == block);
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], built.Notes["tune"], TimingOf(built), bars,
            BuildEngine.SongSeed(built.Doc, node), string.Empty) ?? throw new InvalidOperationException("no twin");
    }

    // the song's stated version, as Build hands it to the renderer
    private static StreamTiming TimingOf(Built built) => new(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(built.Doc.Project), FloatTakes: false, FloatAll: false);

    // frames [from, to) in buffers of an odd size; a mono take is written on both channels
    private static short[][] Play(IStreamingInstrument twin, long from, long to, int buffer = 777)
    {
        short[][] y = [new short[to - from], new short[to - from]];
        int[] chunk = new int[2 * buffer];
        for (long at = from; at < to; at += buffer)
        {
            int n = (int)Math.Min(buffer, to - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at - from + f] = (short)chunk[2 * f];
                y[1][at - from + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    private static readonly string[] Plain = [""];

    public static TheoryData<string> Shapes => new()
    {
        string.Empty,
        "  unison 3\n  detune 18\n  spread 80%\n  echo 30%\n  vibrato 55%\n  vibrato_rate 6.3 Hz\n  gain -9 dB\n",
        "  vowel auto(1:20, 3:80, 5:40)\n  voice 38\n  mouth lfo(4, 20, 95)\n  glide 0 ms\n  breath 70%\n  leveler 100%\n",
        "  vowel e\n  unison 7\n  detune 40\n  echo auto(1:0, 3:60, 6:20)\n  vibrato auto(1:10, 4:90)\n  vibrato_rate auto(1:3, 6:9)\n  gain auto(1:-30, 3:-10, 6:-6)\n",
        "  unison 2\n  spread auto(1:0, 4:100)\n  detune auto(1:5, 5:60)\n  breath auto(2:0, 4:100)\n  leveler auto(1:0, 4:100)\n  glide auto(1:20, 4:400)\n",
        "  attack auto(1:5, 4:300)\n  decay env(1, 2, 2, 1, 50, 400)\n  sustain auto(1:100, 5:30)\n  release lfo(2, 40, 900)\n  glide 300 ms\n  echo 100%\n",
        "  echo auto(1:0, 4:70)\n",
        "  enabled off\n",
        // loud: the end of the voice works on every peak, the clean limit of ample 3 and the knee of ample 1 and 2 (the header is ample 1)
        "  gain 6 dB\n  mouth 100\n  leveler 0%\n  limit clean\n",
        "  gain 6 dB\n  mouth 100\n  leveler 0%\n",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_plays_the_take_of_the_voice_bit_for_bit_in_any_buffer_size(string llama)
    {
        Built built = await BuildAsync(Song(llama));
        long length = built.Llama[0].LongLength;
        Assert.Equal((long)Bars * P.Bar, length);
        foreach (int buffer in new[] { 777, 1, 4410 })
        {
            IStreamingInstrument twin = Twin(built);
            Assert.Equal(length, twin.LengthFrames);
            long to = buffer == 1 ? 3000 : length;
            Assert.Equal(0, P.Differ(Play(twin, 0, to, buffer), built.Llama, 0, to));
        }

        Assert.Equal(llama.Contains("enabled off", StringComparison.Ordinal) ? 1 : (llama.Contains("unison 3", StringComparison.Ordinal) || llama.Contains("unison 7", StringComparison.Ordinal)
            || llama.Contains("unison 2", StringComparison.Ordinal) || llama.Contains("echo", StringComparison.Ordinal)) ? 2 : 1, Twin(built).Channels);
        if (!llama.Contains("enabled off", StringComparison.Ordinal)) Assert.Contains(built.Llama[0], v => v != 0);
    }

    [Fact]
    public async Task A_note_with_a_fine_pitch_and_a_bend_is_sung_as_Build_sings_it()
    {
        string notes = "1:0:2:60:100;fine=35 2:0:3:64:100;bend=300 3:0:2:67:90 4:1:2:62:100;fine=-20;bend=-200";
        Built built = await BuildAsync(Song("  echo 20%\n", notesLine: notes));
        IStreamingInstrument twin = Twin(built);
        Assert.Equal(0, P.Differ(Play(twin, 0, built.Llama[0].LongLength), built.Llama, 0, built.Llama[0].LongLength));
        Assert.Contains("bend=", ((IWindowedInstrument)twin).Window(0, P.Bar, 0), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_seed_is_the_blocks_own_and_a_changed_master_seed_is_followed()
    {
        Built a = await BuildAsync(Song("  vibrato 60%\n"));
        Built b = await BuildAsync(Song("  vibrato 60%\n", header: "composition \"plan\" { ample 1  tempo 120  master-seed 8 }\n"));
        Assert.NotEqual(a.Llama[0], b.Llama[0]);   // the voice reads its seed (the vibrato's wobble), so the twin must too
        foreach (Built built in new[] { a, b }) Assert.Equal(0, P.Differ(Play(Twin(built), 0, 4 * P.Bar), built.Llama, 0, 4 * P.Bar));
        BlockNode node = a.Doc.Blocks.Single(n => n.Name == "llama");
        Assert.NotEqual(0UL, BuildEngine.SongSeed(a.Doc, node));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  unison 3\n  echo 40%\n  vowel auto(1:10, 4:90)\n  vibrato_rate 7 Hz\n")]
    [InlineData("  gain 6 dB\n  mouth 100\n  leveler 0%\n  limit clean\n")]
    [InlineData("  unison 5\n  detune 33\n  echo auto(1:20, 5:70)\n  gain auto(1:-20, 5:-8)\n  glide auto(1:10, 5:500)\n")]
    [Trait("Speed", "Slow")]
    public async Task A_start_in_the_middle_from_the_saved_state_is_the_take(string llama)
    {
        Built built = await BuildAsync(Song(llama));
        long length = built.Llama[0].LongLength;
        IStreamingInstrument recorder = Twin(built);
        // the places: odd frames inside a note, in a glide, in the empty bar 3, across a bar line, in the echo tail, and the very first frame
        long[] places = [0, P.Bar + 1234, (2 * P.Bar) + 55555, (3 * P.Bar) + 7, (4 * P.Bar) - 301, (5 * P.Bar) + 40001];
        Dictionary<long, long[]> saved = [];
        long at = 0;
        foreach (long place in places)
        {
            Play(recorder, at, place);
            at = place;
            saved[place] = ((ISeekableInstrument)recorder).SaveState();
        }

        foreach (long place in places)
        {
            ISeekableInstrument twin = (ISeekableInstrument)Twin(built);
            bool exact = twin.SkipTo(place);
            Assert.Equal(place == 0, exact);   // only the first frame needs no state
            if (!exact) twin.RestoreState(saved[place]);
            long to = Math.Min(length, place + 60001);
            Assert.Equal(0, P.Differ(Play(twin, place, to, 513), built.Llama, place, to));
        }

        // without the state the start is not the take (the case would prove nothing if it were)
        ISeekableInstrument cold = (ISeekableInstrument)Twin(built);
        cold.SkipTo(places[1]);
        Assert.True(P.Differ(Play(cold, places[1], places[1] + 20000), built.Llama, places[1], places[1] + 20000) > 0);
    }

    [Fact]
    public async Task A_saved_state_is_the_same_wherever_it_was_played_from_and_does_not_leak_between_twins()
    {
        Built built = await BuildAsync(Song("  unison 2\n  echo auto(1:10, 6:60)\n  vowel auto(1:0, 2:50, 3:100, 4:20)\n"));
        long place = (2 * P.Bar) + 4321;
        ISeekableInstrument one = (ISeekableInstrument)Twin(built), two = (ISeekableInstrument)Twin(built);
        Play(one, 0, place, 1000);
        Play(two, 0, place, 313);
        long[] a = one.SaveState(), b = two.SaveState();
        Assert.Equal(a, b);   // the state is a function of the frames played, not of the buffers
        long[] before = [.. a];
        Play(one, place, place + 5000);
        Assert.Equal(before, a);   // a saved state is a copy
        Assert.Throws<ArgumentException>(() => ((ISeekableInstrument)Twin(built, bars: Bars)).RestoreState([1, 2, 3]));
        one.Restart();
        Assert.Equal(0, one.Position);
        Assert.Equal(0, P.Differ(Play(one, 0, 9000), built.Llama, 0, 9000));
    }

    private static readonly (long A, long B)[] Ranges =
        [(0, P.Bar), (P.Bar + 1234, (2 * P.Bar) + 99), ((2 * P.Bar) + 55555, (3 * P.Bar) + 33333), ((3 * P.Bar) - 5, (3 * P.Bar) + 7), ((4 * P.Bar) + 1, (4 * P.Bar) + 22050),
            ((5 * P.Bar) + 40001, 6L * P.Bar)];

    [Theory]
    [InlineData("")]
    [InlineData("  unison 3\n  echo 40%\n  mouth auto(1:20, 5:90)\n  spread 90%\n")]
    // loud: the planner hands the twin the song's version, so the knee of the ample 1 header is the one Build bent with
    [InlineData("  gain 6 dB\n  mouth 100\n  leveler 0%\n")]
    [Trait("Speed", "Slow")]
    public async Task The_planner_gives_any_range_exactly_from_the_start_a_checkpoint_and_through_the_master(string llama)
    {
        Built built = await BuildAsync(Song(llama));
        long length = built.Llama[0].LongLength;
        // strategy 3: from the first frame
        Planner sequential = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart);
        Assert.Equal(length, sequential.Length("llama"));
        foreach ((long a, long b) in Ranges) Assert.Equal(0, P.Differ(sequential.Range("llama", a, b), built.Llama, a, b));
        // strategies 1 and 2: the state of the bar line from the ledger, the rest from the notes
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        foreach ((long a, long b) in Ranges.Reverse()) Assert.Equal(0, P.Differ(planner.Range("llama", a, b), built.Llama, a, b));
        Assert.True(ledger.Advanced > 0);
        Assert.Equal(0, planner.Approximate);
        Assert.Equal(0, P.Differ(planner.Range("master", P.Bar * 2, P.Bar * 4), built.Master, P.Bar * 2, P.Bar * 4));
        output.WriteLine($"{ledger.Advanced} bars advanced, {planner.Restored} restored, {ledger.StateBytes / 1024} KB of state");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_segments_the_jobs_make_play_as_Builds_take()
    {
        Built built = await BuildAsync(Song("  unison 2\n  echo 30%\n  vowel auto(1:10, 5:90)\n", bars: 8));
        const int Frame = P.Bar;
        long length = built.Llama[0].LongLength;
        SegmentStore store = new(1L << 28, Frame);
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, 8, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        using SegmentScheduler scheduler = new(2);
        SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
        SegmentInput input = new(store, (a, z) => jobs.KeyOf("llama", a, z), planner.Length("llama"), windowBars: 4);
        input.Feed();
        SegmentTicket first = jobs.Ensure("llama", input, ["llama"], SegmentClass.Interactive, 0)!;
        Assert.True(first.Wait(Patience), "first window");
        Assert.True(first.End == SegmentJobEnd.Done, $"{first.End} {first.Error}");
        short[] l = new short[length], r = new short[length];
        int got = 0;
        DateTime end = DateTime.UtcNow + Patience;
        while (got < length)
        {
            Assert.True(DateTime.UtcNow < end, $"stuck at {got}");
            got += input.Pull(l.AsSpan(got, (int)Math.Min(4096, length - got)), r.AsSpan(got, (int)Math.Min(4096, length - got)));
            jobs.Pump("llama", input, ["llama"], SegmentClass.Interactive, 0);
            Thread.Sleep(1);
        }

        // Build's take of the voice, two channels (the take of a stereo voice)
        Assert.Equal(0, P.Differ([l, r], built.Llama, 0, length));
    }

    // soundness: where two songs' keys of a bar are equal their sound is equal; precision: the bars before an edit keep their key
    private static (int Differ, int Same) Keys(string label, Built a, Built b, int firstChanged)
    {
        StateLedger ledger = new();
        Planner ka = new(EngineRig.Spec, a.Doc, a.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        Planner kb = new(EngineRig.Spec, b.Doc, b.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        int differ = 0, same = 0;
        for (int m = 0; m < Bars; m++)
        {
            long from = (long)m * P.Bar, to = from + P.Bar;
            bool keyEqual = ka.SegKey("llama", from, to) == kb.SegKey("llama", from, to);
            bool soundEqual = P.Differ([a.Llama[0][(int)from..(int)to], a.Llama[1][(int)from..(int)to]], b.Llama, from, to) == 0;
            Assert.True(!keyEqual || soundEqual, $"{label}: bar {m + 1} has the same key and another sound");
            if (m < firstChanged) Assert.True(keyEqual, $"{label}: bar {m + 1} is before the edit and should keep its key");
            if (keyEqual) same++;
            else differ++;
        }

        return (differ, same);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [Trait("Speed", "Slow")]
    public async Task A_note_edit_changes_the_keys_from_its_bar_and_never_leaves_a_changed_sound_with_its_old_key(int editBar)
    {
        const string Llama = "  unison 2\n  echo 35%\n  vibrato 40%\n";
        Built baseSong = await BuildAsync(Song(Llama));
        Built edited = await BuildAsync(Song(Llama, editBar: editBar));
        (int differ, int same) = Keys($"edit at {editBar}", baseSong, edited, editBar);
        Assert.True(differ > 0, "the edit has to change a key");
        output.WriteLine($"edit at bar {editBar + 1}: {differ} bars changed their key, {same} kept it");
    }

    [Theory]
    [InlineData("  vowel 20\n", "  vowel 80\n")]
    [InlineData("  echo 20%\n", "  echo 25%\n")]
    [InlineData("  vowel auto(1:20, 5:80)\n", "  vowel auto(1:20, 5:81)\n")]
    [InlineData("  unison 2\n", "  unison 3\n")]
    [Trait("Speed", "Slow")]
    public async Task A_changed_value_changes_every_key(string before, string after)
    {
        Built a = await BuildAsync(Song(before)), b = await BuildAsync(Song(after));
        Assert.NotEqual(a.Llama[0], b.Llama[0]);
        (int differ, int same) = Keys(after.Trim(), a, b, 0);
        Assert.Equal(Bars, differ);
        Assert.Equal(0, same);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_new_master_seed_changes_every_key()
    {
        Built a = await BuildAsync(Song("  vibrato 60%\n")), b = await BuildAsync(Song("  vibrato 60%\n", header: "composition \"plan\" { ample 1  tempo 120  master-seed 8 }\n"));
        (int differ, _) = Keys("seed", a, b, 0);
        Assert.Equal(Bars, differ);
    }

    [Fact]
    public async Task The_same_notes_at_another_bar_are_another_key_only_when_a_curve_reads_the_place()
    {
        // bars 1 and 3 hold the same note; with a curve on the vowel the sound of bar 3 is not the sound of bar 1, so a state that went through bar 1 must not be reused
        string notes = "1:0:3:60:100 3:0:3:60:100";
        Built flat = await BuildAsync(Song(string.Empty, 4, notesLine: notes));
        Built curved = await BuildAsync(Song("  vowel auto(1:0, 4:100)\n", 4, notesLine: notes));
        string Window(Built b, int bar) => ((IWindowedInstrument)Twin(b, bars: 4)).Window((long)bar * P.Bar, (long)(bar + 1) * P.Bar, bar);
        // the notes of the two bars are written differently (their start differs): the curve's place is what a key needs besides them
        Assert.Contains("bar=0;", Window(curved, 0), StringComparison.Ordinal);
        Assert.Contains("bar=2;", Window(curved, 2), StringComparison.Ordinal);
        Assert.DoesNotContain("bar=", Window(flat, 2), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_voice_the_twin_cannot_follow_is_refused_not_approximated()
    {
        // a control on a value: Build works the control out before the block renders, the twin would read its name
        Built built = await BuildAsync(P.Header() + "midi-clip tune at 1 for 2 {\n  notes \"1:0:2:60:100\"\n}\n"
            + "delay-llama llama at 1 for 2 {\n  vibrato 20%\n  from tune.notes -> notes\n}\nmaster master {\n  from llama.audio -> audio\n}\n");
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "llama");
        Assert.NotNull(StreamingInstruments.Create(node, EngineRig.Spec.Templates["delay-llama"], built.Notes["tune"], TimingOf(built), 2, 1, string.Empty));
        BlockNode curved = EngineRig.Parse(P.Header() + "midi-clip tune at 1 for 2 {\n  notes \"1:0:2:60:100\"\n}\n"
            + "delay-llama llama at 1 for 2 {\n  vibrato auto(1:zero, 2:3)\n  from tune.notes -> notes\n}\n").Blocks.Single(b => b.Name == "llama");
        Assert.Null(StreamingInstruments.Create(curved, EngineRig.Spec.Templates["delay-llama"], built.Notes["tune"], TimingOf(built), 2, 1, string.Empty));
    }

    [Fact]
    public async Task Notes_written_twice_are_one_note_for_a_restored_state()
    {
        // the owner of a frame is the last of two equal notes; the saved state names the note by what it is, so a restore into the second one does not strike again
        string notes = "1:0:3:60:100 1:0:3:60:100 1:3:1:64:90 2:0:2:62:100 2:0:2:62:100;fine=10 2:0:2:62:100;fine=10 3:0:4:57:100";
        Built built = await BuildAsync(Song("  glide 400 ms\n  vibrato 50%\n", 3, notesLine: notes));
        long length = built.Llama[0].LongLength;
        foreach (long place in new long[] { 30001, P.Bar + 17001, (2 * P.Bar) + 100 })
        {
            ISeekableInstrument recorder = (ISeekableInstrument)Twin(built, bars: 3);
            Play(recorder, 0, place);
            long[] state = recorder.SaveState();
            ISeekableInstrument twin = (ISeekableInstrument)Twin(built, bars: 3);
            Assert.False(twin.SkipTo(place));
            twin.RestoreState(state);
            long to = Math.Min(length, place + 70000);
            Assert.Equal(0, P.Differ(Play(twin, place, to), built.Llama, place, to));
        }
    }

    [Fact]
    public async Task A_changed_bend_changes_every_key_because_it_is_made_over_the_whole_take()
    {
        string bent = "1:0:2:60:100;bend=300 2:0:2:64:100 3:0:2:67:90 4:0:2:62:100", edit = "1:0:2:60:100;bend=300 2:0:2:64:100;bend=-600 3:0:2:67:90 4:0:2:62:100";
        Built a = await BuildAsync(Song("  vibrato 20%\n", notesLine: bent)), b = await BuildAsync(Song("  vibrato 20%\n", notesLine: edit));
        Assert.NotEqual(a.Llama[0], b.Llama[0]);
        (int differ, _) = Keys("bend", a, b, 0);
        Assert.Equal(Bars, differ);
    }
}
