using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// T11 step S0 (plan/pulse/parallel-planner.md sections 6 and 8): the determinism corpus helper. It makes what the planner publishes for a small song
/// (the segment keys, a hash of every segment, the ledger transitions, which bars were made and advanced, the bytes against Build) as a <see cref="CorpusRun"/>
/// and compares two runs. Later steps (S1 to S7) run the same corpus with 1, 2, 4 and 8 workers and with seeded scheduling jitter and must get the same
/// <see cref="CorpusRun"/>. Today only the serial driver exists; <see cref="ICorpusDriver"/> is the seam a parallel driver fills in. Test code only.
/// </summary>
internal sealed record CorpusRequest(string Block, int FromBar, int Bars = 1)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Block}@{FromBar}+{Bars}");
}

/// <summary>A small song with the risk it stands for (D1 to D9 of the design) and the ranges that are asked of it.</summary>
/// <param name="Name">The case's name.</param>
/// <param name="Risk">The shapes of the design (D1 to D9) it stands for.</param>
/// <param name="Song">The song text.</param>
/// <param name="Bars">The song's bars.</param>
/// <param name="Requests">The ranges that are asked.</param>
/// <param name="Files">Writes the files the song reads into the project folder.</param>
/// <param name="Ledger">False for a shape that has no local keys yet (the vocoder): the planner runs on the store alone, with whole-block keys.</param>
internal sealed record CorpusCase(string Name, string Risk, string Song, int Bars, CorpusRequest[] Requests, Action<string>? Files = null, bool Ledger = true);

/// <summary>What to vary in a run: how many workers, which seeded jitter, and the order of the requests (the serial driver only knows the order).</summary>
internal sealed record CorpusOptions(int Workers = 1, int JitterSeed = 0, bool ReverseOrder = false);

/// <summary>
/// The seam for later steps. the argument <c>make</c> makes one request through the planner under test and records it (it is safe to call from several
/// threads); a parallel driver calls it from its pool, <see cref="CorpusJitter"/> in hand, and returns when all are done.
/// </summary>
internal interface ICorpusDriver
{
    void Run(IReadOnlyList<CorpusRequest> requests, Action<CorpusRequest> make, CorpusOptions options, CorpusJitter jitter, Action<CorpusRequest>? warm = null);
}

/// <summary>Today's planner has one caller at a time: requests run one after the other. More than one worker is refused, never quietly run serially.</summary>
internal sealed class SerialCorpusDriver : ICorpusDriver
{
    public void Run(IReadOnlyList<CorpusRequest> requests, Action<CorpusRequest> make, CorpusOptions options, CorpusJitter jitter, Action<CorpusRequest>? warm = null)
    {
        if (options.Workers != 1) throw new NotSupportedException($"{options.Workers} workers: the serial driver runs one request at a time; use the pool driver");
        foreach (CorpusRequest r in options.ReverseOrder ? requests.Reverse() : requests)
        {
            jitter.Point("request");
            make(r);
        }
    }
}

/// <summary>
/// T11 step S2: the parallel driver. Every request is first warmed on the pool, one after the other in the order given (the parallel warm-up of a cold key,
/// <c>warm</c>), then all requests are made together as one batch of the pool, each on its own front. The pool is <c>options.Workers - 1</c> threads and this thread.
/// </summary>
internal sealed class PoolCorpusDriver(PlanPool pool) : ICorpusDriver
{
    public void Run(IReadOnlyList<CorpusRequest> requests, Action<CorpusRequest> make, CorpusOptions options, CorpusJitter jitter, Action<CorpusRequest>? warm = null)
    {
        CorpusRequest[] ordered = [.. options.ReverseOrder ? requests.Reverse() : requests];
        if (warm is not null)
        {
            foreach (CorpusRequest r in ordered)
            {
                jitter.Point("warm-request");
                warm(r);
            }
        }

        pool.Run([.. ordered.Select(r => (Action<Func<bool>>)(_ =>
        {
            jitter.Point("request");
            make(r);
        }))]);
    }
}

/// <summary>
/// Seeded scheduling jitter: <see cref="Point"/> sleeps 0 to 2 ms, the length decided by the seed, the point's name and how often that point was passed, so
/// a seed gives the same pauses in every run. Seed 0 is no jitter. The planner has no hook yet; S1 and S2 put calls at the points the design names (chain
/// lock entry, claim entry, after claim before make, between bars, at the pool pick).
/// </summary>
internal sealed class CorpusJitter(int seed)
{
    private readonly ConcurrentDictionary<string, int> passes = new(StringComparer.Ordinal);

