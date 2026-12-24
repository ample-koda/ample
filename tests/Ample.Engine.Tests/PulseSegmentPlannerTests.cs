using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>A test that runs only when AMPLE_PULSE_SCALE_BARS is set (the number of bars of the long song; it takes minutes).</summary>
public sealed class PulseScaleFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="PulseScaleFactAttribute"/> class.</summary>
    public PulseScaleFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AMPLE_PULSE_SCALE_BARS"))) Skip = "scaling run: set AMPLE_PULSE_SCALE_BARS (for example 128 or 256)";
    }
}

/// <summary>
/// Phase 1b of plan/pulse/segments-on-demand.md: a generic range planner over the song's graph instead of the hand-written ranges of
/// <see cref="PulseSegmentPocTests"/>. A range [a, b) of a block is asked for; the planner walks the <c>from</c> lines down to the instruments, which play
/// live from their notes (no instrument take is read), and translates the range per stage: an effect with a twin (kind L) needs its input from a warm-up
/// before a to b plus its look-ahead, reverse (kind G) needs the mirrored range of its whole input, the master is its limiter. "From the start" emulates a
/// checkpoint (phase 3 adds a saved state). Every range is compared bit for bit with Build's take of the same block.
/// </summary>
public sealed partial class PulseSegmentPlannerTests(ITestOutputHelper output)
{
    internal const int Rate = 44100;
    internal const int Bar = 88200;   // a bar at 120 BPM
    internal const long FromStart = long.MaxValue / 4;


