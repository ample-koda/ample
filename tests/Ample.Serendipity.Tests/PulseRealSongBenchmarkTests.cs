using System.Diagnostics;
using System.Globalization;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Pulse on a real, big song: the time from Play to the first sound with an empty cache and with a full one, how many blocks run live, play a take or
/// render in the background, the cost of the notes (W15), and the load while it plays. Set AMPLE_PULSE_SONG to the song's file; it is copied into a temp
/// folder first and the copy is read, never the original. Without the variable the test does nothing. Only numbers (and block types) are printed.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class PulseRealSongBenchmarkTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Buffer = 441;

    [Fact]
    public async Task A_real_song_plays_in_Pulse_from_an_empty_and_a_full_cache()
    {
        string? original = Environment.GetEnvironmentVariable("AMPLE_PULSE_SONG");
        if (string.IsNullOrEmpty(original) || !File.Exists(original)) return;
        if (int.TryParse(Environment.GetEnvironmentVariable("AMPLE_PULSE_PASS_WAIT"), out int passWait) && passWait >= 0) FuseChainHost.PassWaitMs = passWait;
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_BENCH_SECONDS"), out int s) && s > 0 ? s : 10;
        string folder = Path.Combine(Path.GetTempPath(), "ample-pulsebench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string copy = Path.Combine(folder, "song.amplet");
            File.Copy(original, copy);
            string song = File.ReadAllText(copy);
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Root());
            AmpleDocument parsed = session.Parse(song);
            int rate = FuseChainHost.ChainRate(parsed);
            string master = parsed.Blocks.First(b => b.Type == "master" && !b.Skipped).Name;
            Stopwatch planning = Stopwatch.StartNew();
            FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, master, new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
            Say($"PULSE-REAL {parsed.Blocks.Count(b => !b.Skipped)} blocks, planned in {planning.ElapsedMilliseconds} ms, rate {rate}");
            List<FusePlan> branches = [];
            void Gather(FusePlan p)
            {
                foreach (FusePlan sub in (p.Inputs?.Values ?? []).Concat(p.Keys?.Values ?? []))
                {
                    branches.Add(sub);
                    Gather(sub);
                }
            }

            Gather(plan);
            Say($"PULSE-REAL branches in the plan {branches.Count}, different {branches.Select(b => b.Signature()).Distinct().Count()}, "
                + $"different sources {branches.Select(b => b.Source).Distinct().Count()}");
            Dictionary<string, string> types = parsed.Blocks.GroupBy(b => b.Name).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);

            Timed timed = new(session);
            PulseProject cold = new(timed) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };
            await Play("empty cache", cold, timed, session, song, parsed, plan, rate, types, seconds);

            Stopwatch background = Stopwatch.StartNew();
            long bytes0 = GC.GetTotalAllocatedBytes(), gen20 = GC.CollectionCount(2);
            TimeSpan pause0 = GC.GetTotalPauseDuration();
            cold.Hold(false);
            while (cold.Waiting > 0 && background.Elapsed < TimeSpan.FromMinutes(10))
            {
                await Task.Delay(500);
                string building = types.GetValueOrDefault(cold.Building.Split('.')[0], "-");
                if (background.ElapsedMilliseconds % 10000 < 500) Say($"PULSE-REAL waiting {cold.Waiting}, building a {building}, failed {Kind(cold.LastError)}");
            }

            Say($"PULSE-REAL background builds done in {background.Elapsed.TotalSeconds:0.0} s, still waiting {cold.Waiting}; allocated "
                + $"{(GC.GetTotalAllocatedBytes() - bytes0) / 1e6 / background.Elapsed.TotalSeconds:0} MB/s, gen2 {GC.CollectionCount(2) - gen20}, "
                + $"GC pause {(GC.GetTotalPauseDuration() - pause0).TotalMilliseconds:0} ms");

            Timed warmTimed = new(session);
            PulseProject warm = new(warmTimed) { SilentRate = cold.SilentRate, SilentFrames = cold.SilentFrames };
            await Play("full cache", warm, warmTimed, session, song, parsed, plan, rate, types, seconds);
            warm.Cancel();   // a background build the warm run started (a block it found stale) stops before the folder goes
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // a build that still ends writes its last temp file: the folder is in the temp folder, nothing of the song is in it but the copy
            }
        }
    }

    [Fact]
    public async Task The_pass_of_a_real_song_stage_by_stage()
    {
        string? original = Environment.GetEnvironmentVariable("AMPLE_PULSE_SONG");
        if (string.IsNullOrEmpty(original) || !File.Exists(original)) return;
        string folder = Path.Combine(Path.GetTempPath(), "ample-pulsestage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string copy = Path.Combine(folder, "song.amplet");
            File.Copy(original, copy);
            string song = File.ReadAllText(copy);
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Root());
            Stopwatch w = Stopwatch.StartNew();
            AmpleDocument parsed = session.Parse(song);
            Say($"PULSE-STAGE parse {w.ElapsedMilliseconds} ms");
            IReadOnlyCollection<(string Block, string Output)> notes = FuseChainHost.NotesOf(parsed);
            string master = parsed.Blocks.First(b => b.Type == "master" && !b.Skipped).Name;
            foreach (string what in new[] { "cold", "warm" })
            {
                w.Restart();
                List<double> came = [];
                try
                {
                    PulsePass? pass = await session.PulsePassAsync(session.FirstSong, song, notes, (_, _) =>
                    {
                        lock (came) came.Add(w.Elapsed.TotalMilliseconds);
                    });
                    Say($"PULSE-STAGE {what} pass {w.ElapsedMilliseconds} ms, notes {pass?.Notes.Count}, handed on {came.Count}, first {came.DefaultIfEmpty(-1).Min():0} ms, "
                        + $"last {came.DefaultIfEmpty(-1).Max():0} ms");
                }
#pragma warning disable CA1031 // a benchmark prints what failed
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    Say($"PULSE-STAGE {what} pass FAILED after {w.ElapsedMilliseconds} ms: {ex.GetType().Name} {(ex as Ample.Core.Abstractions.AmpleException)?.DiagnosticCode}");
                }

                w.Restart();
                WaveSource? look = await session.CachedBlockAsync(session.FirstSong, song, master);
                Say($"PULSE-STAGE {what} one dry run (CachedBlockAsync of the master) {w.ElapsedMilliseconds} ms, found {look is not null}");
            }

            // the live instruments one by one (one thread) and all at once, from the notes of the pass
            PulsePass done = (await session.PulsePassAsync(session.FirstSong, song, notes))!;
            int rate = FuseChainHost.ChainRate(parsed);
            List<(string Type, BlockNode Block, byte[]? Notes)> instruments = [];
            foreach (BlockNode b in parsed.Blocks.Where(b => !b.Skipped && Ample.Audio.Streaming.StreamingInstruments.Types.Contains(b.Type)))
            {
                FromLine? from = b.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "notes");
                instruments.Add((b.Type, b, from is null ? null : done.Notes.GetValueOrDefault(from.Block + "." + from.Output)));
            }

            BlockNode probe = instruments[0].Block;
            w.Restart();
            int probeBars = Ample.Engine.Engine.BuildEngine.EffectiveBars(probe, parsed, session.ProjectRoot, session.Spec);
            double barsMs = w.Elapsed.TotalMilliseconds;
            w.Restart();
            _ = Ample.Engine.Engine.BuildEngine.ModuleMidiFor(session.ProjectRoot, parsed, probe, null, FusePlan.TimingOf(parsed, rate), probeBars);
            double midiMs = w.Elapsed.TotalMilliseconds;
            w.Restart();
            Ample.Audio.Streaming.StreamTiming probeTiming = FusePlan.TimingOf(parsed, rate);
            double timingMs = w.Elapsed.TotalMilliseconds;
            w.Restart();
            _ = Ample.Audio.Engine.ChannelMode.Of(probe, parsed);
            double modeMs = w.Elapsed.TotalMilliseconds;
            w.Restart();
            _ = Ample.Audio.Streaming.StreamingInstruments.Create(probe, session.Spec.Templates[probe.Type], instruments[0].Notes, probeTiming, probeBars, 1, session.ProjectRoot);
            Say($"PULSE-STAGE parts of one {probe.Type} ({probeBars} bars, notes {instruments[0].Notes?.Length} bytes): EffectiveBars {barsMs:0} ms, "
                + $"ModuleMidiFor {midiMs:0} ms, TimingOf {timingMs:0} ms, ChannelMode {modeMs:0} ms, the twin {w.ElapsedMilliseconds} ms");

            foreach (IGrouping<string, (string Type, BlockNode Block, byte[]? Notes)> kind in instruments.GroupBy(i => i.Type))
            {
                List<double> each = [];
                foreach ((_, BlockNode b, byte[]? n) in kind)
                {
                    w.Restart();
                    _ = Ample.Serendipity.Playback.FuseInstruments.Create(session.Spec, session.ProjectRoot, parsed, b, n, rate);
                    each.Add(w.Elapsed.TotalMilliseconds);
                }

                Say($"PULSE-STAGE instruments {kind.Key} x{each.Count}: first {each[0]:0} ms, then average {each.Skip(1).DefaultIfEmpty(0).Average():0} ms, "
                    + $"slowest {each.Max():0} ms, in all {each.Sum():0} ms");
            }

            w.Restart();
            await Task.WhenAll(instruments.Select(i => Task.Run(() => Ample.Serendipity.Playback.FuseInstruments.Create(session.Spec, session.ProjectRoot, parsed, i.Block, i.Notes, rate))));
            Say($"PULSE-STAGE instruments all at once on the pool: {w.ElapsedMilliseconds} ms");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private async Task Play(
        string what, PulseProject pulse, Timed timed, StudioSession session, string song, AmpleDocument parsed, FusePlan plan, int rate,
        Dictionary<string, string> types, int seconds)
    {
        pulse.Hold(true);
        List<Stream> opened = [];
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        long[] pulled = [0];   // the frames the paced loop pulled: a branch comes in on the first bar line half a second after them, as in the host
        pulse.NextLine = () => ((Interlocked.Read(ref pulled[0]) + (rate / 2)) / spb * spb) + spb;
        List<(double Ms, string Type)> came = [];
        Stopwatch made = Stopwatch.StartNew();
        pulse.CameIn += b =>
        {
            lock (came) came.Add((made.Elapsed.TotalMilliseconds, types.GetValueOrDefault(b, "?")));
        };
        // as the host: the one pass (notes, takes in the cache) may hold the start for a moment, then the tree is made with what is known
        Task prepared = pulse.Prepare(session.FirstSong, song, FuseChainHost.NotesOf(parsed));
        bool passInTime = await Task.WhenAny(prepared, Task.Delay(FuseChainHost.PassWaitMs)) == prepared;
        double passWaitMs = made.Elapsed.TotalMilliseconds;
        (FuseChainVoice? first, IReadOnlyList<string> lateBranches) = await FuseChainHost.FirstTreeAsync(
            pulse, session.FirstSong, song, parsed, plan, rate, opened, FuseChainHost.StartWaitMs);
        FuseChainVoice voice = first!;
        pulse.Hold(false);   // as the host: the background builds go on once the tree plays
        double makeMs = made.Elapsed.TotalMilliseconds;
        Say($"PULSE-REAL {what}: {lateBranches.Count} branches were not made in time and start silent");
        Say($"PULSE-REAL {what}: tree made, priming");
        bool full = voice.Prime(0, 20000);
        double firstMs = made.Elapsed.TotalMilliseconds;
        try
        {
            IReadOnlyDictionary<string, PulseTake> takes = pulse.States();
            string Kinds(PulseTake k) => string.Join(", ", takes.Where(t => t.Value == k).GroupBy(t => types.GetValueOrDefault(t.Key, "?"))
                .OrderByDescending(g => g.Count()).Select(g => $"{g.Key} x{g.Count()}"));
            Say($"PULSE-REAL {what}: pass waited {passWaitMs:0} ms (in time {passInTime}), tree made at {makeMs:0} ms, "
                + $"first sound (rings filled, {full}) after {firstMs:0} ms");
            Say($"PULSE-REAL {what}: {pulse.Late} branches wait to come in on their own");
            Say($"PULSE-REAL {what}: {voice.AllMeters().Count} live blocks ({plan.AllApproximate().Count()} approximations), "
                + $"{takes.Count(t => t.Value == PulseTake.Ready)} takes from the cache, {takes.Count(t => t.Value != PulseTake.Ready)} RENDER");
            Say($"PULSE-REAL {what}: RENDER by type: {Kinds(PulseTake.Rendering)}; takes by type: {Kinds(PulseTake.Ready)}");
            Say($"PULSE-REAL {what}: notes (W15) {timed.Notes} builds, {timed.NotesMs:0} ms in all, slowest {timed.SlowestNotesMs:0} ms; "
                + $"dry runs {timed.Looks}, {timed.LooksMs:0} ms in all; builds that render {timed.Builds}");

            // paced at real time: a buffer every 10 ms, the audio thread never waits; the process's CPU over the same time
            IReadOnlyList<FuseBranch> rings = voice.Branches();
            long Underruns()
            {
                long sum = 0;
                for (int i = 0; i < rings.Count; i++) sum += rings[i].Underruns;
                return sum;
            }

            int[] got = new int[Buffer * 2];
            List<double> shares = new(rate * seconds / Buffer);
            long late = 0, before = Underruns();
            TimeSpan cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            long allocated0 = GC.GetTotalAllocatedBytes(), gc20 = GC.CollectionCount(2);
            TimeSpan paused0 = GC.GetTotalPauseDuration();
            int dropouts = 0;   // Z116: buffers that came later than one buffer after they were due (what a device would drop)
            long clock0 = Stopwatch.GetTimestamp();
            double tick = Stopwatch.Frequency * (double)Buffer / rate;
            List<(double Ms, int Count)> live = [(made.Elapsed.TotalMilliseconds, voice.Instruments().Distinct().Count())];
            for (int b = 0; b < rate * seconds / Buffer; b++)
            {
                long due = clock0 + (long)(b * tick);
                while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                long u = Underruns(), start = Stopwatch.GetTimestamp();
                voice.Pull(got, Buffer);
                Interlocked.Add(ref pulled[0], Buffer);
                double share = (Stopwatch.GetTimestamp() - start) / tick;
                shares.Add(share);
                if (share > 1 || Underruns() > u) late++;
                if (Stopwatch.GetTimestamp() > due + (long)(2 * tick)) dropouts++;
                if (b % 50 == 0) live.Add((made.Elapsed.TotalMilliseconds, voice.Instruments().Distinct().Count()));   // twice a second, between pulls
            }

            double wall = (Stopwatch.GetTimestamp() - clock0) / (double)Stopwatch.Frequency;
            double cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds;
            Say($"PULSE-REAL {what}: GC while paced: {(GC.GetTotalAllocatedBytes() - allocated0) / 1e6 / seconds:0} MB/s allocated, gen2 "
                + $"{GC.CollectionCount(2) - gc20}, pause {(GC.GetTotalPauseDuration() - paused0).TotalMilliseconds:0} ms; dropouts {dropouts}");
            shares.Sort();
            string P(double x) => (x * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
            Say($"PULSE-REAL {what}: {seconds} s paced, audio thread average {P(shares.Average())}, p99 {P(shares[(int)(shares.Count * 0.99)])}, "
                + $"late buffers {late}, ring underruns {Underruns() - before}, rings {rings.Count}; process CPU {P(cpu / wall / Environment.ProcessorCount)} "
                + $"of {Environment.ProcessorCount} cores ({P(cpu / wall)} of one; the spin of this test's pacing thread included)");
            int most = live.Max(l => l.Count);
            string When(double share) => live.FirstOrDefault(l => l.Count >= Math.Max(1, (int)Math.Ceiling(most * share))).Ms is var t and > 0 ? $"{t:0}" : "-";
            Say($"PULSE-REAL {what}: live instruments at the first sound {live[0].Count}, at the end {most}; the first after {When(0)} ms, half after "
                + $"{When(0.5)} ms, 90 % after {When(0.9)} ms, all after {When(1)} ms");
            Say($"PULSE-REAL {what}: the one pass (notes of {FuseChainHost.NotesOf(parsed).Count} outputs, one dry run) took {timed.PassMs:0} ms, "
                + $"the first notes after {timed.FirstNotesMs:0} ms; branches made again {pulse.Retried}, came in with other channels than their "
                + $"stand-in {pulse.MonoChanged}; the pass is {prepared.Status} "
                + $"{prepared.Exception?.InnerException?.GetType().Name} {(prepared.Exception?.InnerException as Ample.Core.Abstractions.AmpleException)?.DiagnosticCode}"
                + $"; last error {Kind(pulse.LastError)}");
            (double Ms, string Type)[] arrived;
            lock (came) arrived = [.. came.OrderBy(c => c.Ms)];
            string firstInstrument = arrived.FirstOrDefault(a => a.Type is not ("reverse" or "delay-llama" or "convolution" or "mixer")).Ms is var ms and > 0
                ? $"{ms:0} ms" : "none";
            Say($"PULSE-REAL {what}: {arrived.Length} branches came in on their own while it played ({pulse.Late} still wait); first instrument after "
                + $"{firstInstrument}, the last after {(arrived.Length > 0 ? arrived[^1].Ms : 0):0} ms; by type: "
                + string.Join(", ", arrived.GroupBy(a => a.Type).Select(g => $"{g.Key} x{g.Count()} by {g.Max(x => x.Ms):0} ms")));
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream st in opened) st.Dispose();
        }
    }

    // every line also goes to AMPLE_PULSE_LOG at once (the test output is shown only when the test ends)
    private void Say(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("AMPLE_PULSE_LOG") is { Length: > 0 } log) File.AppendAllText(log, line + Environment.NewLine);
    }

    // only the kind of a failure (its exception type), never a name of the song
    private static string Kind(string? error) => error is null ? "none" : error.Split(": ").ElementAtOrDefault(1) ?? "?";

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    // the project with the time of its note builds and dry runs counted
    private sealed class Timed(IFuseProject inner) : IFuseProject
    {
        private readonly object gate = new();

        public int Notes { get; private set; }

        public double NotesMs { get; private set; }

        public double SlowestNotesMs { get; private set; }

        public int Looks { get; private set; }

        public double LooksMs { get; private set; }

        public int Builds { get; private set; }

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public Ample.Audio.Streaming.TwinMeasures? Measures => inner.Measures;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            lock (gate) Builds++;
            return inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);
        }

        public async Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default)
        {
            Stopwatch w = Stopwatch.StartNew();
            WaveSource? found = await inner.CachedBlockAsync(songPath, text, block, port, cancellationToken);
            lock (gate)
            {
                Looks++;
                LooksMs += w.Elapsed.TotalMilliseconds;
            }

            return found;
        }

        public async Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default)
        {
            Stopwatch w = Stopwatch.StartNew();
            (byte[]? Data, int Bars, string Message) got = await inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);
            lock (gate)
            {
                Notes++;
                NotesMs += w.Elapsed.TotalMilliseconds;
                SlowestNotesMs = Math.Max(SlowestNotesMs, w.Elapsed.TotalMilliseconds);
            }

            return got;
        }

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);

        public double PassMs { get; private set; }

        public async Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, CancellationToken cancellationToken = default)
        {
            Stopwatch w = Stopwatch.StartNew();
            PulsePass? pass = await inner.PulsePassAsync(songPath, text, notes, cancellationToken);
            PassMs = w.Elapsed.TotalMilliseconds;
            return pass;
        }

        public double FirstNotesMs { get; private set; } = -1;

        public async Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default)
        {
            Stopwatch w = Stopwatch.StartNew();
            PulsePass? pass = await inner.PulsePassAsync(
                songPath,
                text,
                notes,
                (key, data) =>
                {
                    lock (gate)
                    {
                        if (FirstNotesMs < 0) FirstNotesMs = w.Elapsed.TotalMilliseconds;
                    }

                    ready?.Invoke(key, data);
                },
                cancellationToken);
            PassMs = w.Elapsed.TotalMilliseconds;
            return pass;
        }
    }
}