    public int Seed { get; } = seed;

    public int Points => passes.Values.Sum();

    public void Point(string name)
    {
        if (Seed == 0) return;
        int n = passes.AddOrUpdate(name, 1, (_, c) => c + 1);
        uint h = unchecked((uint)Seed * 2654435761u) ^ (uint)StringComparer.Ordinal.GetHashCode(name) ^ ((uint)n * 40503u);
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        int micros = (int)(h % 2001);   // 0 to 2 ms
        if (micros > 0) Thread.Sleep(TimeSpan.FromTicks(micros * 10L));
    }
}

/// <summary>Everything one run records. Lists and dictionaries are sorted, so two runs are equal when they hold the same things, whatever order they were made in.</summary>
internal sealed record CorpusRun(
    string Case,
    CorpusOptions Options,
    IReadOnlyList<string> Keys,   // "block@bar" -> segment key, as "block@bar=key"
    IReadOnlyDictionary<string, string> SegmentHashes,   // "block@bar" -> sha256 of the segment held in the store, or "absent"
    IReadOnlyDictionary<string, string> ResultHashes,   // request -> sha256 of the frames the request returned
    IReadOnlyDictionary<string, int> BuildDiffer,   // request -> samples that differ from Build's take (must be 0)
    IReadOnlyList<string> Transitions,   // ledger "transition=next state", sorted
    IReadOnlyList<string> MadeSegments,   // "block@bar" for every segment the planner made, sorted, duplicates kept
    IReadOnlyList<string> AdvancedBars,   // "block@bar" for every transition computed, sorted, duplicates kept
    int Advanced,
    int Reused,
    long StoreDuplicates,
    long StoreSharedWaits,
    int WarmedBranches = 0);   // branches the warm-up handed to the pool (not compared: it is how the run was made, not what it made)

/// <summary>The songs, the build of a song, the run and the comparison.</summary>
internal static class PulseParallelCorpus
{
    private const string Chords = "Am F C G Am F C G";