    internal static short[][] Take(EngineRig rig, BuildReport report, string block, string roleWanted = "audio")
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        Assert.True(result.TakeId is not null, $"{block} has no take: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => roleWanted == "notes" ? d.Role == "notes" : d.Role is "mix" or "audio" or "out" or "master").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        byte[] b = ms.ToArray();
        int channels = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(22));
        int at = 12;
        while (Encoding.ASCII.GetString(b, at, 4) != "data") at += 8 + BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4));
        int frames = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4)) / (2 * channels);
        short[][] x = [new short[frames], new short[frames]];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < 2; c++) x[c][f] = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(at + 8 + (2 * ((f * channels) + Math.Min(c, channels - 1)))));
        }

        return x;
    }

    internal static byte[] NotesOf(EngineRig rig, BuildReport report, string block)
    {
        TakeRecord take = rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role == "notes").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// The samples of a range that differ from Build's take, failing closed: the range must have two channels of exactly b - a frames, every frame is
    /// compared, and a frame outside the take must be silence.
    /// </summary>
    internal static int Differ(short[][] got, short[][] want, long a, long b)
    {
        Assert.Equal(2, got.Length);
        Assert.Equal(2, want.Length);
        int differ = 0;
        for (int c = 0; c < 2; c++)
        {
            Assert.Equal(b - a, got[c].LongLength);
            for (long i = a; i < b; i++)
            {
                short expected = i >= 0 && i < want[c].Length ? want[c][i] : (short)0;
                if (got[c][i - a] != expected) differ++;
            }
        }

        return differ;
    }

    [Fact]
    public void The_comparator_fails_closed()
    {
        short[][] take = [[1, 2, 3, 4, 5, 6], [6, 5, 4, 3, 2, 1]];
        Assert.Equal(0, Differ([[3, 4, 5, 6, 0], [4, 3, 2, 1, 0]], take, 2, 7));   // past the end of the take is silence
        Assert.ThrowsAny<Exception>(() => Differ([[3, 4, 5], [4, 3, 2]], take, 2, 6));   // truncated
        Assert.ThrowsAny<Exception>(() => Differ([[3, 4, 5, 6, 7], [4, 3, 2, 1, 0]], take, 2, 6));   // appended
        Assert.ThrowsAny<Exception>(() => Differ([[3, 4, 5, 6]], take, 2, 6));   // one channel
        Assert.Equal(8, Differ([[2, 3, 4, 5], [5, 4, 3, 2]], take, 2, 6));   // one frame early
        Assert.Equal(1, Differ([[3, 4, 5, 6, 9], [4, 3, 2, 1, 0]], take, 2, 7));   // sound where the take is silent
    }

    internal static string Header() => "composition \"plan\" { ample 1  tempo 120  master-seed 7 }\n";

    /// <summary>The header of an ample 2 song (the version a new song has), with an optional meter written like <c>"  meter 3/4"</c>.</summary>
    /// <param name="meter">The meter text, or empty for 4/4.</param>
    /// <returns>The composition line.</returns>
    internal static string Header2(string meter = "") => "composition \"plan\" { ample 2  tempo 120" + meter + "  master-seed 7 }\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Ranges_anywhere_in_the_song_come_out_as_Build_made_them_from_a_live_instrument_through_the_master()
    {
        const int Bars = 16;
        string song = Header()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
            + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
            + "reverse back {\n  from echo.audio -> audio\n}\n"
            + "reverb room {\n  from back.audio -> audio\n}\n"
            + "master master {\n  from room.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords") };
        foreach (string stage in new[] { "synth", "echo", "back", "room" })
        {
            short[][] want = Take(rig, report, stage);
            int d = Differ(new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).Range(stage, Bar * 3, Bar * 4), want, Bar * 3, Bar * 4);
            Assert.Equal(0, d);   // every stage on its own, not only the end of the chain
        }

        short[][] master = Take(rig, report, "master");
        Assert.Equal((long)Bars * Bar, master[0].Length);
        (long A, long B)[] ranges = [(0, Bar), (Bar * 7 + 1234, Bar * 8 + 1234), (Bar * 15, Bar * 16), (Bar * 3, Bar * 7), (Bar * 9 + 5, Bar * 9 + 22055)];
        foreach ((long a, long b) in ranges)
        {
            Stopwatch clock = Stopwatch.StartNew();
            Planner exact = new(EngineRig.Spec, doc, notes, Bars, FromStart);
            short[][] got = exact.Range("master", a, b);
            clock.Stop();
            int differ = Differ(got, master, a, b);
            Planner quick = new(EngineRig.Spec, doc, notes, Bars, 6 * Rate);
            int warmDiffer = Differ(quick.Range("master", a, b), master, a, b);
            output.WriteLine($"[{a}, {b}) ({(b - a) / (double)Bar:0.00} bars): from the start {differ} samples differ, {exact.Frames} frames run, "
                + $"{clock.Elapsed.TotalMilliseconds:0} ms; warm-up 6 s {warmDiffer} differ, {quick.Frames} frames");
            Assert.Equal(0, differ);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_chain_placed_later_than_bar_1_keeps_its_own_frames_and_the_master_places_it()
    {
        const int Bars = 16;
        string song = Header()
            + "midi-clip chords at 5 for 8 {\n  chords Am F C G\n}\n"
            + "bass synth at 5 for 8 {\n  from chords.notes -> notes\n}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
            + "reverse back {\n  from echo.audio -> audio\n}\n"
            + "reverb room {\n  from back.audio -> audio\n}\n"
            + "master master {\n  from room.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords") };
        foreach (string stage in new[] { "synth", "echo", "back", "room" })
        {
            Assert.Equal(8L * Bar, Take(rig, report, stage)[0].Length);   // H2: the take is the part's 8 bars, in its own frames
        }

        short[][] room = Take(rig, report, "room"), master = Take(rig, report, "master");
        Assert.Equal(0, Differ(new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).Range("room", Bar * 7, Bar * 8), room, Bar * 7, Bar * 8));   // its last bar
        foreach (string stage in new[] { "synth", "echo", "back", "room" })
        {
            Assert.Equal(0, Differ(new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).Range(stage, 0, 8L * Bar), Take(rig, report, stage), 0, 8L * Bar));   // whole takes
        }
        (long A, long B)[] ranges = [(Bar * 1, Bar * 2), (Bar * 4 - 3000, Bar * 4 + 3000), (Bar * 11 + 7, Bar * 13), (Bar * 15, Bar * 16)];
        foreach ((long a, long b) in ranges)
        {
            int differ = Differ(new Planner(EngineRig.Spec, doc, notes, Bars, FromStart).Range("master", a, b), master, a, b);
            output.WriteLine($"placed at bar 5 for 8: master [{a}, {b}) {differ} differ");
            Assert.Equal(0, differ);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Twenty_chains_with_different_instruments_and_time_effects_scale()
    {
        const int Bars = 32, Chains = 20;
        string[] instruments = ["synth", "bass", "piano", "synth", "bass"];
        string[][] effects =
        [
            ["delay", "reverb"], ["reverse", "eq"], ["chorus", "delay", "reverse"], ["compressor", "reverb"], ["flanger", "filter"],
            ["phaser", "delay"], ["reverse", "reverb"], ["eq", "compressor", "limiter"],
        ];
        StringBuilder song = new(Header());
        song.Append(CultureInfo.InvariantCulture, $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n");
        song.Append(CultureInfo.InvariantCulture, $"midi-clip line at 1 for {Bars} {{\n  chords Dm G C Am\n}}\n");
        List<string> ends = [];
        for (int c = 0; c < Chains; c++)
        {
            string source = $"i{c}", last = source;
            song.Append(CultureInfo.InvariantCulture, $"{instruments[c % instruments.Length]} {source} at 1 for {Bars} {{\n  from {(c % 2 == 0 ? "chords" : "line")}.notes -> notes\n}}\n");
            string[] chain = effects[c % effects.Length];
            for (int k = 0; k < chain.Length; k++)
            {
                string name = $"c{c}e{k}";
                song.Append(CultureInfo.InvariantCulture, $"{chain[k]} {name} {{\n  from {last}.audio -> audio\n}}\n");
                last = name;
            }

            ends.Add(last);
        }

        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song.ToString());
        Stopwatch build = Stopwatch.StartNew();
        BuildReport report = await rig.Engine.BuildAsync(doc);
        build.Stop();
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords"), ["line"] = NotesOf(rig, report, "line") };
        long a = Bar * 20L, b = a + Bar;
        // phase 3: the instruments' checkpoints, made by one pass over each instrument (measured apart)
        Checkpoints store = new();
        long t0 = Stopwatch.GetTimestamp(), made = GC.GetTotalAllocatedBytes(true);
        Planner maker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
        foreach (BlockNode instrument in doc.Blocks.Where(x => StreamingInstruments.Types.Contains(x.Type))) maker.MakeCheckpoints(instrument.Name, store);
        output.WriteLine($"checkpoints: {store.Count} for 20 instruments in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms ({maker.InstrumentFrames} frames), "
            + $"{store.Bytes} bytes, {(GC.GetTotalAllocatedBytes(true) - made) / 1048576.0:0.0} MiB allocated");
        (string Label, long Warm, Start Mode)[] runs =
        [
            ("from the start (cold)", FromStart, Start.Sequential), ("from the start (warm)", FromStart, Start.Sequential), ("warm-up 6 s", 6L * Rate, Start.Sequential),
            ("checkpoints, effects from the start", FromStart, Start.Checkpoint), ("checkpoints, effects warm-up 6 s", 6L * Rate, Start.Checkpoint),
            ("checkpoints, effects warm-up 6 s (again)", 6L * Rate, Start.Checkpoint),
        ];
        Checkpoints both = new();
        foreach ((string key, List<(long, long[])> list) in store.ByIdentity) both.ByIdentity[key] = list;
        t0 = Stopwatch.GetTimestamp();
        made = GC.GetTotalAllocatedBytes(true);
        Planner effectMaker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
        foreach (BlockNode effect in doc.Blocks.Where(x => !StreamingInstruments.Types.Contains(x.Type) && x.Froms.Count == 1)) effectMaker.MakeEffectCheckpoints(effect.Name, both);
        output.WriteLine($"effect checkpoints: {both.Count - store.Count} in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms (each effect runs its input from the "
            + $"start in this test planner: {effectMaker.EffectFrames} effect frames, effects {effectMaker.EffectTime.TotalMilliseconds:0} ms), "
            + $"{(both.Bytes - store.Bytes) / 1048576.0:0.0} MiB of state, {(GC.GetTotalAllocatedBytes(true) - made) / 1048576.0:0} MiB allocated");
        runs = [.. runs, ("instrument and effect checkpoints, nothing warmed", FromStart, Start.Checkpoint), ("instrument and effect checkpoints (again)", FromStart, Start.Checkpoint)];
        foreach ((string label, long warm, Start mode) in runs)
        {
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, warm, mode, mode != Start.Checkpoint ? null : label.StartsWith("instrument and effect", StringComparison.Ordinal) ? both : store);
            long allocated = GC.GetTotalAllocatedBytes(true);
            Stopwatch clock = Stopwatch.StartNew();
            List<short[][]> got = [.. ends.Select(e => planner.Range(e, a, b))];
            clock.Stop();
            allocated = GC.GetTotalAllocatedBytes(true) - allocated;
            int differ = 0, chainsExact = 0;
            for (int c = 0; c < Chains; c++)
            {
                int d = Differ(got[c], Take(rig, report, ends[c]), a, b);
                differ += d;
                chainsExact += d == 0 ? 1 : 0;
            }

            output.WriteLine($"{Chains} chains, one bar at bar 21 of {Bars}, {label}: {chainsExact}/{Chains} chains exact ({differ} samples differ), "
                + $"{planner.InstrumentFrames} instrument + {planner.EffectFrames} effect frames ({planner.EffectsRestored} effects restored), {clock.Elapsed.TotalMilliseconds:0} ms "
                + $"(instruments {planner.InstrumentTime.TotalMilliseconds:0} ms, effects {planner.EffectTime.TotalMilliseconds:0} ms, the rest planning and copying), "
                + $"{allocated / 1048576.0:0} MiB allocated; the whole build took {build.Elapsed.TotalMilliseconds:0} ms");
            if (warm == FromStart) Assert.Equal(0, differ);   // a warm-up on the effects is an observation, not asserted
        }
    }

    /// <summary>
    /// Checkpoint density: the 20-chain song with checkpoints every 1/2, 1, 2, 4 and 8 bars. Per density the count and bytes of the instrument and
    /// effect checkpoints, the creation cost, and the seek cost of several ranges (one bar at bars 5, 13, 21, 29 and a range that starts mid-bar), each
    /// compared bit for bit with Build's take. Only exactness is asserted; the table is the result.
    /// </summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Checkpoint_density_sweep_is_exact_and_measured()
    {
        const int Bars = 32, Chains = 20;
        string[] instruments = ["synth", "bass", "piano", "synth", "bass"];
        string[][] effects =
        [
            ["delay", "reverb"], ["reverse", "eq"], ["chorus", "delay", "reverse"], ["compressor", "reverb"], ["flanger", "filter"],
            ["phaser", "delay"], ["reverse", "reverb"], ["eq", "compressor", "limiter"],
        ];
        StringBuilder song = new(Header());
        song.Append(CultureInfo.InvariantCulture, $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n");
        song.Append(CultureInfo.InvariantCulture, $"midi-clip line at 1 for {Bars} {{\n  chords Dm G C Am\n}}\n");
        List<string> ends = [];
        for (int c = 0; c < Chains; c++)
        {
            string source = $"i{c}", last = source;
            song.Append(CultureInfo.InvariantCulture, $"{instruments[c % instruments.Length]} {source} at 1 for {Bars} {{\n  from {(c % 2 == 0 ? "chords" : "line")}.notes -> notes\n}}\n");
            string[] chain = effects[c % effects.Length];
            for (int k = 0; k < chain.Length; k++)
            {
                string name = $"c{c}e{k}";
                song.Append(CultureInfo.InvariantCulture, $"{chain[k]} {name} {{\n  from {last}.audio -> audio\n}}\n");
                last = name;
            }

            ends.Add(last);
        }

        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song.ToString());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords"), ["line"] = NotesOf(rig, report, "line") };
        short[][][] wanted = [.. ends.Select(e => Take(rig, report, e))];
        (string Label, long A, long B)[] ranges =
        [
            ("bar 5", Bar * 4L, Bar * 5L), ("bar 8", Bar * 7L, Bar * 8L), ("bar 13", Bar * 12L, Bar * 13L), ("bar 21", Bar * 20L, Bar * 21L), ("bar 29", Bar * 28L, Bar * 29L),
            ("mid-bar 17.4 for 1 bar", (Bar * 16L) + 35000, (Bar * 17L) + 35000),
        ];
        BlockNode[] instrumentBlocks = [.. doc.Blocks.Where(x => StreamingInstruments.Types.Contains(x.Type))];
        BlockNode[] effectBlocks = [.. doc.Blocks.Where(x => !StreamingInstruments.Types.Contains(x.Type) && x.Froms.Count == 1)];
        (string Label, long Interval)[] densities = [("1/2 bar", Bar / 2), ("1 bar", Bar), ("2 bars", 2L * Bar), ("4 bars", 4L * Bar), ("8 bars", 8L * Bar)];
        int measured = 0;
        // one set made every half bar (the creation cost of a density was measured: it does not depend on it); the others are cut out of it
        Checkpoints full = new();
        Planner maker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
        long t0 = Stopwatch.GetTimestamp(), made = GC.GetTotalAllocatedBytes(true);
        foreach (BlockNode instrument in instrumentBlocks) maker.MakeCheckpoints(instrument.Name, full, Bar / 2);
        foreach (BlockNode effect in effectBlocks) maker.MakeEffectCheckpoints(effect.Name, full, Bar / 2);
        output.WriteLine($"set every 1/2 bar made in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms, {(GC.GetTotalAllocatedBytes(true) - made) / 1048576.0:0} MiB allocated");
        foreach ((string label, long interval) in densities)
        {
            Checkpoints both = Derive(maker, full, instrumentBlocks, effectBlocks, _ => interval, interval);
            long instrumentBytes = instrumentBlocks.Sum(i => both.ByIdentity[maker.Identity(i)].Sum(c => 8L + (8L * c.State.Length)));
            int instrumentCount = instrumentBlocks.Sum(i => both.ByIdentity[maker.Identity(i)].Count);
            output.WriteLine($"[{label}] instrument checkpoints: {instrumentCount}, {instrumentBytes} bytes ({instrumentBytes / 1024.0:0} KiB); "
                + $"effect checkpoints: {both.Count - instrumentCount}, {both.Bytes - instrumentBytes} bytes ({(both.Bytes - instrumentBytes) / 1048576.0:0.0} MiB retained)");
            Dictionary<string, (int Blocks, int Points, long Bytes)> perType = new(StringComparer.Ordinal);
            foreach (BlockNode effect in effectBlocks)
            {
                if (!both.ByIdentity.TryGetValue(maker.ChainIdentity(effect.Name), out List<(long Frame, long[] State)>? list)) continue;
                (int blocks, int points, long bytes) = perType.GetValueOrDefault(effect.Type);
                perType[effect.Type] = (blocks + 1, points + list.Count, bytes + list.Sum(c => 8L + (8L * c.State.Length)));
            }

            output.WriteLine($"[{label}] bytes per checkpoint by effect type: " + string.Join(", ", perType.OrderBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => $"{t.Key} {t.Value.Bytes / Math.Max(1, t.Value.Points)} B ({t.Value.Blocks} blocks, {t.Value.Points} points)")));
            foreach ((string rangeLabel, long a, long b) in ranges)
            {
                Planner planner = new(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, both);
                Stopwatch clock = Stopwatch.StartNew();
                List<short[][]> got = [.. ends.Select(e => planner.Range(e, a, b))];
                clock.Stop();
                int differ = 0, exact = 0;
                for (int c = 0; c < Chains; c++)
                {
                    int d = Differ(got[c], wanted[c], a, b);
                    differ += d;
                    exact += d == 0 ? 1 : 0;
                }

                output.WriteLine($"[{label}] seek {rangeLabel}: {clock.Elapsed.TotalMilliseconds:0} ms, {planner.InstrumentFrames} instrument + {planner.EffectFrames} effect frames "
                    + $"({planner.Restored} instruments, {planner.EffectsRestored} effects restored), {exact}/{Chains} chains exact ({differ} samples differ)");
                Assert.Equal(0, differ);
                measured++;
            }
        }

        Assert.Equal(densities.Length * ranges.Length, measured);
    }

    private static readonly string[] BigStateTypes = ["delay", "reverb", "chorus"];

    private static (string Song, List<string> Ends) TwentyChainSong(int bars)
    {
        string[] instruments = ["synth", "bass", "piano", "synth", "bass"];
        string[][] effects =
        [
            ["delay", "reverb"], ["reverse", "eq"], ["chorus", "delay", "reverse"], ["compressor", "reverb"], ["flanger", "filter"],
            ["phaser", "delay"], ["reverse", "reverb"], ["eq", "compressor", "limiter"],
        ];
        StringBuilder song = new(Header());
        song.Append(CultureInfo.InvariantCulture, $"midi-clip chords at 1 for {bars} {{\n  chords Am F C G\n}}\n");
        song.Append(CultureInfo.InvariantCulture, $"midi-clip line at 1 for {bars} {{\n  chords Dm G C Am\n}}\n");
        List<string> ends = [];
        for (int c = 0; c < 20; c++)
        {
            string source = $"i{c}", last = source;
            song.Append(CultureInfo.InvariantCulture, $"{instruments[c % instruments.Length]} {source} at 1 for {bars} {{\n  from {(c % 2 == 0 ? "chords" : "line")}.notes -> notes\n}}\n");
            string[] chain = effects[c % effects.Length];
            for (int k = 0; k < chain.Length; k++)
            {
                string name = $"c{c}e{k}";
                song.Append(CultureInfo.InvariantCulture, $"{chain[k]} {name} {{\n  from {last}.audio -> audio\n}}\n");
                last = name;
            }

            ends.Add(last);
        }

        return (song.ToString(), ends);
    }

    /// <summary>The checkpoints a policy keeps out of a full set made every half bar: an effect of a type with no interval keeps none.</summary>
    private static Checkpoints Derive(Planner namer, Checkpoints full, BlockNode[] instruments, BlockNode[] effects, Func<string, long?> intervalOf, long instrumentEvery = 0)
    {
        Checkpoints kept = new();
        foreach (BlockNode i in instruments)
        {
            List<(long Frame, long[] State)> all = full.ByIdentity[namer.Identity(i)];
            kept.ByIdentity[namer.Identity(i)] = instrumentEvery == 0 ? all : [.. all.Where(c => c.Frame % instrumentEvery == 0)];
        }

        foreach (BlockNode e in effects)
        {
            if (intervalOf(e.Type) is not { } every || !full.ByIdentity.TryGetValue(namer.ChainIdentity(e.Name), out var list)) continue;
            kept.ByIdentity[namer.ChainIdentity(e.Name)] = [.. list.Where(c => c.Frame % every == 0)];
        }

        return kept;
    }

    /// <summary>
    /// Checkpoint policy per effect type on the 20-chain song: (A) every bar, (B) delay, reverb and chorus every 4 bars and the rest every half bar,
    /// (C) those three every 2 bars and the rest every bar, (D) no checkpoint for the types whose state is under 1 KiB, a 1-bar warm-up instead (a type
    /// only drops its checkpoints when its own probe run is exact). Policies are cut out of one set made every half bar. Exactness is asserted.
    /// </summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Checkpoint_policy_per_effect_type_is_exact_and_measured()
    {
        const int Bars = 32;
        (string song, List<string> ends) = TwentyChainSong(Bars);
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords"), ["line"] = NotesOf(rig, report, "line") };
        short[][][] wanted = [.. ends.Select(e => Take(rig, report, e))];
        (string Label, long A, long B)[] ranges =
        [
            ("bar 5", Bar * 4L, Bar * 5L), ("bar 8", Bar * 7L, Bar * 8L), ("bar 13", Bar * 12L, Bar * 13L), ("bar 21", Bar * 20L, Bar * 21L),
            ("bar 29", Bar * 28L, Bar * 29L), ("mid-bar 17.4", (Bar * 16L) + 35000, (Bar * 17L) + 35000),
        ];
        BlockNode[] instruments = [.. doc.Blocks.Where(x => StreamingInstruments.Types.Contains(x.Type))];
        BlockNode[] effects = [.. doc.Blocks.Where(x => !StreamingInstruments.Types.Contains(x.Type) && x.Froms.Count == 1)];
        Checkpoints full = new();
        Planner maker = new(EngineRig.Spec, doc, notes, Bars, FromStart);
        foreach (BlockNode i in instruments) maker.MakeCheckpoints(i.Name, full, Bar / 2);
        foreach (BlockNode e in effects) maker.MakeEffectCheckpoints(e.Name, full, Bar / 2);
        long instrumentBytes = instruments.Sum(i => full.ByIdentity[maker.Identity(i)].Sum(c => 8L + (8L * c.State.Length)));

        bool Run(string label, Checkpoints cps, Dictionary<string, long>? warm, bool assertExact)
        {
            long retained = cps.Bytes - instrumentBytes;
            double totalMs = 0;
            long totalFrames = 0;
            bool allExact = true;
            output.WriteLine($"[{label}] effect checkpoints {cps.Count - instruments.Sum(i => full.ByIdentity[maker.Identity(i)].Count)}, retained {retained} bytes ({retained / 1048576.0:0.0} MiB)");
            foreach ((string rangeLabel, long a, long b) in ranges)
            {
                Planner planner = new(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, cps) { WarmByType = warm };
                Stopwatch clock = Stopwatch.StartNew();
                List<short[][]> got = [.. ends.Select(e => planner.Range(e, a, b))];
                clock.Stop();
                int differ = 0, exact = 0;
                for (int c = 0; c < ends.Count; c++)
                {
                    int d = Differ(got[c], wanted[c], a, b);
                    differ += d;
                    exact += d == 0 ? 1 : 0;
                }

                totalMs += clock.Elapsed.TotalMilliseconds;
                totalFrames += planner.Frames;
                allExact &= differ == 0;
                output.WriteLine($"[{label}] seek {rangeLabel}: {clock.Elapsed.TotalMilliseconds:0} ms, {planner.InstrumentFrames} instrument + {planner.EffectFrames} effect frames, "
                    + $"{exact}/{ends.Count} chains exact ({differ} samples differ)");
                if (assertExact) Assert.Equal(0, differ);
            }

            output.WriteLine($"[{label}] total of {ranges.Length} seeks: {totalMs:0} ms, {totalFrames} frames, exact: {allExact}");
            return allExact;
        }

        Run("A: all 1 bar", Derive(maker, full, instruments, effects, _ => Bar), null, true);
        Run("B: delay/reverb/chorus 4 bars, rest 1/2 bar", Derive(maker, full, instruments, effects, t => BigStateTypes.Contains(t) ? 4L * Bar : Bar / 2), null, true);
        Run("C: delay/reverb/chorus 2 bars, rest 1 bar", Derive(maker, full, instruments, effects, t => BigStateTypes.Contains(t) ? 2L * Bar : Bar), null, true);

        // D: the types with under 1 KiB of state. Each is probed alone (1-bar warm-up, no checkpoints, the others every bar); only exact ones are dropped.
        string[] small = [.. effects.Select(e => e.Type).Distinct().Where(t => full.ByIdentity.TryGetValue(maker.ChainIdentity(effects.First(e => e.Type == t).Name), out var l)
            && l.Count > 0 && 8 * l[0].State.Length < 1024).Order(StringComparer.Ordinal)];
        output.WriteLine("types with under 1 KiB of state: " + string.Join(", ", small));
        List<string> dropped = [];
        foreach (string type in small)
        {
            Dictionary<string, long> warm = new() { [type] = Bar };
            bool exact = Run($"D probe: {type} without checkpoints, 1-bar warm-up", Derive(maker, full, instruments, effects, t => t == type ? null : Bar), warm, false);
            output.WriteLine($"D probe {type}: warm-up of 1 bar is {(exact ? "exact, dropped" : "NOT exact, its checkpoints are kept")}");
            if (exact) dropped.Add(type);
        }

        Dictionary<string, long> warmAll = dropped.ToDictionary(t => t, _ => (long)Bar, StringComparer.Ordinal);
        Run("D: " + (dropped.Count == 0 ? "nothing dropped" : string.Join("/", dropped)) + " without checkpoints (rest every bar), 1-bar warm-up",
            Derive(maker, full, instruments, effects, t => dropped.Contains(t) ? null : Bar), warmAll, true);
    }

    private sealed record ScaleRun(double CreateMs, double AllocMiB, long InstrumentBytes, long EffectBytes, int InstrumentCount, int EffectCount);

    private async Task<ScaleRun> ScaleOnce(int bars)
    {
        (string song, List<string> ends) = TwentyChainSong(bars);
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        Stopwatch build = Stopwatch.StartNew();
        BuildReport report = await rig.Engine.BuildAsync(doc);
        build.Stop();
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) output.WriteLine($"[{bars} bars] no take: {bad.Block} {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords"), ["line"] = NotesOf(rig, report, "line") };
        BlockNode[] instruments = [.. doc.Blocks.Where(x => StreamingInstruments.Types.Contains(x.Type))];
        BlockNode[] effects = [.. doc.Blocks.Where(x => !StreamingInstruments.Types.Contains(x.Type) && x.Froms.Count == 1)];
        Checkpoints store = new(), both = new();
        Planner maker = new(EngineRig.Spec, doc, notes, bars, FromStart);
        long t0 = Stopwatch.GetTimestamp(), made = GC.GetTotalAllocatedBytes(true);
        foreach (BlockNode i in instruments) maker.MakeCheckpoints(i.Name, store, Bar);
        double instrumentMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        foreach ((string key, List<(long, long[])> list) in store.ByIdentity) both.ByIdentity[key] = list;
        foreach (BlockNode e in effects) maker.MakeEffectCheckpoints(e.Name, both, BigStateTypes.Contains(e.Type) ? 4L * Bar : Bar / 2);
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        double mib = (GC.GetTotalAllocatedBytes(true) - made) / 1048576.0;
        output.WriteLine($"[{bars} bars] build {build.Elapsed.TotalMilliseconds:0} ms; policy B checkpoints: instruments {store.Count} ({store.Bytes} bytes, {instrumentMs:0} ms), "
            + $"effects {both.Count - store.Count} ({both.Bytes - store.Bytes} bytes = {(both.Bytes - store.Bytes) / 1048576.0:0.0} MiB); created in {ms:0} ms, {mib:0} MiB allocated");
        (string Label, long A)[] seeks = [($"aligned bar {(bars / 2 / 4 * 4) + 1}", Bar * (bars / 2 / 4 * 4L)), ($"unaligned, bar {bars - 8} + 35000 frames", (Bar * (bars - 9L)) + 35000)];
        foreach ((string label, long a) in seeks)
        {
            long b = a + Bar;
            Planner planner = new(EngineRig.Spec, doc, notes, bars, FromStart, Start.Checkpoint, both);
            Stopwatch clock = Stopwatch.StartNew();
            List<short[][]> got = [.. ends.Select(e => planner.Range(e, a, b))];
            clock.Stop();
            int differ = 0;
            for (int c = 0; c < ends.Count; c++) differ += Differ(got[c], Take(rig, report, ends[c]), a, b);
            output.WriteLine($"[{bars} bars] seek {label}: {clock.Elapsed.TotalMilliseconds:0} ms, {planner.InstrumentFrames} instrument + {planner.EffectFrames} effect frames, "
                + $"{differ} samples differ");
            Assert.Equal(0, differ);
        }

        return new ScaleRun(ms, mib, store.Bytes, both.Bytes - store.Bytes, store.Count, both.Count - store.Count);
    }

    /// <summary>Does policy B scale linearly with the song's length? 32 bars against 128 (or the bars in AMPLE_PULSE_SCALE_BARS, for example 300).</summary>
    [PulseScaleFact]
    public async Task Checkpoint_policy_B_scales_with_the_song_length()
    {
        int bars = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_PULSE_SCALE_BARS"), out int asked) && asked >= 40 ? asked : 128;   // set, so a number below 40 means 128
        ScaleRun small = await ScaleOnce(32);
        ScaleRun big = await ScaleOnce(bars);
        double factor = bars / 32.0;
        output.WriteLine($"{bars} bars is {factor:0.0} x 32 bars: instrument bytes x{(double)big.InstrumentBytes / small.InstrumentBytes:0.00}, "
            + $"effect bytes x{(double)big.EffectBytes / small.EffectBytes:0.00}, "
            + $"creation time x{big.CreateMs / small.CreateMs:0.00}, allocation x{big.AllocMiB / small.AllocMiB:0.00}");
        Assert.True(big.EffectCount > 0 && small.EffectCount > 0);
    }

    /// <summary>
    /// Checkpoints made by the pass that renders each chain once from its start (the pass that makes the takes anyway) against the same render without
    /// capturing: the extra wall time and allocation, for policy A (every bar) and policy C (delay, reverb, chorus every 2 bars, the rest every bar). The
    /// rendered chains are Build's takes bit for bit, and every seek from the captured checkpoints is exact.
    /// </summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Checkpoints_captured_while_the_chains_render_once_give_exact_seeks()
    {
        const int Bars = 32;
        (string song, List<string> ends) = TwentyChainSong(Bars);
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords"), ["line"] = NotesOf(rig, report, "line") };
        short[][][] wanted = [.. ends.Select(e => Take(rig, report, e))];
        (string Label, long A, long B)[] ranges =
        [
            ("bar 5", Bar * 4L, Bar * 5L), ("bar 8", Bar * 7L, Bar * 8L), ("bar 21", Bar * 20L, Bar * 21L), ("mid-bar 17.4", (Bar * 16L) + 35000, (Bar * 17L) + 35000),
        ];
        (string Label, Func<string, long?> Every)[] policies =
        [
            ("A: all 1 bar", _ => Bar), ("C: delay/reverb/chorus 2 bars, rest 1 bar", t => BigStateTypes.Contains(t) ? 2L * Bar : Bar),
        ];

        (double Ms, double MiB, Checkpoints Store, Planner Planner) Render(Func<string, long?> every, bool capture)
        {
            Checkpoints store = new();
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, FromStart);
            long made = GC.GetTotalAllocatedBytes(true);
            Stopwatch clock = Stopwatch.StartNew();
            for (int c = 0; c < ends.Count; c++)
            {
                short[][] got = planner.RenderChain(ends[c], store, every, capture);
                Assert.Equal(0, Differ(got, wanted[c], 0, got[0].Length));   // the pass makes Build's take
            }

            clock.Stop();
            return (clock.Elapsed.TotalMilliseconds, (GC.GetTotalAllocatedBytes(true) - made) / 1048576.0, store, planner);
        }

        Render(policies[0].Every, false);   // warm-up of the code paths
        foreach ((string label, Func<string, long?> every) in policies)
        {
            // two rounds, one after the other, and the faster of each: the wall time of a render on a shared machine varies by about 15 %
            double plainMs = double.MaxValue, capturedMs = double.MaxValue, plainMiB = 0, capturedMiB = 0;
            Planner plain = null!, captured = null!;
            Checkpoints store = null!;
            for (int round = 0; round < 2; round++)
            {
                (double ms, double mib, _, Planner p) = Render(every, false);
                if (ms < plainMs) (plainMs, plainMiB, plain) = (ms, mib, p);
                (ms, mib, Checkpoints made, p) = Render(every, true);
                if (ms < capturedMs) (capturedMs, capturedMiB, captured, store) = (ms, mib, p, made);
            }

            output.WriteLine($"[{label}] render without capturing: {plainMs:0} ms, {plainMiB:0} MiB allocated ({plain.InstrumentFrames} instrument + {plain.EffectFrames} effect frames); "
                + $"with capturing: {capturedMs:0} ms, {capturedMiB:0} MiB allocated; extra {capturedMs - plainMs:0} ms ({(capturedMs / plainMs) - 1:P0}), {capturedMiB - plainMiB:0} MiB; "
                + $"{store.Count} checkpoints, {store.Bytes} bytes ({store.Bytes / 1048576.0:0.0} MiB)");
            Assert.Equal(plain.EffectFrames, captured.EffectFrames);
            foreach ((string rangeLabel, long a, long b) in ranges)
            {
                Planner seeker = new(EngineRig.Spec, doc, notes, Bars, FromStart, Start.Checkpoint, store);
                Stopwatch clock = Stopwatch.StartNew();
                List<short[][]> got = [.. ends.Select(e => seeker.Range(e, a, b))];
                clock.Stop();
                int differ = 0;
                for (int c = 0; c < ends.Count; c++) differ += Differ(got[c], wanted[c], a, b);
                output.WriteLine($"[{label}] seek {rangeLabel}: {clock.Elapsed.TotalMilliseconds:0} ms, {seeker.InstrumentFrames} instrument + {seeker.EffectFrames} effect frames "
                    + $"({seeker.Restored} instruments, {seeker.EffectsRestored} effects restored), {differ} samples differ");
                Assert.Equal(0, differ);
                Assert.True(seeker.EffectsRestored > 0 && seeker.Restored > 0, "the seek used the captured checkpoints");
            }
        }

    }

    private static string ThreeChains(int bars, string chords) => Header()
        + $"midi-clip chords at 1 for {bars} {{\n  chords {chords}\n}}\n"
        + $"synth lead at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"bass low at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + $"piano keys at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\n"
        + "reverb room {\n  from echo.audio -> audio\n}\n"
        + "reverse back {\n  from low.audio -> audio\n}\n"
        + "eq tone {\n  low 3\n  from back.audio -> audio\n}\n"
        + "chorus wide {\n  from keys.audio -> audio\n}\n";

    /// <summary>
    /// Phase 3, instrument checkpoints first: the three ways an instrument reaches a range (play from the start, rebuild the voices from the notes,
    /// rebuild and restore a checkpoint), on early, middle and late ranges, against Build's takes. The instruments are asserted bit for bit; the chain
    /// ends use a 6 s warm-up on the effects (no effect checkpoints yet), so their exactness is an observation.
    /// </summary>
    [Theory]
    [InlineData(32)]
    [InlineData(300)]   // ten minutes
    [Trait("Speed", "Slow")]
    public async Task An_instrument_reaches_a_late_range_from_its_notes_and_a_checkpoint(int bars)
    {
        string song = ThreeChains(bars, "Am F C G");
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, report, "chords") };
        string[] instruments = ["lead", "low", "keys"], ends = ["room", "tone", "wide"];
        Dictionary<string, short[][]> takes = instruments.Concat(ends).ToDictionary(n => n, n => Take(rig, report, n), StringComparer.Ordinal);

        Checkpoints store = new();
        long made = GC.GetTotalAllocatedBytes(true), t0 = Stopwatch.GetTimestamp();
        Planner maker = new(EngineRig.Spec, doc, notes, bars, 6L * Rate);
        foreach (string name in instruments) maker.MakeCheckpoints(name, store);
        output.WriteLine($"{bars} bars: checkpoints {store.Count} in {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms ({maker.InstrumentFrames} frames), "
            + $"{store.Bytes} bytes, {(GC.GetTotalAllocatedBytes(true) - made) / 1048576.0:0.0} MiB allocated while making them");

        foreach (int bar in new[] { 2, bars / 2, bars - 2 })
        {
            long a = ((long)(bar - 1) * Bar) + 7, b = a + Bar;   // just after a checkpoint: the restored low pass has had no time to converge
            foreach (Start mode in new[] { Start.Sequential, Start.Reconstruct, Start.Checkpoint, Start.Checkpoint })
            {
                Planner planner = new(EngineRig.Spec, doc, notes, bars, 6L * Rate, mode, mode == Start.Checkpoint ? store : null);
                long allocated = GC.GetTotalAllocatedBytes(true), t1 = Stopwatch.GetTimestamp();
                int instrumentDiffer = 0, endDiffer = 0;
                foreach (string name in instruments) instrumentDiffer += Differ(planner.Range(name, a, b), takes[name], a, b);
                long instrumentFrames = planner.InstrumentFrames;
                foreach (string name in ends) endDiffer += Differ(planner.Range(name, a, b), takes[name], a, b);
                double ms = Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
                output.WriteLine($"  bar {bar,3} {mode,-11}: instruments {instrumentDiffer} differ ({instrumentFrames} frames, {planner.Restored} restored, "
                    + $"{planner.Approximate} approximate); chain ends {endDiffer} differ; {planner.InstrumentFrames} instrument + {planner.EffectFrames} effect "
                    + $"frames, {ms:0} ms (instruments {planner.InstrumentTime.TotalMilliseconds:0}, effects {planner.EffectTime.TotalMilliseconds:0}), "
                    + $"{(GC.GetTotalAllocatedBytes(true) - allocated) / 1048576.0:0.0} MiB");
                if (mode != Start.Reconstruct) Assert.Equal(0, instrumentDiffer);   // the synth's shared low pass is approximate without a checkpoint
            }
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_checkpoint_of_other_notes_is_refused_after_an_edit()
    {
        const int Bars = 16;
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument before = EngineRig.Parse(ThreeChains(Bars, "Am F C G")), after = EngineRig.Parse(ThreeChains(Bars, "Am F C E"));
        BuildReport first = await rig.Engine.BuildAsync(before), second = await rig.Engine.BuildAsync(after);
        Dictionary<string, byte[]> oldNotes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, first, "chords") };
        Dictionary<string, byte[]> newNotes = new(StringComparer.Ordinal) { ["chords"] = NotesOf(rig, second, "chords") };
        Checkpoints store = new();
        new Planner(EngineRig.Spec, before, oldNotes, Bars, 6L * Rate).MakeCheckpoints("lead", store);
        Planner edited = new(EngineRig.Spec, after, newNotes, Bars, 6L * Rate, Start.Checkpoint, store);
        Assert.NotEqual(store.ByIdentity.Keys.Single(), edited.Identity(after.Blocks.Single(x => x.Name == "lead")));
        long a = 9L * Bar, b = a + Bar;
        short[][] got = edited.Range("lead", a, b);
        Assert.Equal(0, edited.Restored);   // the old state is not used for the new notes
        Assert.Equal(1, edited.Approximate);   // it falls back to a warm-up, and says so
        output.WriteLine($"after an edit: 0 restored, {Differ(got, Take(rig, second, "lead"), a, b)} samples differ with the warm-up fallback");
        new Planner(EngineRig.Spec, after, newNotes, Bars, 6L * Rate).MakeCheckpoints("lead", store);
        Planner remade = new(EngineRig.Spec, after, newNotes, Bars, 6L * Rate, Start.Checkpoint, store);
        Assert.Equal(0, Differ(remade.Range("lead", a, b), Take(rig, second, "lead"), a, b));
        Assert.Equal(1, remade.Restored);
    }
}
