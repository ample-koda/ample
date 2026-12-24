using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// Resource accounting of a build: what a build writes (logical and packed), how many block outputs it holds in memory at once, and what a cancelled build leaves behind.
/// The numbers are printed (run with <c>--logger "console;verbosity=detailed"</c>); the tests assert only what must always hold, not exact values.
/// </summary>
[Trait("Category", "Engine")]
[Collection("Build resource measurements (process-wide gauge)")]
public sealed class BuildResourceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Voices = 6;

    /// <summary>
    /// The gauge is process-wide, so a build of any other test class running at the same time adds to it. The gauge asserts only hold when this test runs alone
    /// (<c>AMPLE_RESOURCE_ISOLATED=1</c>, one test per <c>dotnet test</c> process); the numbers are printed either way.
    /// </summary>
    private static bool Isolated => Environment.GetEnvironmentVariable("AMPLE_RESOURCE_ISOLATED") == "1";

    /// <summary>
    /// A song of many blocks: <paramref name="voices"/> pianos, each through a reverb and a filter, one mixer and a master. With <paramref name="distinct"/> every piano has its
    /// own clip (the chord list turned by the voice number), otherwise all pianos play one clip and the takebank stores their identical sound once.
    /// </summary>
    private static string Song(int bars, int voices = Voices, string firstReverbMix = "30", string chordList = "Am F C G Dm Em", bool distinct = true, bool varied = false)
    {
        string[] chords = varied ? VariedChords(Math.Max(bars + 8, 72)) : chordList.Split(' ');
        if (varied && chordList.EndsWith("Bm", StringComparison.Ordinal)) chords[5] = "Bm";   // the small edit of the chord case
        System.Text.StringBuilder sb = new();
        sb.Append("composition \"resources\" { ample 1  tempo 120  master-seed 7 }\n");
        for (int i = 1; i <= voices; i++)
        {
            int shift = distinct ? i - 1 : 0;
            if (i > 1 && !distinct) break;
            string progression = string.Join(' ', Enumerable.Range(0, bars).Select(n => chords[(n + shift) % chords.Length]));
            sb.Append(CultureInfo.InvariantCulture, $"midi-clip chords{i} at 1 for {bars} {{\n  chords {progression}\n}}\n");
        }

        for (int i = 1; i <= voices; i++)
        {
            string clip = distinct ? "chords" + i : "chords1";
            sb.Append(CultureInfo.InvariantCulture, $"piano keys{i} at 1 for {bars} {{\n  from {clip}.notes -> notes\n}}\n");
            string mix = i == 1 ? firstReverbMix : (10 + (i * 7)).ToString(CultureInfo.InvariantCulture);
            sb.Append(CultureInfo.InvariantCulture, $"reverb wet{i} {{\n  from keys{i}.audio -> audio\n  mix {mix}\n}}\n");
            sb.Append(CultureInfo.InvariantCulture, $"filter dark{i} {{\n  from wet{i}.audio -> audio\n}}\n");
        }

        sb.Append("mixer mix {\n");
        for (int i = 1; i <= voices; i++) sb.Append(CultureInfo.InvariantCulture, $"  from dark{i}.audio -> audio{i}\n");
        sb.Append("}\nmaster master bake {\n  from mix.audio -> audio\n}\n");
        return sb.ToString();
    }

    /// <summary>A long progression that does not repeat (a fixed pseudo-random walk over twelve roots and four qualities), so the sound has no period the compressor can use.</summary>
    private static string[] VariedChords(int count)
    {
        string[] roots = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];
        string[] qualities = ["", "m", "7", "m7"];
        uint state = 12345;
        string[] result = new string[count];
        for (int i = 0; i < count; i++)
        {
            state = unchecked((state * 1664525u) + 1013904223u);
            result[i] = roots[(int)((state >> 16) % 12)] + qualities[(int)((state >> 8) % 4)];
        }

        return result;
    }

    /// <summary>The RMS of the master per section of 16 bars (the build is 44.1 kHz; the WAV header says channels and bits).</summary>
    private static string RmsPerSection(byte[] wav, int bars)
    {
        int channels = BitConverter.ToInt16(wav, 22);
        int bits = BitConverter.ToInt16(wav, 34);
        int dataAt = 12;
        while (dataAt + 8 <= wav.Length && System.Text.Encoding.ASCII.GetString(wav, dataAt, 4) != "data") dataAt += 8 + BitConverter.ToInt32(wav, dataAt + 4);
        int start = dataAt + 8;
        int bytesPerSample = bits / 8;
        long samples = (wav.Length - start) / bytesPerSample;
        long frames = samples / channels;
        List<string> parts = [];
        long perSection = frames * 16 / bars;
        for (int section = 0; section * 16 < bars; section++)
        {
            double sum = 0;
            long count = 0;
            long from = section * perSection;
            long to = Math.Min(frames, from + perSection);
            for (long f = from; f < to; f += 7)
            {
                long at = start + (f * channels * bytesPerSample);
                double v = bits == 32 ? BitConverter.ToSingle(wav, (int)at) : BitConverter.ToInt16(wav, (int)at) / 32768.0;
                sum += v * v;
                count++;
            }

            parts.Add($"bars {(section * 16) + 1}-{Math.Min(bars, (section + 1) * 16)}: {(count == 0 ? 0 : Math.Sqrt(sum / count)):0.0000}");
        }

        return $"master {channels} ch, {bits} bit, {frames / 44100.0:0.0} s; RMS per 16 bars " + string.Join("; ", parts);
    }

    private static BenchLedger.Record NewRecord(string scenario, string cache, JsonObject settings)
    {
        BenchLedger.Record rec = BenchLedger.Create("resource-v1", scenario, "milestone", cache, "BuildResourceTests", typeof(BuildResourceTests).Assembly);
        foreach ((string key, JsonNode? value) in settings) rec.Settings[key] = value?.DeepClone();
        rec.Notes = "exploratory; metric kind says process, component or estimated (resource-accounting.md section 4)";
        return rec;
    }

    private sealed record Stored(HashSet<string> Takes, HashSet<string> Data, long Logical, long Packed);

    private static Stored Snapshot(EngineRig r)
    {
        HashSet<string> takes = [];
        HashSet<string> data = [];
        foreach (Ample.Storage.Takes.TakeRecord take in r.Bank.ListTakes())
        {
            takes.Add(take.TakeId);
            foreach (Ample.Storage.Takes.TakeDataRef d in take.Data) data.Add(d.DataId);
        }

        return new Stored(takes, data, data.Sum(r.Bank.SizeOfData), data.Sum(r.Bank.DiskSizeOfData));
    }

    private (long Logical, long Packed, int Blobs, int NewTakes) Delta(
        EngineRig r, Stored before, string label, double songMinutes, string? masterTake, (string Scenario, string Cache, JsonObject Settings)? ledger = null)
    {
        Stored after = Snapshot(r);
        List<string> added = [.. after.Data.Except(before.Data)];
        long logical = added.Sum(r.Bank.SizeOfData);
        long packed = added.Sum(r.Bank.DiskSizeOfData);
        int newTakes = after.Takes.Except(before.Takes).Count();
        long masterLogical = 0, masterPacked = 0;
        if (masterTake is not null && added.Count > 0)
        {
            foreach (string id in r.Bank.GetTake(masterTake).Data.Select(d => d.DataId).Distinct().Where(added.Contains))
            {
                masterLogical += r.Bank.SizeOfData(id);
                masterPacked += r.Bank.DiskSizeOfData(id);
            }
        }

        long interLogical = logical - masterLogical;
        long interPacked = packed - masterPacked;
        string ratio(long a, long b) => b == 0 ? "n/a" : (a / (double)b).ToString("0.0", CultureInfo.InvariantCulture);
        output.WriteLine($"[{label}] new takes {newTakes}, new blobs {added.Count}; written logical {logical / 1048576.0:0.0} MB, packed {packed / 1048576.0:0.0} MB "
            + $"(pack ratio {ratio(packed, logical)}); final master logical {masterLogical / 1048576.0:0.0} MB, packed {masterPacked / 1048576.0:0.0} MB; "
            + $"intermediate/final logical {ratio(interLogical, masterLogical)}x, packed {ratio(interPacked, masterPacked)}x; "
            + $"logical per song minute {(songMinutes > 0 ? (logical / 1048576.0 / songMinutes).ToString("0.0", CultureInfo.InvariantCulture) : "n/a")} MB/min");
        if (ledger is { } l && BenchLedger.Enabled)
        {
            BenchLedger.Record rec = NewRecord(l.Scenario, l.Cache, l.Settings);
            rec.Value("disk.written.logical", "MB", logical / 1e6, "component").Value("disk.written.packed", "MB", packed / 1e6, "component")
                .Value("takes.written", "count", newTakes, "component").Value("disk.final.logical", "MB", masterLogical / 1e6, "component");
            if (masterLogical > 0)
            {
                rec.Value("disk.amplification.logical", "ratio", logical / (double)masterLogical, "component")
                    .Value("disk.amplification.packed", "ratio", packed / (double)masterPacked, "component");
            }

            BenchLedger.Append(rec);
        }

        return (logical, packed, added.Count, newTakes);
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(64, true)]
    [InlineData(16, false)]
    [InlineData(64, false)]
    [InlineData(16, true, true)]
    [InlineData(64, true, true)]
    [Trait("Speed", "Slow")]
    public async Task What_a_build_writes_cold_unchanged_and_after_one_small_edit(int bars, bool distinct, bool varied = false)
    {
        using EngineRig r = await EngineRig.CreateAsync();
        double minutes = bars * 4 * 60.0 / 120 / 60;   // 4/4 at 120 bpm: 2 s a bar
        string voicesText = distinct ? "each voice its own notes" : "all voices the same notes";
        output.WriteLine($"--- {bars} bars ({minutes:0.0} min), {Voices} voices, {voicesText}{(varied ? ", chords never repeat" : ", chords repeat every 6 bars")}");

        JsonObject song = new() { ["bars"] = bars, ["voices"] = Voices, ["distinctVoices"] = distinct, ["chordsNeverRepeat"] = varied, ["parallelism"] = 0 };
        Stored empty = Snapshot(r);
        BuildReport cold = await r.Engine.BuildAsync(EngineRig.Parse(Song(bars, distinct: distinct, varied: varied)));
        Assert.DoesNotContain(cold.Blocks, b => b.Status == "failed");
        (long coldLogical, long coldPacked, _, int coldTakes) = Delta(r, empty, "cold", minutes, cold.MasterTakeId, ("R1-build-cold", "cold", song));
        output.WriteLine(RmsPerSection(r.Master(cold), bars));
        Assert.True(coldLogical > 0 && coldTakes >= cold.Misses);
        Assert.True(coldPacked <= coldLogical, "a packed blob is never bigger than the plain one");

        Stored afterCold = Snapshot(r);
        BuildReport unchanged = await r.Engine.BuildAsync(EngineRig.Parse(Song(bars, distinct: distinct, varied: varied)));
        (long sameLogical, _, _, int sameTakes) = Delta(r, afterCold, "rebuild unchanged", minutes, null, ("R1-build-unchanged", "warm", song));
        Assert.Equal(0, unchanged.Misses);
        Assert.Equal(0, sameLogical);
        Assert.Equal(0, sameTakes);

        Stored beforeEdit = Snapshot(r);
        BuildReport edited = await r.Engine.BuildAsync(EngineRig.Parse(Song(bars, firstReverbMix: "60", distinct: distinct, varied: varied)));
        (long editLogical, _, _, int editTakes) = Delta(
            r, beforeEdit, "one reverb mix edited (one voice, then mixer and master)", minutes, edited.MasterTakeId, ("R1-build-edit-one-voice", "partial", song));
        Assert.True(edited.Misses is > 0 && edited.Misses < cold.Misses, "only the edited voice and what follows it are made again");
        Assert.True(editLogical < coldLogical && editTakes < coldTakes, "a small edit writes less than a cold build");

        Stored beforeChord = Snapshot(r);
        BuildReport notes = await r.Engine.BuildAsync(EngineRig.Parse(Song(bars, chordList: "Am F C G Dm Bm", distinct: distinct, varied: varied)));
        Delta(r, beforeChord, "one chord changed in the clip (every voice follows)", minutes, notes.MasterTakeId, ("R1-build-edit-chord", "partial", song));
        output.WriteLine($"misses: cold {cold.Misses}, unchanged {unchanged.Misses}, mix edit {edited.Misses}, chord edit {notes.Misses}");
    }

    // Run each of these two in its own process (dotnet test --filter on one name) so that no other test adds to the process numbers.
    [Fact]
    [Trait("Speed", "Slow")]
    public Task Memory_of_a_build_with_one_block_at_a_time() => MeasureMemoryAsync(1);

    [Fact]
    [Trait("Speed", "Slow")]
    public Task Memory_of_a_build_with_the_default_parallelism() => MeasureMemoryAsync(0);

    private async Task MeasureMemoryAsync(int parallelism)
    {
        const int Bars = 32;
        const double Mb = 1048576.0;
        using EngineRig r = await EngineRig.CreateAsync();
        BuildEngine.SharedInputs.Clear();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long heapBefore = GC.GetTotalMemory(true);
        long gen2Before = GC.CollectionCount(2);
        long lohBefore = GC.GetGCMemoryInfo().GenerationInfo[3].SizeAfterBytes;
        long wsBefore, privBefore;
        using (Process p = Process.GetCurrentProcess())
        {
            wsBefore = p.WorkingSet64;
            privBefore = p.PrivateMemorySize64;
        }

        OutputGauge.Reset();
        BuildEngine.SharedInputs.ResetPeak();
        long peakWs = wsBefore, peakPrivate = privBefore, peakHeap = heapBefore;
        bool sampling = true;
        Thread sampler = new(() =>
        {
            using Process me = Process.GetCurrentProcess();
            while (Volatile.Read(ref sampling))
            {
                me.Refresh();
                peakWs = Math.Max(peakWs, me.WorkingSet64);
                peakPrivate = Math.Max(peakPrivate, me.PrivateMemorySize64);
                peakHeap = Math.Max(peakHeap, GC.GetTotalMemory(false));
                Thread.Sleep(15);
            }
        })
        { IsBackground = true };
        sampler.Start();
        BuildReport report;
        try
        {
            report = await r.Engine.BuildAsync(EngineRig.Parse(Song(Bars)), new BuildOptions(Parallelism: parallelism));
        }
        finally
        {
            Volatile.Write(ref sampling, false);
            sampler.Join();
        }

        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        long outputsPeak = OutputGauge.PeakBytes, outputsPeakCount = OutputGauge.PeakCount, outputsTotal = OutputGauge.TotalBytes;
        long inputPeak = BuildEngine.SharedInputs.PeakHeldBytes, inputHeld = BuildEngine.SharedInputs.HeldBytes;
        long gen2 = GC.CollectionCount(2) - gen2Before;
        long pauseMs = (long)GC.GetTotalPauseDuration().TotalMilliseconds;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GCMemoryInfo afterFull = GC.GetGCMemoryInfo();
        long retained = GC.GetTotalMemory(true);
        long lohAfter = afterFull.GenerationInfo[3].SizeAfterBytes;
        string label = parallelism == 0 ? $"default parallelism ({BuildParallelism.Cores} cores)" : $"parallelism {parallelism}";
        output.WriteLine($"=== {label}, {Bars} bars, {report.Misses} blocks rendered, {outputsTotal / Mb:0.0} MB of outputs passed through (component: OutputGauge)");
        output.WriteLine($"component  block outputs held at once, peak: {outputsPeakCount} arrays, {outputsPeak / Mb:0.0} MB (OutputGauge, render done until commit done)");
        output.WriteLine($"component  input cache (InputBlobs), peak {inputPeak / Mb:0.0} MB, kept after the build {inputHeld / Mb:0.0} MB "
            + "(budget 512 MB, never cleared by a build); a blob over the budget is not counted");
        output.WriteLine($"process    managed heap: before {heapBefore / Mb:0.0} MB, peak sampled every 15 ms {peakHeap / Mb:0.0} MB (GC.GetTotalMemory(false), includes garbage not yet collected), "
            + $"retained after a forced full GC {retained / Mb:0.0} MB, heap size at that GC {afterFull.HeapSizeBytes / Mb:0.0} MB");
        output.WriteLine($"process    LOH: before {lohBefore / Mb:0.0} MB, after the forced full GC {lohAfter / Mb:0.0} MB; gen2 collections during the build {gen2}; GC pause total {pauseMs} ms");
        output.WriteLine($"process    working set: before {wsBefore / Mb:0.0} MB, peak {peakWs / Mb:0.0} MB (growth {(peakWs - wsBefore) / Mb:0.0} MB); "
            + $"private bytes: before {privBefore / Mb:0.0} MB, peak {peakPrivate / Mb:0.0} MB");
        output.WriteLine($"estimated  not explained by the managed heap = working set peak - managed heap peak = {(peakWs - peakHeap) / Mb:0.0} MB "
            + "(runtime, code, native audio and SQLite memory, fragmentation, heap memory the GC keeps committed after use); "
            + $"growth only: {((peakWs - wsBefore) - (peakHeap - heapBefore)) / Mb:0.0} MB");
        if (BenchLedger.Enabled)
        {
            const double Mib = 1048576.0;
            BenchLedger.Record rec = NewRecord("R1-build-memory", "cold", new JsonObject { ["bars"] = Bars, ["voices"] = Voices, ["parallelism"] = parallelism });
            rec.Value("mem.build.outputs.peak", "MiB", outputsPeak / Mib, "component").Value("mem.build.outputs.count", "count", outputsPeakCount, "component")
                .Value("mem.inputCache", "MiB", inputPeak / Mib, "component").Value("mem.inputCache.end", "MiB", inputHeld / Mib, "component")
                .Value("heap.managed", "MiB", peakHeap / Mib, "process").Value("mem.retained.afterBuild", "MiB", retained / Mib, "process")
                .Value("heap.loh", "MiB", lohAfter / Mib, "process").Value("mem.peak", "MB", peakWs / 1e6, "process")
                .Value("mem.private.peak", "MB", peakPrivate / 1e6, "process").Value("mem.unaccounted", "MB", (peakWs - peakHeap) / 1e6, "estimated");
            BenchLedger.Append(rec);
        }

        Assert.True(outputsPeakCount >= 1 && outputsPeak > 0);
        if (Isolated) Assert.Equal(0, OutputGauge.CurrentBytes);   // everything that was held has been released
        if (Isolated) Assert.Equal(0, OutputGauge.CurrentCount);
        if (Isolated && parallelism == 1) Assert.True(outputsPeakCount <= 4, "with one block at a time only the outputs of one block (and its roles) are held");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_input_cache_keeps_a_closed_projects_bytes_until_the_project_is_dropped()
    {
        const double Mb = 1048576.0;
        BuildEngine.SharedInputs.Clear();
        EngineRig first = await EngineRig.CreateAsync();
        BuildReport report = await first.Engine.BuildAsync(EngineRig.Parse(Song(16)));
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        long whileOpen = BuildEngine.SharedInputs.HeldBytes;
        string rootA = first.ProjectRoot;
        first.Dispose();   // the folder is gone; closing a server project tells the cache in ProjectSession.DisposeAsync (BuildEngine.DropProjectInputs)
        long afterClose = BuildEngine.SharedInputs.HeldBytes;
        long dropped = BuildEngine.DropProjectInputs(rootA);
        long afterDrop = BuildEngine.SharedInputs.HeldBytes;
        using EngineRig second = await EngineRig.CreateAsync();
        BuildReport next = await second.Engine.BuildAsync(EngineRig.Parse(Song(16, distinct: false)));
        Assert.DoesNotContain(next.Blocks, b => b.Status == "failed");
        long afterSwitch = BuildEngine.SharedInputs.HeldBytes;
        output.WriteLine($"input cache: project A open {whileOpen / Mb:0.0} MB; A closed {afterClose / Mb:0.0} MB; A dropped {afterDrop / Mb:0.0} MB "
            + $"({dropped / Mb:0.0} MB let go); after project B built {afterSwitch / Mb:0.0} MB (budget 512 MB; without the drop A's bytes stay under keys no open project uses)");
        Assert.True(afterSwitch <= 512L * 1024 * 1024, "the budget holds");
        Assert.True(afterDrop <= afterClose, "a drop never adds");
        if (Isolated)
        {
            Assert.Equal(whileOpen, afterClose);   // closing the folder alone does not trim
            Assert.Equal(whileOpen, dropped);
            Assert.Equal(0, afterDrop);
            Assert.True(afterSwitch > 0 && afterSwitch < whileOpen + afterSwitch, "only B's bytes are there");
        }
    }

    /// <summary>
    /// How the peak memory of a Build grows with the song's length and the parallelism, on the 20-chain song of the Pulse planner tests (5 instruments, 8 effect chains
    /// with delay, reverb, reverse, eq, chorus, compressor, flanger, filter, phaser and limiter, a mixer of 20 lanes). Opt in with
    /// <c>AMPLE_RESOURCE_SCALING=bars:parallelism[:scratchPoolBudgetMB]</c> and run one configuration per <c>dotnet test</c> process (a peak is only clean in a fresh process).
    /// </summary>
    [Fact]
    public async Task Peak_memory_of_a_build_of_the_twenty_chain_song_by_bars_and_parallelism()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_RESOURCE_SCALING") is not { Length: > 0 } config) return;
        string[] parts = config.Split(':');
        int bars = int.Parse(parts[0], CultureInfo.InvariantCulture), parallelism = int.Parse(parts[1], CultureInfo.InvariantCulture);
        if (parts.Length > 2) ScratchPool.BudgetBytes = long.Parse(parts[2], CultureInfo.InvariantCulture) * 1048576;
        const double Mb = 1048576.0;
        string[] instruments = ["synth", "bass", "piano", "synth", "bass"];
        string[][] effects =
        [
            ["delay", "reverb"], ["reverse", "eq"], ["chorus", "delay", "reverse"], ["compressor", "reverb"], ["flanger", "filter"],
            ["phaser", "delay"], ["reverse", "reverb"], ["eq", "compressor", "limiter"],
        ];
        System.Text.StringBuilder song = new("composition \"plan\" { ample 1  tempo 120  master-seed 7 }\n");
        song.Append(CultureInfo.InvariantCulture, $"midi-clip chords at 1 for {bars} {{\n  chords Am F C G\n}}\n");
        song.Append(CultureInfo.InvariantCulture, $"midi-clip line at 1 for {bars} {{\n  chords Dm G C Am\n}}\n");
        List<string> ends = [];
        for (int c = 0; c < 20; c++)
        {
            string last = $"i{c}";
            song.Append(CultureInfo.InvariantCulture, $"{instruments[c % instruments.Length]} {last} at 1 for {bars} {{\n  from {(c % 2 == 0 ? "chords" : "line")}.notes -> notes\n}}\n");
            string[] chain = effects[c % effects.Length];
            for (int k = 0; k < chain.Length; k++)
            {
                string name = $"c{c}e{k}";
                song.Append(CultureInfo.InvariantCulture, $"{chain[k]} {name} {{\n  from {last}.audio -> audio\n}}\n");
                last = name;
            }

            ends.Add(last);
        }

        song.Append("mixer mix {\n");
        for (int c = 0; c < 20; c++) song.Append(CultureInfo.InvariantCulture, $"  from {ends[c]}.audio -> audio{c + 1}\n");
        song.Append("}\nmaster master bake {\n  from mix.audio -> audio\n}\n");

        using EngineRig r = await EngineRig.CreateAsync();
        BuildEngine.SharedInputs.Clear();
        ScratchPool.Clear();
        GC.Collect();
        long heapBefore = GC.GetTotalMemory(true);
        long wsBefore, privBefore;
        using (Process p = Process.GetCurrentProcess())
        {
            wsBefore = p.WorkingSet64;
            privBefore = p.PrivateMemorySize64;
        }

        OutputGauge.Reset();
        BuildEngine.SharedInputs.ResetPeak();
        long peakWs = wsBefore, peakPrivate = privBefore, peakHeap = heapBefore;
        bool sampling = true;
        Thread sampler = new(() =>
        {
            using Process me = Process.GetCurrentProcess();
            while (Volatile.Read(ref sampling))
            {
                me.Refresh();
                peakWs = Math.Max(peakWs, me.WorkingSet64);
                peakPrivate = Math.Max(peakPrivate, me.PrivateMemorySize64);
                peakHeap = Math.Max(peakHeap, GC.GetTotalMemory(false));
                Thread.Sleep(15);
            }
        })
        { IsBackground = true };
        sampler.Start();
        Stopwatch clock = Stopwatch.StartNew();
        BuildReport report;
        string failure = "none";
        try
        {
            report = await r.Engine.BuildAsync(EngineRig.Parse(song.ToString()), new BuildOptions(Parallelism: parallelism));
            failure = string.Join(",", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ":" + b.Message?[..Math.Min(60, b.Message.Length)]).Take(3));
            if (failure.Length == 0) failure = "none";
        }
        finally
        {
            Volatile.Write(ref sampling, false);
            sampler.Join();
        }

        int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
        TimeSpan pause = GC.GetTotalPauseDuration();
        (long hits, long misses, long missBytes) = ScratchPool.Counters;
        long poolRetained = ScratchPool.RetainedBytes;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GCMemoryInfo after = GC.GetGCMemoryInfo();
        output.WriteLine(
            $"SCALING bars={bars} par={(parallelism == 0 ? BuildParallelism.Cores : parallelism)} seconds={clock.Elapsed.TotalSeconds:0.0} failed={failure} "
            + $"wsPeakMB={peakWs / Mb:0} wsGrowthMB={(peakWs - wsBefore) / Mb:0} privPeakMB={peakPrivate / Mb:0} heapPeakMB={peakHeap / Mb:0} "
            + $"outputsPeakMB={OutputGauge.PeakBytes / Mb:0} outputsPeakCount={OutputGauge.PeakCount} inputCachePeakMB={BuildEngine.SharedInputs.PeakHeldBytes / Mb:0} "
            + $"scratchMissMB={missBytes / Mb:0} scratchRentsMissed={misses} scratchHits={hits} scratchRetainedMB={poolRetained / Mb:0} scratchBudgetMB={ScratchPool.BudgetBytes / Mb:0} "
            + $"lohAfterMB={after.GenerationInfo[3].SizeAfterBytes / Mb:0} heapAfterFullGcMB={GC.GetTotalMemory(true) / Mb:0} "
            + $"gen0={gc0} gen1={gc1} gen2={gc2} gcPauseMs={pause.TotalMilliseconds:0}");
    }

    /// <summary>A renderer that runs out of memory, as a block that needs more than the machine has does.</summary>
