using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the mda instruments and of the FM chip in Pulse (mda-epiano, mda-dx10, opl): the build's own engine, buffer by buffer, so the twin's frames are the take bit for bit
/// (the precedent of the Delay Llama, <see cref="PulseLlamaTwinTests"/>): the whole take in odd buffer sizes, a start in the middle from a saved state, the
/// planner's ranges through the master, and segment keys that change whenever the sound does.
/// </summary>
public sealed class PulseMdaTwinTests(ITestOutputHelper output)
{
    private const int Bars = 6;

    // chords and a line: notes that overlap, a gap (bar 3 is empty: release tails and dropped voices), low and high velocities
    private static string Melody(int bars, int? editBar = null)
    {
        List<string> notes = [];
        for (int b = 1; b <= bars; b++)
        {
            if (b == 3) continue;
            int shift = b - 1 == editBar ? 5 : 0;
            notes.Add($"{b}:0:1.5:{48 + ((b * 3) % 7) + shift}:{40 + (b * 13)}");
            notes.Add($"{b}:0:2:{60 + ((b * 5) % 9)}:100");
            notes.Add($"{b}:0:2:{64 + ((b * 5) % 9)}:90");
            notes.Add($"{b}:2.5:0.75:{72 + (b % 5)}:{30 + (b * 15)}");
            if (b % 2 == 1) notes.Add($"{b}:3.25:0.75:{84 + (b % 4)}:120");
        }

        return string.Join(' ', notes);
    }

    private static string Song(string type, string body, int bars = Bars, int? editBar = null, string notesLine = "") =>
        P.Header()
        + $"midi-clip tune at 1 for {bars} {{\n  notes \"{(notesLine.Length == 0 ? Melody(bars, editBar) : notesLine)}\"\n}}\n"
        + $"{type} keys at 1 for {bars} {{\n{body}  from tune.notes -> notes\n}}\n"
        + "master master {\n  from keys.audio -> audio\n}\n";

    private sealed record Built(AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Keys, short[][] Master);