    public static string Hash(short[][] frames)
    {
        using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[2];
        foreach (short[] channel in frames)
        {
            sha.AppendData(BitConverter.GetBytes((long)channel.Length));
            foreach (short s in channel)
            {
                BinaryPrimitives.WriteInt16LittleEndian(buffer, s);
                sha.AppendData(buffer);
            }
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    // ---------------------------------------------------------------- the songs

    private static string Clip(string name, int bars, string chords = Chords) => $"midi-clip {name} at 1 for {bars} {{\n  chords {chords}\n}}\n";

    private static CorpusRequest[] MasterAt(int bars, params string[] more) =>
        [.. new[] { 0, 3, bars - 1 }.Select(b => new CorpusRequest("master", b)), .. more.Select(m => new CorpusRequest(m, 2)), new CorpusRequest("master", 1, 3)];

    private static string Many(int inputs)
    {
        string[] instruments = ["synth", "bass", "piano"], effects = ["delay", "reverb", "chorus", "phaser"], pans = ["l", "r", "c"];
        StringBuilder s = new(P.Header());
        s.Append(Clip("chords", 8)).Append("midi-clip line at 1 for 8 {\n  chords Dm G C Am Dm G C Am\n}\n");
        StringBuilder gains = new(), pan = new(), from = new();
        for (int k = 1; k <= inputs; k++)
        {
            // a gain of its own makes every input another block: a synth builds with seed 0 (BuildEngine.RenderSeed), so i1 and i7 would be the same
            // block with the same keys and share their segments, and which of two threads renders a shared bar is whoever claims it first
            s.Append(CultureInfo.InvariantCulture, $"{instruments[k % 3]} i{k} at 1 for 8 {{\n  gain -{k} dB\n  from {(k % 2 == 0 ? "chords" : "line")}.notes -> notes\n}}\n");
            s.Append(CultureInfo.InvariantCulture, $"{effects[k % 4]} e{k} {{\n  from i{k}.audio -> audio\n}}\n");
            gains.Append(CultureInfo.InvariantCulture, $"{-(k % 5) - 3} ");
            pan.Append(pans[k % 3]).Append(' ');
            from.Append(CultureInfo.InvariantCulture, $"  from e{k}.audio -> audio{k}\n");
        }

        s.Append(CultureInfo.InvariantCulture, $"mixer mix {{\n  gains {gains.ToString().Trim()}\n  pan {pan.ToString().Trim()}\n{from}}}\n");
        s.Append("master master {\n  limiter -6 dB\n  from mix.audio -> audio\n}\n");
        return s.ToString();
    }

    /// <summary>The same mixer with its gains in another order: the sound differs, so a comparison must see it (the "reordered mix" mutation).</summary>
    public static string ManyReorderedGains(int inputs) =>
        Many(inputs).Replace("gains -4 -5 -6 -7 -3 -4", "gains -3 -4 -7 -6 -5 -4", StringComparison.Ordinal);

    public static IReadOnlyList<CorpusCase> Cases { get; } = MakeCases();

    private static List<CorpusCase> MakeCases() =>
    [
        new("reverse-chain", "D1 D4: a reverse reads the whole take of its input",
            P.Header() + Clip("chords", 8) + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\nreverse back {\n  from echo.audio -> audio\n}\n"
            + "reverb room {\n  from back.audio -> audio\n}\nmaster master {\n  from room.audio -> audio\n}\n",
            8, MasterAt(8, "room")),
        new("mixer-many-inputs", "D2 D3: a mixer with 12 inputs sums in 64 bit integers, whatever the order", Many(12), 8, MasterAt(8, "mix")),
        new("keyed-compressor", "D1 D5: a sidechain compressor is keyed by another branch and its state advances with the key",
            P.Header() + Clip("chords", 8) + Clip("beat", 8, "Dm G C Am Dm G C Am")
            + "synth pad at 1 for 8 {\n  from chords.notes -> notes\n}\nbass kick at 1 for 8 {\n  from beat.notes -> notes\n}\n"
            + "compressor duck {\n  threshold -50 dB\n  ratio 3\n  attack 5 ms\n  release 180 ms\n  from pad.audio -> audio\n  from kick.audio -> key\n}\n"
            + "master master {\n  from duck.audio -> audio\n}\n",
            8, MasterAt(8, "duck")),
        new("fan-out-limiter", "D1 D5: one source read by two effects and a mixer, a look-ahead limiter before the mixer",
            P.Header() + Clip("chords", 8) + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from lead.audio -> audio\n}\nchorus wide {\n  from lead.audio -> audio\n}\n"
            + "limiter lim {\n  from echo.audio -> audio\n}\n"
            + "mixer mix {\n  gains -3 -6 0\n  pan l r c\n  from lim.audio -> audio1\n  from wide.audio -> audio2\n  from lead.audio -> audio3\n}\n"
            + "master master {\n  from mix.audio -> audio\n}\n",
            8, MasterAt(8, "mix", "lim")),
        new("convolution", "D4 D8: a convolution tail reaches into the next bar, its response is a file", ConvolutionSong(),
            6, MasterAt(6, "verb"), root => File.WriteAllBytes(Path.Combine(root, "ir.wav"), ImpulseWav(1))),
        new("follow-control", "D6: a follow measures the whole input and drives a filter cutoff",
            P.Header() + Clip("chords", 6) + "synth lead at 1 for 6 {\n  from chords.notes -> notes\n}\n"
            + "pan wide {\n  pan -70\n  from lead.audio -> audio\n}\n"
            + "follow env {\n  band low\n  attack 20 ms\n  from wide.audio -> audio\n}\n"
            + "filter lp {\n  type lowpass\n  cutoff 110 Hz + 1100 * env.level\n  from lead.audio -> audio\n}\nmaster master {\n  from lp.audio -> audio\n}\n",
            6, MasterAt(6, "lp")),
        new("vocoder", "D4: a vocoder accumulates doubles over the whole take with two inputs",
            P.Header() + Clip("chords", 6) + "synth lead at 1 for 6 {\n  from chords.notes -> notes\n}\npiano talk at 1 for 6 {\n  from chords.notes -> notes\n}\n"
            + "vocoder v {\n  from lead.audio -> carrier\n  from talk.audio -> modulator\n}\nmaster master {\n  from v.audio -> audio\n}\n",
            6, MasterAt(6, "v"), Ledger: false),
        new("gm-soundfont", "D1: a gm instrument is made per call and its level is measured over the whole take",
            P.Header() + Clip("chords", 8) + "gm lead at 1 for 8 {\n  file \"font.sf2\"\n  program 5\n  from chords.notes -> notes\n}\n"
            + "reverb room {\n  from lead.audio -> audio\n}\nmaster master {\n  from room.audio -> audio\n}\n",
            8, MasterAt(8, "lead"), root => File.WriteAllBytes(Path.Combine(root, "font.sf2"), Sf2Songs.Rich())),
        new("stateful-filters", "D8: filters and time effects carry state from bar to bar (the ledger advances them)",
            P.Header() + Clip("chords", 8) + "synth lead at 1 for 8 {\n  release 900 ms\n  from chords.notes -> notes\n}\n"
            + "filter f1 {\n  type lowpass\n  cutoff 900 Hz\n  from lead.audio -> audio\n}\nphaser ph {\n  from f1.audio -> audio\n}\n"
            + "flanger fl {\n  from ph.audio -> audio\n}\nchorus ch {\n  from fl.audio -> audio\n}\n"
            + "compressor cp {\n  threshold -30 dB\n  release 250 ms\n  from ch.audio -> audio\n}\nmaster master {\n  from cp.audio -> audio\n}\n",
            8, MasterAt(8, "ph", "cp")),
        new("placed-bus-crossfade", "D2 D5: a block placed after bar 1, a bus and a crossfade",
            P.Header() + Clip("chords", 8) + "midi-clip line at 5 for 4 {\n  chords Dm G C Am\n}\n"
            + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\nbass low at 5 for 4 {\n  from line.notes -> notes\n}\n"
            + "piano keys at 1 for 8 {\n  from chords.notes -> notes\n}\n"
            + "delay echo {\n  time 250 ms\n  from lead.audio -> audio\n}\nreverb room {\n  from low.audio -> audio\n}\n"
            + "mixer mix {\n  gains -3 -6 0\n  pan l r c\n  from echo.audio -> audio1\n  from room.audio -> audio2\n  from keys.audio -> audio3\n}\n"
            + "bus keysbus {\n  gain -2\n  from keys.audio -> audio1\n}\n"
            + "crossfade xf {\n  from echo.audio -> a\n  from keys.audio -> b\n}\n"
            + "mixer top {\n  from keysbus.audio -> audio1\n  from mix.audio -> audio2\n}\n"
            + "master master {\n  from top.audio -> audio\n}\n",
            8, MasterAt(8, "mix", "top", "keysbus")),
    ];

    private static string ConvolutionSong() => P.Header() + Clip("chords", 6, "Am F C G Dm Am") + "synth lead at 1 for 6 {\n  release 900 ms\n  from chords.notes -> notes\n}\n"
        + "convolution verb {\n  file \"ir.wav\"\n  mix 60\n  predelay 100 ms\n  length 1 s\n  from lead.audio -> audio\n}\nmaster master {\n  from verb.audio -> audio\n}\n";

    // a decaying noise of 0.4 s from a linear congruential generator (the same bytes everywhere), mono 16 bit
    private static byte[] ImpulseWav(int seed)
    {
        int frames = (int)(0.4 * P.Rate);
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
        uint x = ((uint)seed * 2654435761u) + 1;
        for (int i = 0; i < frames; i++)
        {
            x = (x * 1664525u) + 1013904223u;
            double decay = Math.Exp(-6.0 * i / frames);
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(44 + (2 * i)), (short)(((int)(x >> 16) - 32768) * decay * (i == 0 ? 1.0 : 0.5)));
        }

        return b;
    }

