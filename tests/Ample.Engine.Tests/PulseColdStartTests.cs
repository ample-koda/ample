using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The very first time a song is ever played in Pulse: an empty take bank, no checkpoint store, a new process, and the clock starts when the song is opened. Only the notes
/// and curves are built, then play (or a jump) is asked at once and a device thread pulls 512 frames in real time. Runs only with AMPLE_CS_SONG; AMPLE_CS_BANK is an empty
/// folder, AMPLE_CS_PLAN the places in seconds separated by commas (each next one after 10 s of heard audio), AMPLE_CS_OUT the wav (silence while waiting, from the open),
/// AMPLE_CS_REF the bank of a full Build to check the sound against afterwards.
/// </summary>
public sealed class PulseColdStartTests(ITestOutputHelper output)
{
    private const int Rate = 44100, Buffer = 512, GiveUpSeconds = 90;
    private static readonly int HeardSeconds = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_CS_HEARD"), out int s) ? s : 10;

    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    [Fact]
    public async Task First_ever_play()
    {
        if (Env("AMPLE_CS_SONG") is not { } song) return;
        string projectRoot = Path.GetDirectoryName(Path.GetFullPath(song))!;
        string bankRoot = Path.GetFullPath(Env("AMPLE_CS_BANK")!);
        Assert.False(Directory.Exists(bankRoot) && Directory.EnumerateFileSystemEntries(bankRoot).Any(), "the bank folder must be empty");
        double[] places = [.. Env("AMPLE_CS_PLAN")!.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture))];
        Stopwatch open = Stopwatch.StartNew();
        object fileGate = new();
        void Say(string row)
        {
            output.WriteLine(row);
            if (Env("AMPLE_CS_LOG") is not { } file) return;
            lock (fileGate) File.AppendAllText(file, open.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " | " + row + Environment.NewLine);
        }

        void Step(string name) => Say(string.Create(CultureInfo.InvariantCulture, $"STEP {name}: done {open.Elapsed.TotalSeconds:0.00} s after open"));

        PhysicalFileSystem fs = new();
        SystemClock clock = new();
        Guid id;
        using (OpenProject created = await ProjectStore.CreateAsync(fs, clock, new GuidV7Generator(), bankRoot, "cold")) id = created.Manifest.Id;
        Takebank bank = Takebank.Open(fs, clock, bankRoot);
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(projectRoot, clock);
        AmpleDocument doc = modules.ParseExpanded(await File.ReadAllTextAsync(song), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Step("read the song");

        string[] wanted = [.. doc.Blocks.SelectMany(b => b.Froms).Where(f => f.Input == "notes" && !f.Disabled).Select(f => f.Block)
            .Concat(doc.Blocks.Where(b => b.Type == "curve").Select(b => b.Name))
            .Distinct(StringComparer.Ordinal).Where(n => doc.Blocks.Any(x => x.Name == n && !x.Skipped))];
        BuildEngine engine = new(bank, EngineRig.Spec, id, projectRoot);
        BuildReport made = await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = wanted });
        Assert.DoesNotContain(made.Blocks, b => b.Status is "failed" or "skipped" or "cancelled");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal), controls = new(StringComparer.Ordinal);
        foreach (BlockResult b in made.Blocks.Where(b => b.TakeId is not null))
        {
            TakeRecord take = bank.GetTake(b.TakeId!);
            if (take.Data.FirstOrDefault(d => d.Role == "notes") is { } n) notes[b.Block] = ReadAll(bank, n.DataId);
            if (doc.Blocks.Any(x => x.Name == b.Block && x.Type == "curve"))
                foreach (TakeDataRef level in take.Data.Where(d => d.Role == "level")) controls["~" + b.Block + ".level"] = ReadAll(bank, level.DataId);
        }

        int bars = engine.SongBars(doc), bar = BuildEngine.Clock(doc).SamplesPerBar;
        Step("notes and curves");
        Planner first = new(EngineRig.Spec, doc, notes, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = projectRoot };
        // AMPLE_CS_LAZYFOLLOW=1: the follows are not waited for; they are measured in the background and a quick start estimates them meanwhile
        bool lazy = Env("AMPLE_CS_LAZYFOLLOW") == "1";
        if (!lazy)
        {
            foreach ((string key, byte[] value) in first.FollowControls()) controls[key] = value;
        }

        Step("follow controls");

        // as the listening run wires it: the scheduler, the jobs that feed the input, the background checkpoint walk
        string master = doc.Blocks.Single(b => b.Type == "master").Name;
        SegmentStore store = new(2L << 30, bar, maxSegmentBars: 1);
        Planner planner = new(EngineRig.Spec, doc, notes, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger())
        {
            ProjectRoot = projectRoot,
            Controls = controls,
            MeasureMissingFollows = lazy,
        };
        long length = planner.Length(master);
        Step("planner and length");
        if (Env("AMPLE_CS_PREPARE") == "1") Step($"{planner.PrepareInstruments()} SoundFont instruments prepared");
        if (lazy && Env("AMPLE_CS_CHEAPFIRST") == "1")
        {
            planner.MeasureFollows(cheapOnly: true, CancellationToken.None);
            Step("cheap follows measured");
        }

        using SegmentScheduler scheduler = new(2);
        using SegmentJobs jobs = new(scheduler, store, planner, (block, from, to, obsolete) => planner.SegKey(block, from, to, obsolete));
        SegmentInput input = new(store, (from, to, obsolete) => jobs.KeyOf(master, from, to, obsolete), length, windowBars: 4);
        // AMPLE_CS_ADAPTIVE=N: the quick start of the jobs themselves (N bars lead); its log lines are printed
        if (Env("AMPLE_CS_ADAPTIVE") is { } preRoll)
        {
            jobs.AdaptiveLog = line =>
            {
                if (Env("AMPLE_CS_ALL") == "1" || line.StartsWith("Pulse", StringComparison.OrdinalIgnoreCase)) Say($"LOG {open.Elapsed.TotalSeconds:0.0} s: {line}");
            };
            jobs.AdaptiveLive = new AdaptiveLiveOptions
            {
                PreRollBars = int.Parse(preRoll, CultureInfo.InvariantCulture),
                Parallelism = 8,
                TailBars = int.Parse(Env("AMPLE_CS_TAIL") ?? "4", CultureInfo.InvariantCulture)
            };
        }

        Step("jobs made, quick start set");
        using IDisposable attachment = jobs.Attach(master, input, [master], SegmentClass.Interactive, 0);
        Step("attached");
        // starting the walk asks every instrument what it is, which takes seconds on a big song: play does not wait for it
        using CancellationTokenSource closing = new();
        Task<SegmentWalk> walking = Task.Run(() =>
        {
            if (lazy) planner.MeasureFollows(closing.Token);
            return jobs.StartCheckpointWalk();
        });
        // AMPLE_CS_QUICK=N is a prototype, not the planner's own path: no keys, no ledger, no store; every bar is made with the effects started N bars before the place
        // that was asked (and kept running from there on), one thread ahead of the device by up to four bars
        Quick? quick = null;
        if (Env("AMPLE_CS_QUICK") is { } back)
        {
            Planner near = new(EngineRig.Spec, doc, notes, bars, long.Parse(back, CultureInfo.InvariantCulture) * bar, Start.Reconstruct) { ProjectRoot = projectRoot, Controls = controls };
            quick = new Quick(near, master, bar, length);
        }

        if (lazy && Env("AMPLE_CS_WAITFOLLOWS") == "1") await walking;
        Step("player ready (play pressed now)");

        List<short> wavL = [.. new short[(int)(open.Elapsed.TotalSeconds * Rate)]], wavR = [.. wavL];   // silence for the time before play
        List<(long Frame, short[] L, short[] R)> heard = [];
        short[] l = new short[Buffer], r = new short[Buffer];
        foreach (double place in places)
        {
            long frame = Math.Min((long)(place * Rate), length - ((long)Rate * HeardSeconds));
            double asked = open.Elapsed.TotalSeconds, firstAfter = -1;
            long delivered = 0, silent = 0;
            bool starved = false;
            if (quick is null) input.Seek(frame);
            else quick.Seek(frame);
            (TimeSpan cpu0, int bars0, int warm0, int gc0) = (Process.GetCurrentProcess().TotalProcessorTime, planner.AdvancedBars.Count, planner.WarmTasks, GC.CollectionCount(2));
            (TimeSpan alloc0, long mem0) = (GC.GetTotalPauseDuration(), GC.GetTotalAllocatedBytes());
            long t0 = Stopwatch.GetTimestamp();
            for (long k = 0; delivered < (long)Rate * HeardSeconds; k++)
            {
                long due = t0 + (k * Buffer * Stopwatch.Frequency / Rate);
                while (due - Stopwatch.GetTimestamp() > Stopwatch.Frequency / 500) Thread.Sleep(1);
                while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                int n = quick is null ? input.Pull(l, r) : quick.Pull(l, r);
                if (k % 860 == 859) Say($"LOG pulling: {delivered / Rate} s heard, input position {input.Position / Rate} s, "
                    + $"approximate written {input.ApproximateWritten / Rate} s, played {input.ApproximatePlayed / Rate} s, checked {jobs.Checked}");
                if (n > 0)
                {
                    if (firstAfter < 0)
                    {
                        firstAfter = open.Elapsed.TotalSeconds - asked;
                        output.WriteLine($"WORK until sound: cpu {(Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds:0.0} core-s over {firstAfter:0.0} s, "
                            + $"state bars rendered {planner.AdvancedBars.Count - bars0}, warm tasks {planner.WarmTasks - warm0}, gen2 GCs {GC.CollectionCount(2) - gc0}, "
                            + $"GC pause {(GC.GetTotalPauseDuration() - alloc0).TotalSeconds:0.00} s, "
                            + $"allocated {(GC.GetTotalAllocatedBytes() - mem0) >> 20} MB; "
                            + $"instruments {planner.InstrumentTime.TotalSeconds:0.0} s for {planner.InstrumentFrames / 44100} s of audio, "
                            + $"effects {planner.EffectTime.TotalSeconds:0.0} s for {planner.EffectFrames / 44100} s of audio");
                    }

                    heard.Add((frame + delivered, l[..n], r[..n]));
                    delivered += n;
                }

                for (int i = 0; i < Buffer; i++)
                {
                    wavL.Add(i < n ? l[i] : (short)0);
                    wavR.Add(i < n ? r[i] : (short)0);
                }

                if (firstAfter >= 0)
                {
                    silent += Buffer - n;
                    if (n < Buffer && !starved)
                    {
                        starved = true;
                        Say($"LOG starved after {delivered / (double)Rate:0.0} s of audio: input position {input.Position / (double)Rate:0.0} s, "
                            + $"approximate written {input.ApproximateWritten / (double)Rate:0.0} s, hand-overs {input.HandOvers}");
                    }
                    else if (n == Buffer && starved)
                    {
                        starved = false;
                        Say($"LOG fed again after {delivered / (double)Rate:0.0} s of audio, silent so far {silent / (double)Rate:0.0} s");
                    }
                }

                if (firstAfter < 0 && k * Buffer > (long)Rate * GiveUpSeconds) break;
            }

            Say(firstAfter < 0
                ? $"PLACE {place:0.0} s: asked {asked:0.00} s after open, NO SOUND within {GiveUpSeconds} s"
                : $"PLACE {place:0.0} s: asked {asked:0.00} s after open, sound {firstAfter:0.00} s after asking ({asked + firstAfter:0.00} s after open), "
                    + $"silence inside the next {HeardSeconds} s of audio: {silent / (double)Rate:0.00} s");
        }

        Say("STEP all places heard; closing");
        closing.Cancel();
        SegmentWalk? walk = walking.IsCompletedSuccessfully ? await walking : null;
        foreach ((string what, IDisposable part) in new (string, IDisposable)[] { ("walk", (IDisposable?)walk ?? closing), ("attachment", attachment), ("jobs", jobs), ("scheduler", scheduler) })
        {
            part.Dispose();
            Say($"STEP closed {what}: {open.Elapsed.TotalSeconds:0.0} s after open");
        }

        quick?.Dispose();
        if (Env("AMPLE_CS_OUT") is { } wav) WriteWav(wav, wavL, wavR);
        if (Env("AMPLE_CS_REF") is not { } reference) return;
        // test-pattern-ok: only on a measuring run that names AMPLE_CS_REF; the rest of the run then reads that listen cache on purpose
        Environment.SetEnvironmentVariable("AMPLE_PULSE_LISTEN_CACHE", reference);
        PulseSeekListenTests.Scenario full = await PulseSeekListenTests.BuildSongAsync(song, output);
        long differ = 0, total = 0;
        foreach ((long frame, short[] hl, short[] hr) in heard)
        {
            for (int i = 0; i < hl.Length; i++, total++)
            {
                if (hl[i] != full.Wanted[0][frame + i] || hr[i] != full.Wanted[1][frame + i]) differ++;
            }
        }

        // how far off, second by second: the difference against the sound itself
        foreach (var second in heard.SelectMany(h => Enumerable.Range(0, h.L.Length).Select(i => (At: h.Frame + i, Got: h.L[i]))).GroupBy(x => x.At / Rate).OrderBy(g => g.Key))
        {
            double off = 0, signal = 0;
            foreach ((long at, short got) in second)
            {
                double w = full.Wanted[0][at];
                off += (got - w) * (got - w);
                signal += w * w;
            }

            output.WriteLine($"OFF second {second.Key}: {(off == 0 ? "exact" : (10 * Math.Log10(signal / off)).ToString("0.0", CultureInfo.InvariantCulture) + " dB below the sound")}");
        }

        output.WriteLine($"CHECK: {differ} of {total} heard frames differ from Build");
        if (differ > 0 && quick is not null)
        {
            // say which block is off at the first wrong place, then fail: a quick start that is not the exact sound is a finding
            (long at, short[] hl, short[] _) = heard.First(h => !h.L.AsSpan().SequenceEqual(full.Wanted[0].AsSpan((int)h.Frame, h.L.Length)));
            Planner Make(long warm) => new(EngineRig.Spec, doc, notes, bars, warm, Start.Reconstruct) { ProjectRoot = projectRoot, Controls = controls };
            long from = at / bar * bar;
            foreach (var d in Planner.QuickDeviations(Make(long.Parse(Env("AMPLE_CS_QUICK")!, CultureInfo.InvariantCulture) * bar), Make(P.FromStart), master, from, from + bar))
                output.WriteLine(d.ToString());
        }

        if (Env("AMPLE_CS_ADAPTIVE") is null) Assert.Equal(0, differ);
        else Say($"LOG quick: approximate frames played {input.ApproximatePlayed}, hand-overs {input.HandOvers}, checked {jobs.Checked}, different {jobs.CheckedDifferent}");
    }

    private sealed class Quick(Planner planner, string master, int bar, long length) : IDisposable
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<short[][]> ready = new();
        private CancellationTokenSource stop = new();
        private Thread? maker;
        private short[][]? now;
        private int at;

        public void Seek(long frame)
        {
            Dispose();
            stop = new CancellationTokenSource();
            ready.Clear();
            (now, at) = (null, 0);
            CancellationToken token = stop.Token;
            maker = new Thread(() =>
            {
                for (long a = frame; a < length && !token.IsCancellationRequested;)
                {
                    if (ready.Count >= 4)
                    {
                        Thread.Sleep(5);
                        continue;
                    }

                    long b = Math.Min(length, a + bar);
                    ready.Enqueue(planner.Range(master, a, b));
                    a = b;
                }
            })
            { IsBackground = true };
            maker.Start();
        }

        public int Pull(short[] l, short[] r)
        {
            int n = 0;
            while (n < l.Length)
            {
                if (now is null || at >= now[0].Length)
                {
                    if (!ready.TryDequeue(out now)) break;
                    at = 0;
                }

                int take = Math.Min(l.Length - n, now[0].Length - at);
                Array.Copy(now[0], at, l, n, take);
                Array.Copy(now[1], at, r, n, take);
                n += take;
                at += take;
            }

            return n;
        }

        public void Dispose()
        {
            stop.Cancel();
            maker?.Join();
        }
    }

    private static void WriteWav(string path, List<short> l, List<short> r)
    {
        using BinaryWriter w = new(File.Create(path));
        int bytes = l.Count * 4;
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + bytes);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(Rate);
        w.Write(Rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(bytes);
        for (int i = 0; i < l.Count; i++)
        {
            w.Write(l[i]);
            w.Write(r[i]);
        }
    }

    private static byte[] ReadAll(Takebank bank, string dataId)
    {
        using Stream stream = bank.OpenData(dataId);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