#pragma warning disable CA2201
    private sealed class OutOfMemoryRenderer(IBlockRenderer inner) : IBlockRenderer
    {
        public string BlockType => inner.BlockType;

        public string Id => inner.Id;

        public string Version => inner.Version;

        public string Determinism => inner.Determinism;

        public string ToolprintJson => inner.ToolprintJson;

        // CA2201 is about code that throws it by mistake; this is the injected failure
        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken) => throw new OutOfMemoryException();
    }

#pragma warning restore CA2201

    [Fact]
    public async Task A_block_that_runs_out_of_memory_fails_with_a_message_that_says_what_the_runtime_has()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        IBlockRenderer reverb = new OutOfMemoryRenderer(BuiltInRenderers.All.Concat(AudioEffects.All).First(x => x.BlockType == "reverb"));

        BuildReport report = await r.Engine.BuildAsync(EngineRig.Parse(Song(4, voices: 2)), new BuildOptions(Parallelism: 2, ExtraRenderers: [reverb]));

        BlockResult failed = report.Blocks.First(b => b.Block == "wet1");
        Assert.Equal("failed", failed.Status);
        string text = failed.Message!;
        Assert.StartsWith("AMP5608: ", text, StringComparison.Ordinal);
        Assert.Contains("'wet1' (reverb)", text, StringComparison.Ordinal);
        Assert.Contains("a song of 4 bars", text, StringComparison.Ordinal);
        Assert.Contains("2 block(s) rendering at the same time", text, StringComparison.Ordinal);
        Assert.Contains(" MB available to this process", text, StringComparison.Ordinal);
        Assert.Contains("a managed heap of ", text, StringComparison.Ordinal);
        Assert.Contains("Lower the build parallelism", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception of type", text, StringComparison.Ordinal);
        Assert.Equal("failed", Assert.Single(r.Bank.ListAttempts("failed"), a => a.Reason == text).Outcome);   // the attempt keeps the same words
        Assert.Equal("failed", report.Blocks.First(b => b.Block == "wet2").Status);
        Assert.DoesNotContain(report.Blocks, b => b.Message is { } m && m.Contains("Exception of type", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_build_that_is_cancelled_in_the_middle_leaves_no_temporary_files()
    {
        using EngineRig r = await EngineRig.CreateAsync();
        using CancellationTokenSource cancel = new();
        int finished = 0;
        BuildOptions options = new(Parallelism: 2, Progress: (_, status) =>
        {
            if (status == "rendered" && Interlocked.Increment(ref finished) == 5) cancel.Cancel();
        });
        BuildReport report;
        try
        {
            report = await r.Engine.BuildAsync(EngineRig.Parse(Song(32)), options, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            output.WriteLine("the build threw OperationCanceledException");
            report = new BuildReport([], null, 0, 0);
        }

        foreach (BlockResult b in report.Blocks.Where(b => b.Status != "rendered")) output.WriteLine($"  block {b.Block}: {b.Status} - {b.Message}");
        foreach (Ample.Storage.Takes.AttemptRecord a in r.Bank.ListAttempts().Where(a => a.Outcome != "completed")) output.WriteLine($"  attempt {a.Outcome}: {a.Reason}");
        string tmp = Path.Combine(r.ProjectRoot, ".ample", "tmp");
        string[] leftovers = Directory.GetFiles(tmp, "*", SearchOption.AllDirectories);
        string[] everywhere = Directory.GetFiles(r.ProjectRoot, "*" + Ample.Audio.IO.AtomicFile.TempSuffix, SearchOption.AllDirectories);
        IReadOnlyList<Ample.Storage.Takes.Orphan> orphans = r.Bank.FindOrphans();
        Stored kept = Snapshot(r);
        output.WriteLine($"cancelled after {finished} rendered blocks: statuses {string.Join(", ", report.Blocks.GroupBy(b => b.Status).Select(g => g.Key + "=" + g.Count()))}; "
            + $"takes kept {kept.Takes.Count}, blobs {kept.Data.Count}; files left in .ample/tmp {leftovers.Length}, *.ample-tmp anywhere {everywhere.Length}; "
            + $"orphan blobs (data without a take) {orphans.Count} ({orphans.Sum(o => r.Bank.SizeOfData(o.DataId)) / 1048576.0:0.0} MB logical), attempts: "
            + string.Join(", ", r.Bank.ListAttempts().GroupBy(a => a.Outcome).Select(g => g.Key + "=" + g.Count())));
        if (BenchLedger.Enabled)
        {
            BenchLedger.Record rec = NewRecord("R1-build-cancel", "cold", new JsonObject { ["bars"] = 32, ["voices"] = Voices, ["parallelism"] = 2, ["cancelAfterRenderedBlocks"] = 5 });
            rec.Value("tmp.leftover.files", "count", leftovers.Length + everywhere.Length, "component")
                .Value("tmp.leftover.bytes", "MB", leftovers.Sum(f => new FileInfo(f).Length) / 1e6, "component")
                .Value("reclaimable.bytes", "MB", orphans.Sum(o => r.Bank.SizeOfData(o.DataId)) / 1e6, "component");
            BenchLedger.Append(rec);
        }

        Assert.Empty(leftovers);
        Assert.Empty(everywhere);
        if (Isolated) Assert.Equal(0, OutputGauge.CurrentBytes);
    }
}