    private static async Task<Built> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["tune"] = P.NotesOf(rig, report, "tune") };
        return new Built(doc, notes, P.Take(rig, report, "keys"), P.Take(rig, report, "master"));
    }

    private static IStreamingInstrument? MaybeTwin(Built built, int bars = Bars)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "keys");
        return StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], built.Notes["tune"], Ample.Testing.TwinTimings.Sixteen(1, P.Bar, P.Rate, P.Rate), bars,
            BuildEngine.SongSeed(built.Doc, node), string.Empty);
    }

    private static IStreamingInstrument Twin(Built built, int bars = Bars) => MaybeTwin(built, bars) ?? throw new InvalidOperationException("no twin");

    // frames [from, to) in buffers of an odd size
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

    public static TheoryData<string, string> Shapes => new()
    {
        { "mda-epiano", string.Empty },
        { "mda-epiano", "  preset tremolo\n  gain -6 dB\n" },
        { "mda-epiano", "  preset autopan\n  polyphony 0%\n  overdrive 60%\n  width 100%\n" },
        { "mda-epiano", "  hardness 100%\n  treble 90%\n  decay 10%\n  release 90%\n  tune -30 cents\n  rounding nearest\n" },
        { "mda-epiano", "  enabled off\n" },
        { "mda-dx10", string.Empty },
        { "mda-dx10", "  preset chiff-organ\n  vibrato 60 %\n  gain -6 dB\n" },
        { "mda-dx10", "  preset e-bass\n  octave 1\n  tune -30 cents\n  mod-thru 40%\n" },
        { "mda-dx10", "  enabled off\n" },
        { "opl", string.Empty },
        { "opl", "  preset wide-organ\n  gain -6 dB\n  voice { tremolo-depth high  vibrato-depth high }\n" },
        { "opl", "  op 1 { ratio 3  level 20  wave 1 }\n  op 2 { attack 9  release 4 }\n  voice { voices 2  feedback 4 }\n" },
        { "opl", "  file \"21 31 4F 00 F2 D2 52 73 00 00 0C 00\"\n" },
        { "opl", "  enabled off\n" },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_plays_the_take_bit_for_bit_in_any_buffer_size(string type, string body)
    {
        Built built = await BuildAsync(Song(type, body));
        long length = built.Keys[0].LongLength;
        Assert.Equal((long)Bars * P.Bar, length);
        foreach (int buffer in new[] { 777, 1, 64, 4410 })
        {
            IStreamingInstrument twin = Twin(built);
            Assert.Equal(type, twin.BlockType);
            Assert.Equal(length, twin.LengthFrames);
            long to = buffer == 1 ? 5000 : length;
            Assert.Equal(0, P.Differ(Play(twin, 0, to, buffer), built.Keys, 0, to));
        }

        if (!body.Contains("enabled off", StringComparison.Ordinal))
        {
            Assert.Contains(built.Keys[0], v => v != 0);
            if (type == "mda-epiano") Assert.NotEqual(built.Keys[0], built.Keys[1]);   // the pan by note: the take is stereo, and so is the twin
            else Assert.Equal(built.Keys[0], built.Keys[1]);   // the DX10 is mono, and these notes of the chip sit in the middle: the same on both sides
        }

        // past the end of the take the twin is silent
        IStreamingInstrument over = Twin(built);
        Play(over, 0, length);
        Assert.All(Play(over, length, length + 1000)[0], v => Assert.Equal(0, v));
    }

    [Theory]
    [InlineData("mda-epiano", "")]
    [InlineData("mda-epiano", "  preset tremolo\n  polyphony 10%\n")]
    [InlineData("mda-dx10", "")]
    [InlineData("mda-dx10", "  preset space-pad\n  vibrato 80 %\n")]
    [InlineData("opl", "  preset reed\n")]
    [InlineData("opl", "  preset wide-organ\n  voice { vibrato-depth high }\n")]
    [Trait("Speed", "Slow")]
    public async Task A_start_in_the_middle_from_the_saved_state_is_the_take(string type, string body)
    {
        Built built = await BuildAsync(Song(type, body));
        long length = built.Keys[0].LongLength;
        IStreamingInstrument recorder = Twin(built);
        // odd frames inside a chord, in the empty bar 3, just before a bar line, on a host block of 64, and the very first frame
        long[] places = [0, P.Bar + 1234, (2 * P.Bar) + 55555, (3 * P.Bar) + 7, (4 * P.Bar) - 301, (4 * P.Bar) + 6400, (5 * P.Bar) + 40001];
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
            Assert.Equal(0, P.Differ(Play(twin, place, to, 513), built.Keys, place, to));
        }

        // without the state the start is not the take (the case would prove nothing if it were)
        ISeekableInstrument cold = (ISeekableInstrument)Twin(built);
        cold.SkipTo(places[1]);
        Assert.True(P.Differ(Play(cold, places[1], places[1] + 20000), built.Keys, places[1], places[1] + 20000) > 0);
    }

    [Fact]
    public async Task A_saved_state_does_not_depend_on_the_buffers_and_is_a_copy()
    {
        Built built = await BuildAsync(Song("mda-epiano", "  preset autopan\n"));
        long place = (2 * P.Bar) + 4321;
        ISeekableInstrument one = (ISeekableInstrument)Twin(built), two = (ISeekableInstrument)Twin(built);
        Play(one, 0, place, 1000);
        Play(two, 0, place, 313);
        long[] a = one.SaveState(), b = two.SaveState();
        Assert.Equal(a, b);
        long[] before = [.. a];
        Play(one, place, place + 5000);
        Assert.Equal(before, a);
        Assert.Throws<ArgumentException>(() => ((ISeekableInstrument)Twin(built)).RestoreState([1, 2, 3]));
        one.Restart();
        Assert.Equal(0, one.Position);
        Assert.Equal(0, P.Differ(Play(one, 0, 9000), built.Keys, 0, 9000));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Notes_with_a_bend_are_bent_live()
    {
        // Build bends the whole take after the render (PitchBend.Apply): the twin does the same steps while it plays (BentTwinTests compares every type)
        Built bent = await BuildAsync(Song("mda-epiano", string.Empty, notesLine: "1:0:2:60:100;bend=200 2:0:2:64:100"));
        Assert.Equal(0, P.Differ(Play(Twin(bent), 0, 2 * P.Bar), bent.Keys, 0, 2 * P.Bar));
        Assert.Equal("mda-epiano", Twin(await BuildAsync(Song("mda-epiano", string.Empty, notesLine: "1:0:2:60:100 2:0:2:64:100"))).BlockType);
    }

    [Theory]
    [InlineData("mda-epiano")]
    [InlineData("mda-dx10")]
    [InlineData("opl")]
    public async Task A_note_played_live_sounds_on_top_of_the_take_and_ends_when_it_is_let_go(string type)
    {
        Built built = await BuildAsync(Song(type, type switch
        {
            "mda-epiano" => "  release 80 %\n",
            "opl" => "  op 2 { sustained on  release 10 }\n",
            _ => "  release 30 %\n",   // the DX10's 80 % rings 3 s
        }));
        IStreamingInstrument twin = Twin(built);
        long at = (2 * P.Bar) + 1000;   // bar 3 is empty in the take: only the tails of bar 2
        Play(twin, 0, at);
        Assert.True(twin.NoteOn(76, 110));
        short[][] held = Play(twin, at, at + 20000);
        double during = Gap(held, built.Keys, at);
        Assert.True(during > 300, $"the live note is heard ({during:F0})");
        twin.NoteOff(76);
        Play(twin, at + 20000, at + 80000);
        double after = Gap(Play(twin, at + 80000, at + 90000), built.Keys, at + 80000);
        Assert.True(after < during / 100, $"it ends when it is let go ({after:F1} against {during:F0})");
    }

    // the RMS of the difference between frames of the twin and the take
    private static double Gap(short[][] y, short[][] take, long from)
    {
        double sum = 0;
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < y[c].Length; i++) sum += Math.Pow(y[c][i] - take[c][from + i], 2);
        }

        return Math.Sqrt(sum / (2.0 * y[0].Length));
    }

    private static readonly (long A, long B)[] Ranges =
        [(0, P.Bar), (P.Bar + 1234, (2 * P.Bar) + 99), ((2 * P.Bar) + 55555, (3 * P.Bar) + 33333), ((3 * P.Bar) - 5, (3 * P.Bar) + 7), ((4 * P.Bar) + 1, (4 * P.Bar) + 22050),
            ((5 * P.Bar) + 40001, 6L * P.Bar)];

    [Theory]
    [InlineData("mda-epiano", "")]
    [InlineData("mda-epiano", "  preset tremolo\n  overdrive 30%\n")]
    [InlineData("mda-dx10", "  preset harp\n")]
    [InlineData("opl", "  preset glass-bells\n")]
    [Trait("Speed", "Slow")]
    public async Task The_planner_gives_any_range_exactly_from_the_start_a_checkpoint_and_through_the_master(string type, string body)
    {
        Built built = await BuildAsync(Song(type, body));
        long length = built.Keys[0].LongLength;
        Planner sequential = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart);
        Assert.Equal(length, sequential.Length("keys"));
        foreach ((long a, long b) in Ranges) Assert.Equal(0, P.Differ(sequential.Range("keys", a, b), built.Keys, a, b));
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        foreach ((long a, long b) in Ranges.Reverse()) Assert.Equal(0, P.Differ(planner.Range("keys", a, b), built.Keys, a, b));
        Assert.True(ledger.Advanced > 0);
        Assert.Equal(0, planner.Approximate);
        Assert.Equal(0, P.Differ(planner.Range("master", P.Bar * 2, P.Bar * 4), built.Master, P.Bar * 2, P.Bar * 4));
        // a quick start (Adaptive Live) plays the instrument from its own start once and gives Build's frames
        Planner quick = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 28, P.Bar, maxSegmentBars: 1),
            new StateLedger());
        foreach ((long a, long b) in new[] { (3L * P.Bar + 123, 4L * P.Bar), (1L * P.Bar + 7, 2L * P.Bar) })
        {
            Assert.Equal(0, P.Differ(quick.ApproxRange("keys", a, b, 1, 2, null, CancellationToken.None).Frames, built.Keys, a, b));
        }

        output.WriteLine($"{ledger.Advanced} bars advanced, {planner.Restored} restored, {ledger.StateBytes / 1024} KB of state");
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
            bool keyEqual = ka.SegKey("keys", from, to) == kb.SegKey("keys", from, to);
            bool soundEqual = P.Differ([a.Keys[0][(int)from..(int)to], a.Keys[1][(int)from..(int)to]], b.Keys, from, to) == 0;
            Assert.True(!keyEqual || soundEqual, $"{label}: bar {m + 1} has the same key and another sound");
            if (m < firstChanged) Assert.True(keyEqual, $"{label}: bar {m + 1} is before the edit and should keep its key");
            if (keyEqual) same++;
            else differ++;
        }

        return (differ, same);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    [Trait("Speed", "Slow")]
    public async Task A_note_edit_changes_the_keys_from_its_bar_and_never_leaves_a_changed_sound_with_its_old_key(int editBar)
    {
        Built baseSong = await BuildAsync(Song("mda-epiano", "  preset tremolo\n"));
        Built edited = await BuildAsync(Song("mda-epiano", "  preset tremolo\n", editBar: editBar));
        (int differ, int same) = Keys($"edit at {editBar}", baseSong, edited, editBar);
        Assert.True(differ > 0, "the edit has to change a key");
        output.WriteLine($"edit at bar {editBar + 1}: {differ} bars changed their key, {same} kept it");
    }

    [Theory]
    [InlineData("mda-epiano", "  decay 40%\n", "  decay 41%\n")]
    [InlineData("mda-epiano", "  preset bright\n", "  preset mellow\n")]
    [InlineData("mda-epiano", "  gain -6 dB\n", "  gain -7 dB\n")]
    [InlineData("mda-dx10", "  preset harp\n", "  preset koto\n")]
    [InlineData("mda-dx10", "  octave 0\n", "  octave 1\n")]
    [InlineData("opl", "  preset reed\n", "  preset marimba\n")]
    [InlineData("opl", "  op 2 { level 12 }\n", "  op 2 { level 13 }\n")]
    [Trait("Speed", "Slow")]
    public async Task A_changed_value_changes_every_key(string type, string before, string after)
    {
        Built a = await BuildAsync(Song(type, before)), b = await BuildAsync(Song(type, after));
        Assert.NotEqual(a.Keys[0], b.Keys[0]);
        (int differ, int same) = Keys(after.Trim(), a, b, 0);
        Assert.Equal(Bars, differ);
        Assert.Equal(0, same);
    }
}
