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

    [Fact]
    public async Task A_convolution_reads_its_response_from_the_installed_pack_when_it_names_one()
    {
        string packFile = Path.Combine(Environment.GetEnvironmentVariable("AMPLE_HOME") ?? string.Empty, "audio-packs", "free", "impulse-responses", "plate.wav");
        if (!File.Exists(packFile))
        {
            output.WriteLine("skipped: the impulse-responses pack is not installed (set AMPLE_HOME)");
            return;
        }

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

    [Fact]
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
