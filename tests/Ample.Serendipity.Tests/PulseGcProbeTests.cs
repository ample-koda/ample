using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// P0 of plan/pulse-live/PLAN.md: what the garbage collector does to a Pulse playback. A real song (AMPLE_GC_PROBE_SONG, copied first, the original is never read
/// again) is played as the Studio plays it in Pulse (empty cache, so the background builds run while it plays), paced at real time in buffers of 10 ms for
/// AMPLE_GC_PROBE_SECONDS (default 40). Reported for the paced stretch: collections per generation, the total pause the runtime counts, every pause of the managed
/// threads from the runtime's own events (from suspending them to restarting them: count, longest, total, how many over 1, 5, 10 and 40 ms), the bytes allocated per
/// second, how late each buffer started against its due time, and with AMPLE_GC_PROBE_ALLOC=1 the types the runtime samples most (one sample per about 100 KB; the
/// code that allocates is the code that makes the type).
/// AMPLE_GC_PROBE_EVENTS=0 leaves the runtime events off (only the runtime counters and the lateness are read).
/// AMPLE_GC_PROBE_LATENCY=sustained plays with GCLatencyMode.SustainedLowLatency. The test host is
/// not the Studio: for the Studio's own GC settings run with DOTNET_gcServer=1 DOTNET_GCHeapCount=4 DOTNET_GCConserveMemory=5 (see MEASUREMENTS.md).
/// AMPLE_GC_PROBE_OUT is the file the lines are appended to. Without AMPLE_GC_PROBE_SONG the test does nothing.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class PulseGcProbeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Buffer = 441;

    [Fact]
    public async Task A_paced_Pulse_run_of_a_real_song_with_the_GC_watched()
    {
        string? original = Environment.GetEnvironmentVariable("AMPLE_GC_PROBE_SONG");
        if (string.IsNullOrEmpty(original) || !File.Exists(original)) return;
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_GC_PROBE_SECONDS"), out int s) && s > 0 ? s : 40;
        bool alloc = Environment.GetEnvironmentVariable("AMPLE_GC_PROBE_ALLOC") == "1";
        string folder = Path.Combine(Path.GetTempPath(), "ample-gcprobe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var latencyWas = System.Runtime.GCSettings.LatencyMode;
        using GcEvents events = new(alloc);
        try
        {
            string copy = Path.Combine(folder, "song.amplet");
            File.Copy(original, copy);
            string song = File.ReadAllText(copy);
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Root());
            AmpleDocument parsed = session.Parse(song);
            int rate = FuseChainHost.ChainRate(parsed);
            string master = parsed.Blocks.First(b => b.Type == "master" && !b.Skipped).Name;
            FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, master, new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
            PulseProject pulse = new(session) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };
            pulse.Hold(true);
            List<Stream> opened = [];
            int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
            long[] pulled = [0];
            pulse.NextLine = () => ((Interlocked.Read(ref pulled[0]) + (rate / 2)) / spb * spb) + spb;
            Task prepared = pulse.Prepare(session.FirstSong, song, FuseChainHost.NotesOf(parsed));
            await Task.WhenAny(prepared, Task.Delay(FuseChainHost.PassWaitMs));
            (FuseChainVoice? first, _) = await FuseChainHost.FirstTreeAsync(pulse, session.FirstSong, song, parsed, plan, rate, opened, FuseChainHost.StartWaitMs);
            FuseChainVoice voice = first!;
            pulse.Hold(false);   // as the host: the background builds go on once the tree plays
            voice.Prime(0, 20000);
            Say($"GC-PROBE song: {parsed.Blocks.Count(b => !b.Skipped)} blocks, rate {rate}, {voice.AllMeters().Count} live blocks at the first sound, "
                + $"{pulse.Waiting} takes waiting for a background build");
            Say($"GC-PROBE runtime: server GC {System.Runtime.GCSettings.IsServerGC}, latency mode {latencyWas}, {Environment.ProcessorCount} logical cores, "
                + $"heap count env {Environment.GetEnvironmentVariable("DOTNET_GCHeapCount") ?? "unset"}, conserve env {Environment.GetEnvironmentVariable("DOTNET_GCConserveMemory") ?? "unset"}");
            if (Environment.GetEnvironmentVariable("AMPLE_GC_PROBE_LATENCY") == "sustained") System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            try
            {
                int[] got = new int[Buffer * 2];
                List<double> late = new(rate * seconds / Buffer);
                int[] gc0 = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
                long allocated0 = GC.GetTotalAllocatedBytes();
                TimeSpan paused0 = GC.GetTotalPauseDuration();
                events.Start();
                ThreadPriority priorityWas = Thread.CurrentThread.Priority;
                Thread.CurrentThread.Priority = ThreadPriority.Highest;
                long clock0 = Stopwatch.GetTimestamp();
                double tick = Stopwatch.Frequency * (double)Buffer / rate;
                for (int b = 0; b < rate * seconds / Buffer; b++)
                {
                    long due = clock0 + (long)(b * tick);
                    while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                    late.Add((Stopwatch.GetTimestamp() - due) * 1000.0 / Stopwatch.Frequency);
                    voice.Pull(got, Buffer);
                    Interlocked.Add(ref pulled[0], Buffer);
                }

                double wall = (Stopwatch.GetTimestamp() - clock0) / (double)Stopwatch.Frequency;
                Thread.CurrentThread.Priority = priorityWas;
                events.Stop();
                TimeSpan paused = GC.GetTotalPauseDuration() - paused0;
                double mb = (GC.GetTotalAllocatedBytes() - allocated0) / 1e6;
                Say($"GC-PROBE paced {wall:0.0} s ({late.Count} buffers of {Buffer * 1000.0 / rate:0.0} ms), background builds still waiting at the end: {pulse.Waiting}");
                Say($"GC-PROBE collections gen0 {GC.CollectionCount(0) - gc0[0]}, gen1 {GC.CollectionCount(1) - gc0[1]}, gen2 {GC.CollectionCount(2) - gc0[2]}; "
                    + $"runtime pause total {paused.TotalMilliseconds:0} ms ({paused.TotalMilliseconds / 10 / wall:0.00} % of the time); allocated {mb:0} MB = {mb / wall:0} MB/s");
                Say("GC-PROBE " + events.Describe(wall));
                late.Sort();
                string L(double p) => late[Math.Min(late.Count - 1, (int)(late.Count * p))].ToString("0.00", CultureInfo.InvariantCulture);
                Say($"GC-PROBE buffer start later than due (ms): p50 {L(0.5)}, p99 {L(0.99)}, p99.9 {L(0.999)}, worst {late[^1]:0.00}; buffers more than 5 ms late {late.Count(x => x > 5)}, "
                    + $"over 10 ms {late.Count(x => x > 10)}, over 40 ms {late.Count(x => x > 40)}");
                if (alloc) Say("GC-PROBE most sampled types: " + events.TopTypes(12));
            }
            finally
            {
                System.Runtime.GCSettings.LatencyMode = latencyWas;
                pulse.Cancel();
                voice.RetireAll();
                foreach (Stream st in opened) st.Dispose();
            }
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // a build that still ends writes its last temp file: the folder is in the temp folder
            }
        }
    }

    private void Say(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("AMPLE_GC_PROBE_OUT") is { Length: > 0 } path) File.AppendAllText(path, line + Environment.NewLine);
    }

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    // the runtime's own GC events: the pause of the managed threads is from the start of their suspension to their restart
    private sealed class GcEvents(bool allocationTicks) : EventListener
    {
        private readonly object gate = new();
        private readonly List<double> pauses = [];
        private readonly Dictionary<string, long> types = [];
        private long suspendedAt;
        private bool on;
        private EventSource? runtime;

        public void Start()
        {
            lock (gate)
            {
                pauses.Clear();
                types.Clear();
                on = true;
            }
        }

        public void Stop()
        {
            lock (gate) on = false;
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name != "Microsoft-Windows-DotNETRuntime" || Environment.GetEnvironmentVariable("AMPLE_GC_PROBE_EVENTS") == "0") return;
            runtime = source;
            EnableEvents(source, allocationTicks ? System.Diagnostics.Tracing.EventLevel.Verbose : System.Diagnostics.Tracing.EventLevel.Informational, (EventKeywords)0x1);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            lock (gate)
            {
                if (!on) return;
                switch (e.EventName)
                {
                    case "GCSuspendEEBegin_V1":
                        suspendedAt = e.TimeStamp.Ticks;
                        break;
                    case "GCRestartEEEnd_V1" when suspendedAt != 0:
                        pauses.Add((e.TimeStamp.Ticks - suspendedAt) / (double)TimeSpan.TicksPerMillisecond);
                        suspendedAt = 0;
                        break;
                    case "GCAllocationTick_V4":
                        if (e.PayloadNames?.IndexOf("TypeName") is int i and >= 0 && e.Payload?[i] is string name)
                        {
                            types[name] = types.GetValueOrDefault(name) + 1;
                        }

                        break;
                    default:
                        break;
                }
            }
        }

        public string Describe(double wall)
        {
            lock (gate)
            {
                if (pauses.Count == 0) return "pauses of the managed threads (events): none seen or events off";
                double[] sorted = [.. pauses.Order()];
                return $"pauses of the managed threads (events): {sorted.Length}, longest {sorted[^1]:0.0} ms, total {sorted.Sum():0} ms, median {sorted[sorted.Length / 2]:0.00} ms, "
                    + $"over 1 ms {sorted.Count(p => p > 1)}, over 5 ms {sorted.Count(p => p > 5)}, over 10 ms {sorted.Count(p => p > 10)}, over 40 ms {sorted.Count(p => p > 40)}, "
                    + $"{sorted.Length / wall:0.0} per second";
            }
        }

        public string TopTypes(int count)
        {
            lock (gate)
            {
                long total = types.Values.Sum();
                return $"{total} samples; " + string.Join("; ", types.OrderByDescending(t => t.Value).Take(count).Select(t => $"{t.Key} {100.0 * t.Value / Math.Max(1, total):0.0} %"));
            }
        }

        public override void Dispose()
        {
            if (runtime is not null) DisableEvents(runtime);
            base.Dispose();
        }
    }
}