    // ---------------------------------------------------------------- build and run

    /// <summary>A case built once with the offline engine: its rig, parsed song, notes, controls and Build's take of every block that is asked for.</summary>
    internal sealed class Built : IDisposable
    {
        private readonly EngineRig rig;

        private Built(CorpusCase corpus, EngineRig rig, AmpleDocument doc, Dictionary<string, byte[]> notes, Dictionary<string, short[][]> wanted, Dictionary<string, byte[]> controls)
        {
            Case = corpus;
            this.rig = rig;
            Doc = doc;
            Notes = notes;
            Wanted = wanted;
            Controls = controls;
        }

        public CorpusCase Case { get; }

        public AmpleDocument Doc { get; }

        public Dictionary<string, byte[]> Notes { get; }

        public Dictionary<string, short[][]> Wanted { get; }

        public Dictionary<string, byte[]> Controls { get; }

        public string ProjectRoot => rig.ProjectRoot;

        public static async Task<Built> CreateAsync(CorpusCase corpus)
        {
            EngineRig rig = await EngineRig.CreateAsync();
            try
            {
                corpus.Files?.Invoke(rig.ProjectRoot);
                AmpleDocument doc = EngineRig.Parse(corpus.Song);
                Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
                BuildReport report = await rig.Engine.BuildAsync(doc);
                foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{corpus.Name}: {bad.Block}: {bad.Status} {bad.Message}");
                Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
                foreach (BlockNode clip in doc.Blocks.Where(b => b.Type == "midi-clip")) notes[clip.Name] = P.NotesOf(rig, report, clip.Name);
                Dictionary<string, short[][]> wanted = new(StringComparer.Ordinal);
                foreach (string block in corpus.Requests.Select(r => r.Block).Distinct(StringComparer.Ordinal)) wanted[block] = P.Take(rig, report, block);
                Dictionary<string, byte[]> controls = [];
                if (doc.Blocks.Any(b => b.Type == "follow"))
                {
                    Planner first = new(EngineRig.Spec, doc, notes, corpus.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = rig.ProjectRoot };
                    controls = first.FollowControls();
                }

                return new Built(corpus, rig, doc, notes, wanted, controls);
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        public void Dispose() => rig.Dispose();
    }

    /// <summary>One run on a fresh store, ledger and planner (the cold start every step is measured from).</summary>
    public static CorpusRun Run(Built built, CorpusOptions? options = null, ICorpusDriver? driver = null)
    {
        options ??= new CorpusOptions();
        using PlanPool? pool = options.Workers > 1 ? new PlanPool(options.Workers - 1) : null;
        driver ??= pool is null ? new SerialCorpusDriver() : new PoolCorpusDriver(pool);
        CorpusJitter jitter = new(options.JitterSeed);
        SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1);
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, built.Doc, built.Notes, built.Case.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, built.Case.Ledger ? ledger : null)
        {
            ProjectRoot = built.ProjectRoot,
            Controls = built.Controls.Count > 0 ? built.Controls : null,
        };
        if (options.JitterSeed != 0)
        {
            planner.Probe = point => jitter.Point(point);
            if (pool is not null) pool.Probe = point => jitter.Point("pool-" + point);
        }

