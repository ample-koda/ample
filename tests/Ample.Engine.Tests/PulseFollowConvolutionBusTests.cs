using System.Buffers.Binary;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// T6 of plan/pulse/segments-on-demand.md section 23: the planner plays the convolution (a range from inside a tail starts at the block boundary before it), keys a mixer or bus per bar
/// (a sum has no memory), and makes the control of a follow from its whole input with the engine's own function. Every range is compared bit for bit with a fresh Build.
/// </summary>
public sealed class PulseFollowConvolutionBusTests(ITestOutputHelper output)
{
    private const int Bar = P.Bar;
    private static readonly string[] Progression = ["Am", "F", "C", "G", "Dm", "Am", "E", "F"];

    private static string Chords(int bars, int? editBar = null) =>
        string.Join(' ', Enumerable.Range(0, bars).Select(k => k == editBar ? "Em" : Progression[k % Progression.Length]));

    // a decaying noise of 0.4 s (a few lines of a linear congruential generator, so the same bytes everywhere), as a mono 16-bit wav
    private static byte[] ImpulseWav(int seed, double seconds = 0.4)
    {
        int frames = (int)(seconds * P.Rate);
        byte[] b = new byte[44 + (2 * frames)];
        "RIFF"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), b.Length - 8);
        "WAVEfmt "u8.CopyTo(b.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(24), P.Rate);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(28), 2 * P.Rate);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(34), 16);
        "data"u8.CopyTo(b.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(40), 2 * frames);
        uint x = (uint)seed * 2654435761u + 1;
        for (int i = 0; i < frames; i++)
        {
            x = (x * 1664525u) + 1013904223u;
            double decay = Math.Exp(-6.0 * i / frames);
            short v = (short)(((int)(x >> 16) - 32768) * decay * (i == 0 ? 1.0 : 0.5));
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(44 + (2 * i)), v);
        }

        return b;
    }

    private sealed record Built(AmpleDocument Doc, Dictionary<string, byte[]> Notes, BuildReport Report, EngineRig Rig);

    private static async Task<Built> BuildAsync(EngineRig rig, string song)
    {
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") }, report, rig);
    }

    private static string ConvolutionSong(int bars, string extra, int? editBar = null) => P.Header()
        + $"midi-clip chords at 1 for {bars} {{\n  chords {Chords(bars, editBar)}\n}}\n"
        + $"synth lead at 1 for {bars} {{\n  release 900 ms\n  from chords.notes -> notes\n}}\n"
        + $"convolution verb {{\n  file \"ir.wav\"\n{extra}  from lead.audio -> audio\n}}\n"
        + "master master {\n  from verb.audio -> audio\n}\n";

    // the 32768-frame block of this response is 0.74 s: a range that starts just after a block line, with and without a pre-delay, lies in the tail of the block before
    private static readonly (long A, long B)[] Ranges =
    [
        (Bar * 3, Bar * 4), (Bar * 3 + 1234, Bar * 4 + 1234), (32768 * 5 - 3, (32768 * 5) + 11), (32768 * 4, (32768 * 4) + 5000),
        ((32768 * 3) + 1000, (32768 * 3) + 6000), ((32768 * 3) + 4000, (32768 * 3) + 9000),
        (Bar * 2 - 5, Bar * 2 + 7), (Bar * 5, (Bar * 5) + 22055), (0, 1000), (32768, 32768 + 1), (131072 * 2 - 3, (131072 * 2) + 9), ((131072 * 2) + 3000, (131072 * 2) + 8000),
    ];

    private static int RangesDiffer(Planner planner, string block, short[][] want, long length)
    {
        int differ = P.Differ(planner.Range(block, 0, length), want, 0, length);
        foreach ((long a, long b) in Ranges.Where(r => r.B <= length)) differ += P.Differ(planner.Range(block, a, b), want, a, b);
        return differ;
    }

    [Theory]
    [InlineData("  mix 50\n  length 1 s\n")]
    [InlineData("  mix 80\n  predelay 300 ms\n  length 1 s\n  level -4 dB\n")]
    [InlineData("  mix 70\n  predelay 500 ms\n  length 1 s\n")]
    [InlineData("  mix 100\n  normalize off\n  predelay 20 ms\n  length 0.2 s\n")]
    [InlineData("  enabled off\n")]
    [Trait("Speed", "Slow")]
    public async Task A_convolution_is_Builds_for_the_whole_take_and_for_ranges_inside_its_tails(string extra)
    {
        const int Bars = 6;
        using EngineRig rig = await EngineRig.CreateAsync();
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "ir.wav"), ImpulseWav(1));
        Built built = await BuildAsync(rig, ConvolutionSong(Bars, extra));
        short[][] want = P.Take(rig, built.Report, "verb");
        short[][] master = P.Take(rig, built.Report, "master");
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart) { ProjectRoot = rig.ProjectRoot };
        Assert.Equal(want[0].LongLength, planner.Length("verb"));
        Assert.Equal(0, RangesDiffer(planner, "verb", want, planner.Length("verb")));
        Assert.Equal(0, P.Differ(planner.Range("master", Bar * 2, Bar * 4), master, Bar * 2, Bar * 4));   // through the master
        if (!extra.Contains("enabled off", StringComparison.Ordinal)) Assert.True(planner.ConvolutionWarmups > 0, "no range started inside a take");
        output.WriteLine($"{extra.Replace('\n', ' ')}: {planner.ConvolutionWarmups} ranges started at a block boundary");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_convolution_through_the_local_keys_and_the_store_is_Builds_and_its_key_follows_the_response_file()
    {
        const int Bars = 8;
        using EngineRig rig = await EngineRig.CreateAsync();
        string irPath = Path.Combine(rig.ProjectRoot, "ir.wav");
        File.WriteAllBytes(irPath, ImpulseWav(1));
        const string Extra = "  mix 60\n  predelay 100 ms\n  length 1 s\n";
        Built built = await BuildAsync(rig, ConvolutionSong(Bars, Extra));
        short[][] want = P.Take(rig, built.Report, "verb");
        SegmentStore store = new(2L << 30, P.Bar, maxSegmentBars: 1);
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger) { ProjectRoot = rig.ProjectRoot };
        Assert.Equal(0, P.Differ(planner.Range("verb", Bar * 3 + 500, Bar * 5 + 9000), want, Bar * 3 + 500, Bar * 5 + 9000));
        string key = planner.SegKey("verb", Bar * 3, Bar * 4);
        Planner again = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger()) { ProjectRoot = rig.ProjectRoot };
        Assert.Equal(key, again.SegKey("verb", Bar * 3, Bar * 4));

        string identity = planner.ChainIdentity("verb");

        // a response of another content (the same name, size and a later write time) is another key; so is the same content written later, and a changed value
        File.WriteAllBytes(irPath, ImpulseWav(2));
        File.SetLastWriteTimeUtc(irPath, DateTime.UtcNow.AddMinutes(5));
        Planner other = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger()) { ProjectRoot = rig.ProjectRoot };
        Assert.NotEqual(key, other.SegKey("verb", Bar * 3, Bar * 4));
        Assert.NotEqual(identity, other.ChainIdentity("verb"));
        Built changed = await BuildAsync(rig, ConvolutionSong(Bars, Extra.Replace("mix 60", "mix 61", StringComparison.Ordinal)));
        Planner moved = new(EngineRig.Spec, changed.Doc, changed.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger()) { ProjectRoot = rig.ProjectRoot };
        Assert.NotEqual(other.SegKey("verb", Bar * 3, Bar * 4), moved.SegKey("verb", Bar * 3, Bar * 4));
    }

    [PackFact("free/impulse-responses/plate.wav")]
    public async Task A_convolution_reads_its_response_from_the_installed_pack_when_it_names_one()
    {
        const int Bars = 4;
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = ConvolutionSong(Bars, "  ir plate\n  mix 100\n  length 1.6 s\n").Replace("  file \"ir.wav\"\n", string.Empty, StringComparison.Ordinal);
        Built built = await BuildAsync(rig, song);
        short[][] want = P.Take(rig, built.Report, "verb");
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart) { ProjectRoot = rig.ProjectRoot };
        Assert.Equal(0, RangesDiffer(planner, "verb", want, planner.Length("verb")));
    }

    // two synths into a bus (and a mixer) into a volume effect, then the master
    private static string BusSong(int bars, int? editBar = null, string busExtra = "") => P.Header()
        + $"midi-clip chords at 1 for {bars} {{\n  chords {Chords(bars, editBar)}\n}}\n"
        + $"synth a at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"bass b at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"bus sum {{\n  inputs 2\n  gains -3 0\n{busExtra}  from a.audio -> audio1\n  from b.audio -> audio2\n}}\n"
        + "delay echo {\n  from sum.audio -> audio\n}\n"
        + "master master {\n  from echo.audio -> audio\n}\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_bus_that_feeds_an_effect_is_keyed_per_bar_and_its_sound_is_Builds()
    {
        const int Bars = 8;
        using EngineRig rig = await EngineRig.CreateAsync();
        Built built = await BuildAsync(rig, BusSong(Bars));
        short[][] sum = P.Take(rig, built.Report, "sum");
        short[][] echo = P.Take(rig, built.Report, "echo");
        StateLedger ledger = new();
        SegmentStore store = new(2L << 30, P.Bar, maxSegmentBars: 1);
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger);
        Assert.Equal(0, P.Differ(planner.Range("sum", Bar * 2 + 77, Bar * 5), sum, Bar * 2 + 77, Bar * 5));
        Assert.Equal(0, P.Differ(planner.Range("echo", Bar * 2 + 77, Bar * 6 + 4000), echo, Bar * 2 + 77, Bar * 6 + 4000));
        Assert.Equal(0, P.Differ(planner.Range("echo", 0, Bars * (long)Bar), echo, 0, Bars * (long)Bar));

        // keys: an edit at bar 6 moves the bus's key in bar 6 and no earlier bar
        Built edited = await BuildAsync(rig, BusSong(Bars, 5));
        Planner after = new(EngineRig.Spec, edited.Doc, edited.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        for (int bar = 0; bar < Bars; bar++)
        {
            bool same = planner.SegKey("sum", (long)bar * Bar, (long)(bar + 1) * Bar) == after.SegKey("sum", (long)bar * Bar, (long)(bar + 1) * Bar);
            if (bar < 5) Assert.True(same, $"bar {bar + 1} is before the edit");
            if (bar == 5) Assert.False(same, "bar 6 has the edited chord");
        }

        // the bus's own values and the song's solo change every bar's key
        foreach (string extra in new[] { "  gain -1\n", "  mute on\n" })
        {
            Built other = await BuildAsync(rig, BusSong(Bars, null, extra));
            Planner o = new(EngineRig.Spec, other.Doc, other.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
            for (int bar = 0; bar < Bars; bar++) Assert.NotEqual(planner.SegKey("sum", (long)bar * Bar, (long)(bar + 1) * Bar), o.SegKey("sum", (long)bar * Bar, (long)(bar + 1) * Bar));
        }
    }

    private static byte[] ControlBytes(EngineRig rig, BuildReport report, string block, string role)
    {
        Ample.Storage.Takes.TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role == role).DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return ms.ToArray();
    }

    private static string FollowSong(int bars, string extra, int? editBar = null) => P.Header()
        + $"midi-clip chords at 1 for {bars} {{\n  chords {Chords(bars, editBar)}\n}}\n"
        + $"synth lead at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + "pan wide {\n  pan -70\n  from lead.audio -> audio\n}\n"   // a stereo input whose two channels differ, so the mix to mono is tested
        + $"follow env {{\n{extra}  from wide.audio -> audio\n}}\n"
        + "filter lp {\n  type lowpass\n  cutoff 110 Hz + 1100 * env.level\n  from lead.audio -> audio\n}\n"
        + "master master {\n  from lp.audio -> audio\n}\n";

    [Theory]
    [InlineData("  band full\n  baseline off\n  attack 1 ms\n  release 30 ms\n  normalize on\n")]
    [InlineData("  band low\n  attack 20 ms\n  release 300 ms\n  baseline_window 2 s\n  range 100 .. 800\n  curve soft\n")]
    [InlineData("  band auto\n  attack auto\n  release auto\n  baseline_window auto\n")]
    [InlineData("  normalize off\n  threshold 20 %\n  hold 100 ms\n")]
    [InlineData("  enabled off\n")]
    public async Task A_follow_control_is_Builds_to_the_byte(string extra)
    {
        const int Bars = 6;
        using EngineRig rig = await EngineRig.CreateAsync();
        Built built = await BuildAsync(rig, FollowSong(Bars, extra));
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart);
        Assert.Equal(ControlBytes(rig, built.Report, "env", "level"), planner.FollowControl("env", "level"));
        Assert.Equal(ControlBytes(rig, built.Report, "env", "gate"), planner.FollowControl("env", "gate"));
        Dictionary<string, byte[]> all = planner.FollowControls();
        Assert.Equal(["~env.gate", "~env.level"], all.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(1, planner.FollowRuns);   // worked out once, whoever asks and however often
    }

    // the start of an exact open asked for a follow through the planner that plays, and the input's whole take went through its segment store: 14.5 s before the
    // first sound of Transcendence against about 0.6 s on a planner that keeps nothing (2026-12-21)
    [Fact]
    public async Task A_follow_asked_by_a_planner_with_a_store_is_measured_without_it()
    {
        const int Bars = 6;
        using EngineRig rig = await EngineRig.CreateAsync();
        Built built = await BuildAsync(rig, FollowSong(Bars, "  band low\n  attack 20 ms\n"));
        SegmentStore store = new(1L << 29, P.Bar, maxSegmentBars: 1);
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        Assert.Equal(ControlBytes(rig, built.Report, "env", "level"), planner.FollowControl("env", "level"));
        Assert.Equal(0, store.Stats().Segments);
        Assert.Equal(1, planner.FollowRuns);
    }

    // a follow on a mixer measures the mixer's whole take; from ample 2 that take runs on with the master's tail bars, and one input is placed at bar 3 and one
    // has an effect, so the length, the order of the sum and the shift of each input must all be the build's
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Trait("Speed", "Slow")]
    public async Task A_follow_on_a_mixer_with_a_late_input_is_Builds_to_the_byte(int ample)
    {
        const int Bars = 6;
        string song = $"composition \"mix\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F\n}}\n"
            + $"midi-clip late at 3 for 3 {{\n  chords C G Am\n}}\n"
            + $"synth saw at 1 for {Bars} {{\n  wave saw\n  from chords.notes -> notes\n}}\n"
            + $"synth tri at 1 for {Bars} {{\n  wave triangle\n  from chords.notes -> notes\n}}\n"
            + "filter dark {\n  type lowpass\n  cutoff 900 Hz\n  from tri.audio -> audio\n}\n"
            + "synth sq at 3 for 3 {\n  wave square\n  from late.notes -> notes\n}\n"
            + "mixer layers {\n  gains -3 0 -6\n  from saw.audio -> audio1\n  from dark.audio -> audio2\n  from sq.audio -> audio3\n}\n"
            + "follow env {\n  band full\n  attack 5 ms\n  release 120 ms\n  from layers.audio -> audio\n}\n"
            + "filter lp {\n  type lowpass\n  cutoff 110 Hz + 1100 * env.level\n  from layers.audio -> audio\n}\n"
            + "master master {\n  from lp.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        Built built = await BuildAsync(rig, song);
        built.Notes["late"] = P.NotesOf(rig, built.Report, "late");
        // the bars of the planner as the session counts them: from ample 2 the master has its tail, and the mixer runs on with it (the follow measures it all)
        int bars = Bars + (PulseSession.TailMaster(AmpleVersions.ForBuild(built.Doc)) is null ? 0 : Ample.Audio.Engine.MasterTail.Bars(P.Rate, P.Bar));
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, bars, P.FromStart);
        Assert.Equal(ControlBytes(rig, built.Report, "env", "level"), planner.FollowControl("env", "level"));
        Assert.Equal(ControlBytes(rig, built.Report, "env", "gate"), planner.FollowControl("env", "gate"));
    }

    // the chain of sun_presence of Transcendence (a mixer with a late, panned input, a resonant filter on a curve, an eq with a low cut, a normalizing follow), with
    // a limiter that looks ahead (its frames come out after its latency):
    // streamed, every block runs on its own thread and hands its frames on in chunks (SegmentPlanner.FollowStream.cs); the follow is the build's either way
    [Theory]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [Trait("Speed", "Slow")]
    public async Task A_streamed_follow_input_is_Builds_to_the_byte(int ample, bool stream)
    {
        const int Bars = 8;
        string song = $"composition \"stream\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G\n}}\n"
            + "midi-clip late at 3 for 5 {\n  chords C G Am F C\n}\n"
            + $"synth saw at 1 for {Bars} {{\n  wave saw\n  from chords.notes -> notes\n}}\n"
            + $"synth tri at 1 for {Bars} {{\n  wave triangle\n  from chords.notes -> notes\n}}\n"
            + "synth sq at 3 for 5 {\n  wave square\n  from late.notes -> notes\n}\n"
            + "mixer layers {\n  gains -3 0 -6\n  pan l r c\n  from saw.audio -> audio1\n  from tri.audio -> audio2\n  from sq.audio -> audio3\n}\n"
            + "filter vcf {\n  type lowpass\n  slope 24\n  resonance 16 %\n  cutoff auto(1:5200, 3:7000, 5:3000, 8:9500)\n  from layers.audio -> audio\n}\n"
            + "peq eq {\n  band1_type lowcut\n  band1_hz 220 Hz\n  band2_hz 520 Hz\n  band2_gain -2 dB\n  band2_q 1.0\n  band4_hz 3200 Hz\n  band4_gain 1 dB\n"
            + "  band4_q 0.8\n  from vcf.audio -> audio\n}\n"
            + "limiter safe {\n  ceiling -6 dB\n  lookahead 5 ms\n  release 100 ms\n  from eq.audio -> audio\n}\n"   // a look-ahead: its output comes later
            + "follow env {\n  band full\n  baseline off\n  attack 8 ms\n  release 240 ms\n  normalize on\n  from safe.audio -> audio\n}\n"
            + "filter lp {\n  type lowpass\n  cutoff 110 Hz + 1100 * env.level\n  from eq.audio -> audio\n}\n"
            + "master master {\n  from lp.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        Built built = await BuildAsync(rig, song);
        built.Notes["late"] = P.NotesOf(rig, built.Report, "late");
        int bars = Bars + (PulseSession.TailMaster(AmpleVersions.ForBuild(built.Doc)) is null ? 0 : Ample.Audio.Engine.MasterTail.Bars(P.Rate, P.Bar));
        int[] streamed = [0];
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, bars, P.FromStart)
        {
            StreamFollowInputs = stream,
            Probe = point =>
            {
                if (point == "streamed") Interlocked.Increment(ref streamed[0]);
            },
        };
        Assert.Equal(ControlBytes(rig, built.Report, "env", "level"), planner.FollowControl("env", "level"));
        Assert.Equal(ControlBytes(rig, built.Report, "env", "gate"), planner.FollowControl("env", "gate"));
        Assert.Equal(stream ? 1 : 0, streamed[0]);   // the way asked for is the way taken
    }

    // the session gives the planner the takes it built (PulseSession: a float take of ample 3, a block that plays from its take in exact), decoded as Build's follow
    // reads its input; a follow on one of them must read that take. A loud float mixer goes past full scale: the planner's own 16-bit sum clipped it, which moved
    // the loudest moment and 11973 of 42001 values (2026-12-21). The macro case passes with or without its take (its twin gives the take's samples here):
    // it only keeps that so
    [Theory]
    [InlineData("float mixer")]
    [InlineData("macro")]
    [Trait("Speed", "Slow")]
    public async Task A_follow_on_a_block_the_session_plays_from_its_take_reads_that_take(string input)
    {
        const int Bars = 6;
        string song = "composition \"taken\" { ample 3  tempo 120  master-seed 7 }\n"
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F\n}}\n"
            + $"synth saw at 1 for {Bars} {{\n  wave saw\n  from chords.notes -> notes\n}}\n"
            + $"synth tri at 1 for {Bars} {{\n  wave triangle\n  from chords.notes -> notes\n}}\n"
            + "mixer layers {\n  gains -3 0\n  from saw.audio -> audio1\n  from tri.audio -> audio2\n}\n"
            + $"macro voice at 1 for {Bars} {{\n  engine string\n  from chords.notes -> notes\n}}\n"
            + $"follow env {{\n  band full\n  attack 5 ms\n  release 120 ms\n  from {(input == "macro" ? "voice" : "layers")}.audio -> audio\n}}\n"
            + "filter lp {\n  type lowpass\n  cutoff 110 Hz + 1100 * env.level\n  from layers.audio -> audio\n}\n"
            + "mixer out {\n  from lp.audio -> audio1\n  from voice.audio -> audio2\n}\n"
            + "master master {\n  from out.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        Built built = await BuildAsync(rig, song);
        int bars = Bars + (PulseSession.TailMaster(AmpleVersions.ForBuild(built.Doc)) is null ? 0 : Ample.Audio.Engine.MasterTail.Bars(P.Rate, P.Bar));
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal);
        foreach (string block in new[] { "layers", "voice" })
        {
            // as PulseSession keeps a take it built
            Ample.Storage.Takes.TakeRecord take = rig.Bank.GetTake(built.Report.Blocks.Single(b => b.Block == block).TakeId!);
            using MemoryStream ms = new();
            using (Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "audio" or "mix" or "out").DataId)) data.CopyTo(ms);
            byte[] wav = ms.ToArray();
            (Ample.Audio.Engine.StereoBuffer both, _) = Ample.Audio.Engine.ChannelAudio.Decode(wav);
            takes[block] = Ample.Audio.Engine.ChannelAudio.IsStereo(wav) ? [both.Left, both.Right] : [both.Left];
        }

        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, bars, P.FromStart) { Takes = takes };
        Assert.Equal(ControlBytes(rig, built.Report, "env", "level"), planner.FollowControl("env", "level"));
        Assert.Equal(ControlBytes(rig, built.Report, "env", "gate"), planner.FollowControl("env", "gate"));
    }

    // exact: the bake makes the notes first and the takes after them; a follow with no take under it is measured meanwhile, and the session's planner takes that
    // measure (PulseSession.EarlyFollows). A follow over a block that plays its take is not measured early: the planner's frames of that block are not what plays.
    // Dynamic plays the macro with its twin: no take to wait for, one bake, nothing early
    [Theory]
    [InlineData(PulseMode.Exact)]
    [InlineData(PulseMode.Dynamic)]
    [Trait("Speed", "Slow")]
    public async Task A_follow_measured_during_the_bake_is_the_builds(PulseMode mode)
    {
        const int Bars = 6;
        string song = P.Header2()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F\n}}\n"
            + $"synth saw at 1 for {Bars} {{\n  wave saw\n  from chords.notes -> notes\n}}\n"
            + "limiter safe {\n  ceiling -6 dB\n  lookahead 5 ms\n  release 100 ms\n  from saw.audio -> audio\n}\n"
            + "follow env {\n  band full\n  attack 5 ms\n  release 120 ms\n  normalize on\n  from safe.audio -> audio\n}\n"
            + $"macro voice at 1 for {Bars} {{\n  engine string\n  from chords.notes -> notes\n}}\n"
            + "follow vox {\n  band full\n  attack 5 ms\n  release 120 ms\n  from voice.audio -> audio\n}\n"
            + "filter lp {\n  type lowpass\n  cutoff 110 Hz + 1100 * env.level\n  from saw.audio -> audio\n}\n"
            + "filter hp {\n  type highpass\n  cutoff 80 Hz + 400 * vox.level\n  from voice.audio -> audio\n}\n"
            + "mixer out {\n  from lp.audio -> audio1\n  from hp.audio -> audio2\n}\n"
            + "master master {\n  from out.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        List<string> told = [];
        using (PulseSession session = await PulseSession.OpenAsync(
            rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot, PulseOptions.Default with { Mode = mode }, null,
            line => { lock (told) told.Add(line); }, CancellationToken.None))
        {
            foreach (string follow in new[] { "env", "vox" })
            {
                Assert.Equal(ControlBytes(rig, report, follow, "level"), session.CheckpointPlanner.FollowControl(follow, "level"));
                Assert.Equal(ControlBytes(rig, report, follow, "gate"), session.CheckpointPlanner.FollowControl(follow, "gate"));
            }
        }

        lock (told)
        {
            foreach (string line in told.Where(l => l.Contains("follow", StringComparison.Ordinal))) output.WriteLine(line);
            if (mode == PulseMode.Dynamic)
            {
                Assert.DoesNotContain(told, l => l.Contains("during the bake", StringComparison.Ordinal));
                return;
            }

            Assert.Contains("Pulse: 1 follows measured during the bake (env)", told);   // not vox: the macro plays its take
            Assert.Contains("Pulse: follow env: measured during the bake", told);   // the session's planner took it
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_follows_key_moves_with_its_values_and_with_any_frame_of_its_input()
    {
        const int Bars = 6;
        using EngineRig rig = await EngineRig.CreateAsync();
        const string Extra = "  band low\n  attack 20 ms\n";
        Built built = await BuildAsync(rig, FollowSong(Bars, Extra));
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart);
        string key = planner.FollowKey("env");
        Assert.Equal(key, new Planner(EngineRig.Spec, built.Doc, built.Notes, Bars, P.FromStart).FollowKey("env"));
        Built value = await BuildAsync(rig, FollowSong(Bars, Extra.Replace("20 ms", "21 ms", StringComparison.Ordinal)));
        Assert.NotEqual(key, new Planner(EngineRig.Spec, value.Doc, value.Notes, Bars, P.FromStart).FollowKey("env"));
        foreach (int bar in new[] { 0, 3, 5 })
        {
            Built edit = await BuildAsync(rig, FollowSong(Bars, Extra, bar));
            Planner p = new(EngineRig.Spec, edit.Doc, edit.Notes, Bars, P.FromStart);
            Assert.NotEqual(key, p.FollowKey("env"));   // the loudest moment of the whole input is the reference: a note anywhere can move every value
            Assert.NotEqual(planner.FollowControl("env", "level"), p.FollowControl("env", "level"));
        }
    }
}