        ConcurrentDictionary<string, string> results = new(StringComparer.Ordinal);
        ConcurrentDictionary<string, int> differ = new(StringComparer.Ordinal);
        int warmed = 0;   // the warm-up calls come one after the other from this thread
        driver.Run(built.Case.Requests, r =>
        {
            long a = (long)r.FromBar * planner.Bar, b = a + ((long)r.Bars * planner.Bar);
            short[][] got = (pool is null ? planner : planner.Fork()).Range(r.Block, a, b);
            jitter.Point("made");
            results[r.ToString()] = Hash(got);
            differ[r.ToString()] = P.Differ(got, built.Wanted[r.Block], a, b);
        }, options, jitter, pool is null ? null : r =>
        {
            long a = (long)r.FromBar * planner.Bar, b = a + ((long)r.Bars * planner.Bar);
            warmed += planner.WarmTo(r.Block, a, b, pool, PlanPriority.Foreground, null, 1, CancellationToken.None);
        });

        // after the work: the key of every bar that was asked for and the segment the store holds under it
        SortedDictionary<string, string> keys = new(StringComparer.Ordinal), hashes = new(StringComparer.Ordinal);
        foreach (CorpusRequest r in built.Case.Requests)
        {
            for (int bar = r.FromBar; bar < r.FromBar + r.Bars; bar++)
            {
                long a = (long)bar * planner.Bar, b = a + planner.Bar;
                string id = string.Create(CultureInfo.InvariantCulture, $"{r.Block}@{bar}");
                string key = built.Case.Ledger ? planner.SegKey(r.Block, a, b) : planner.SegmentKey(r.Block);
                keys[id] = key;
                hashes[id] = store.TryGet(key, a, b, out short[][] held) && held.Length == 2 ? Hash(held) : "absent";
            }
        }

        SegmentStoreStats stats = store.Stats();
        return new CorpusRun(
            built.Case.Name,
            options,
            [.. keys.Select(k => $"{k.Key}={k.Value}")],
            hashes,
            new SortedDictionary<string, string>(results, StringComparer.Ordinal),
            new SortedDictionary<string, int>(differ, StringComparer.Ordinal),
            [.. ledger.Transitions.Select(t => $"{t.Key}={t.Value}").Order(StringComparer.Ordinal)],
            [.. planner.MadeSegments.Select(Id).Order(StringComparer.Ordinal)],
            [.. planner.AdvancedBars.Select(Id).Order(StringComparer.Ordinal)],
            ledger.Advanced,
            ledger.Reused,
            stats.Duplicates,
            stats.SharedWaits,
            warmed);
    }

    private static string Id((string Block, int Bar) x) => string.Create(CultureInfo.InvariantCulture, $"{x.Block}@{x.Bar}");

    /// <summary>What a run must satisfy by itself (not against another run): Build's bytes, every segment made once, every asked bar held, no duplicate publish.</summary>
    public static List<string> Problems(CorpusRun run)
    {
        List<string> problems = [];
        problems.AddRange(run.BuildDiffer.Where(d => d.Value != 0).Select(d => $"{run.Case}: request {d.Key} differs from Build in {d.Value} samples"));
        problems.AddRange(run.MadeSegments.GroupBy(x => x, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => $"{run.Case}: segment {g.Key} was made {g.Count()} times"));
        problems.AddRange(run.AdvancedBars.GroupBy(x => x, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => $"{run.Case}: transition {g.Key} was computed {g.Count()} times"));
        problems.AddRange(run.SegmentHashes.Where(h => h.Value == "absent").Select(h => $"{run.Case}: segment {h.Key} is not in the store"));
        if (run.StoreDuplicates != 0) problems.Add($"{run.Case}: the store saw {run.StoreDuplicates} duplicate publishes");
        return problems;
    }

    /// <summary>
    /// The differences between two runs of the same case, empty when they are the same. Everything is compared: keys, the hash of each segment and of each result,
    /// the ledger transitions as sorted lists, the made and advanced bars (with duplicates), the counters, and the difference from Build.
    /// <paramref name="compareWork"/> false leaves out what depends on the order the requests came in (transitions, made and advanced bars, counters): what a
    /// run published and returned must not depend on the order, but the work it needed to get there can.
    /// </summary>
    public static List<string> Compare(CorpusRun expected, CorpusRun actual, bool compareWork = true)
    {
        List<string> d = [];
        if (expected.Case != actual.Case) d.Add($"case {expected.Case} against {actual.Case}");
        DiffLists("key", expected.Keys, actual.Keys, d);
        DiffMaps("segment hash", expected.SegmentHashes, actual.SegmentHashes, d);
        DiffMaps("result hash", expected.ResultHashes, actual.ResultHashes, d);
        DiffMaps("differ from Build", expected.BuildDiffer.ToDictionary(x => x.Key, x => x.Value.ToString(CultureInfo.InvariantCulture)),
            actual.BuildDiffer.ToDictionary(x => x.Key, x => x.Value.ToString(CultureInfo.InvariantCulture)), d);
        if (!compareWork) return d;
        DiffLists("transition", expected.Transitions, actual.Transitions, d);
        DiffLists("made segment", expected.MadeSegments, actual.MadeSegments, d);
        DiffLists("advanced bar", expected.AdvancedBars, actual.AdvancedBars, d);
        if (expected.Advanced != actual.Advanced) d.Add($"ledger advanced {expected.Advanced} against {actual.Advanced}");
        if (expected.Reused != actual.Reused) d.Add($"ledger reused {expected.Reused} against {actual.Reused}");
        if (expected.StoreDuplicates != actual.StoreDuplicates) d.Add($"store duplicates {expected.StoreDuplicates} against {actual.StoreDuplicates}");
        return d;
    }

    private static void DiffLists(string what, IReadOnlyList<string> a, IReadOnlyList<string> b, List<string> into)
    {
        if (a.Count != b.Count) into.Add($"{what}: {a.Count} entries against {b.Count}");
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) into.Add($"{what} #{i}: {a[i]} against {b[i]}");
        }
    }

    private static void DiffMaps(string what, IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b, List<string> into)
    {
        foreach (string k in a.Keys.Union(b.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            bool inA = a.TryGetValue(k, out string? x), inB = b.TryGetValue(k, out string? y);
            if (!inA || !inB) into.Add($"{what} {k}: {(inA ? "only in the first run" : "only in the second run")}");
            else if (!string.Equals(x, y, StringComparison.Ordinal)) into.Add($"{what} {k}: {x} against {y}");
        }
    }
}
