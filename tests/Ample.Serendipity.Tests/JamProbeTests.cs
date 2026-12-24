using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// AMPLE Metrics: the jam probe (pulse.mode jam, the live tree), the twin of metrics/runner/PulseProbe for the segment modes. Set AMPLE_JAM_PROBE_SONG to a song
/// file and AMPLE_JAM_PROBE_OUT to a file the result is appended to (one JSON line); without them the test does nothing. The song is copied into a temp folder.
/// It does what the Studio does on a start and a jump (FuseChainHost: a tree, then Prime at the place) with no device, and plays paced at real time with the
/// audio thread at the highest priority, as FuseRealSongBenchmarkTests does. Progress lines go to stderr as they happen; a measure that did not happen is null.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class JamProbeTests
{
    private const int Buffer = 480;

    [SongFileFact("AMPLE_JAM_PROBE_SONG")]
    [Trait("Category", "Benchmark")]
    public async Task The_live_tree_is_measured_for_metrics()
    {
        string original = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_SONG")!;
        string? outFile = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_OUT");
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_SECONDS"), out int s) && s > 0 ? s : 20;
        string folder = Path.Combine(Path.GetTempPath(), "ample-jamprobe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        // the commit and a machine label come from the caller (never a host name); the song is named by its folder (a workload id of metrics/catalog)
        Dictionary<string, object?> r = new()
        {
            ["kind"] = "ample-jam-probe",
            ["timestampUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["commit"] = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_COMMIT"),
            ["machine"] = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_MACHINE") ?? "windows",
            ["song"] = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(original))),
        };
        try
        {
            string copy = Path.Combine(folder, "song.amplet");
            File.Copy(original, copy);
            string song = File.ReadAllText(copy);
            // the app folder is the checkout, as `--app` says it on the command line (the test binaries have no docs/ next to them)
            global::Ample.Docs.SpecRoot.Override = global::Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder);
            Stopwatch opening = Stopwatch.StartNew();
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            AmpleDocument parsed = session.Parse(song);
            r["session_seconds"] = opening.Elapsed.TotalSeconds;
            string master = parsed.Blocks.First(b => b.Type == "master" && !b.Skipped).Name;
            FusePlan plan = FusePlan.For(parsed, session.Spec, master)!;
            Assert.NotNull(plan);
            int rate = FuseChainHost.ChainRate(parsed);
            r["rate"] = rate;
            await Measure(session, song, parsed, plan, rate, seconds, r);
            r["status"] = "passed";
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException)
        {
            r["status"] = "failed";
            r["failure"] = e.GetType().Name + ": " + e.Message;
            throw;
        }
        finally
        {
            global::Ample.Docs.SpecRoot.Override = null;
            string line = Json(r);
            Say(line);
            if (outFile is not null) File.AppendAllText(outFile, line + "\n");
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Say(string line)
    {
        Console.Error.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " jam: " + line);
        Console.Error.Flush();
    }

    private static async Task Measure(StudioSession session, string song, AmpleDocument parsed, FusePlan plan, int rate, int seconds, Dictionary<string, object?> r)
    {
        GC.Collect();
        long allocated0 = GC.GetTotalAllocatedBytes(true);
        TimeSpan pause0 = GC.GetTotalPauseDuration();
        int[] gen = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
        List<Stream> opened = [];
        Stopwatch watch = Stopwatch.StartNew();
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, session.FirstSong, song, parsed, plan, rate, 2, opened))!;
        r["tree_seconds"] = watch.Elapsed.TotalSeconds;
        r["live_blocks"] = voice.AllMeters().Count;
        Say($"tree made in {watch.Elapsed.TotalSeconds:0.000} s, {voice.AllMeters().Count} live blocks");
        try
        {
            // the start as the Studio makes it: warm the chain at the place and fill the rings (the start buffer); then the first buffer is heard
            Stopwatch prime = Stopwatch.StartNew();
            bool full = voice.Prime(0, 20000);
            r["start_seconds"] = prime.Elapsed.TotalSeconds;
            r["start_full"] = full ? 1 : 0;
            r["first_audio_seconds"] = watch.Elapsed.TotalSeconds;
            IReadOnlyList<FuseBranch> rings = voice.Branches();
            r["rings"] = rings.Count;
            r["ring_depth_ms"] = voice.AheadFrames * 1000.0 / rate;
            Say($"primed in {prime.Elapsed.TotalSeconds:0.000} s (full {full}), {rings.Count} rings");

            // paced at real time: a buffer every 10 ms at the highest priority, the audio thread never waits
            long Underruns()
            {
                long sum = 0;
                for (int i = 0; i < rings.Count; i++) sum += rings[i].Underruns;
                return sum;
            }

            int[] got = new int[Buffer * 2];
            List<double> shares = new(rate * seconds / Buffer);
            long missed = 0, silent = 0;
            double lowest = double.MaxValue;
            foreach (FuseBranch ring in rings) ring.ResetStats();
            ThreadPriority was = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
            long before = Underruns(), clock0 = Stopwatch.GetTimestamp();
            double tick = Stopwatch.Frequency * (double)Buffer / rate;
            int perSecond = rate / Buffer;
            for (int b = 0; b < rate * seconds / Buffer; b++)
            {
                long due = clock0 + (long)(b * tick);
                while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                long u = Underruns(), start = Stopwatch.GetTimestamp();
                int n = voice.Pull(got, Buffer);
                double share = (Stopwatch.GetTimestamp() - start) / tick;
                shares.Add(share);
                if (share > 1 || Underruns() > u) missed++;
                if (n <= 0) silent++;
                if ((b + 1) % perSecond == 0)
                {
                    foreach (FuseBranch ring in rings) lowest = Math.Min(lowest, ring.LowestFrames * 1000.0 / rate);
                    foreach (FuseBranch ring in rings) ring.ResetStats();
                }
            }

            Thread.CurrentThread.Priority = was;
            shares.Sort();
            r["play_seconds"] = seconds;
            r["audio_share_p50"] = At(shares, 0.50);
            r["audio_share_p99"] = At(shares, 0.99);
            r["audio_share_worst"] = shares[^1];
            r["missed_buffers"] = missed;
            r["empty_pulls"] = silent;
            r["ring_underruns"] = Underruns() - before;
            r["lowest_ring_ms"] = rings.Count == 0 || lowest == double.MaxValue ? null : lowest;
            Say($"played {seconds} s: p99 {At(shares, 0.99):P1} of a buffer, worst {shares[^1]:P1}, {missed} missed, {Underruns() - before} ring underruns, "
                + $"lowest ring {(lowest == double.MaxValue ? "-" : lowest.ToString("0", CultureInfo.InvariantCulture))} ms");

            // jumps as the Studio makes them in jam (FuseChainHost.SeekSeconds): the tree is made again at the place (from the cache), primed there, and the
            // old one retired; timed from the jump to the first buffer that may be heard. The unpaced render below runs on the last tree.
            List<double> jumps = [];
            int notFull = 0;
            foreach (double at in new[] { 0.5, 0.25, 0.75, 0.1 })
            {
                long frame = FrameOf(voice, at, rate);
                Stopwatch j = Stopwatch.StartNew();
                List<Stream> again = [];
                FuseChainVoice next = (await FuseChainHost.SubVoiceAsync(session, session.FirstSong, song, parsed, plan, rate, 2, again))!;
                if (!next.Prime(frame, 20000)) notFull++;
                jumps.Add(j.Elapsed.TotalSeconds);
                voice.RetireAll();
                foreach (Stream st in opened) st.Dispose();
                (voice, opened) = (next, again);
                Say($"jump to {at:0.00}: ready after {j.Elapsed.TotalSeconds:0.000} s");
            }

            jumps.Sort();
            r["jump_seconds"] = (jumps[1] + jumps[2]) / 2;
            r["jump_max_seconds"] = jumps[^1];
            r["jumps_not_full"] = notFull;

            // a knob while it plays, as the Studio turns one (FuseChainHost: FuseChainVoice.Turn off the audio thread): the mix of the first reverb that runs
            // live goes to 0. The same 3 s from the same place are played twice at real time, once untouched and once with the turn after 1 s; the
            // latency is the time from the turn to the first frame that differs from the untouched pass (the tree gives the same samples for the same place).
            KnobLatency(session, parsed, voice, rate, FrameOf(voice, 0.25, rate), r);

            // unpaced: the reader waits for the rings, so this is how fast all the cores make the tree's sound
            bool waiting = FuseWorkers.BeginWait();
            try
            {
                Stopwatch wall = Stopwatch.StartNew();
                int count = rate * Math.Min(seconds, 10) / Buffer;
                for (int b = 0; b < count; b++) voice.Pull(got, Buffer);
                r["render_realtime_share"] = wall.Elapsed.TotalSeconds / ((double)count * Buffer / rate);
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }
        }
        finally
        {
            Stopwatch closing = Stopwatch.StartNew();
            voice.RetireAll();
            foreach (Stream st in opened) st.Dispose();
            r["close_seconds"] = closing.Elapsed.TotalSeconds;
            r["allocated_bytes"] = GC.GetTotalAllocatedBytes(true) - allocated0;
            r["gc_pause_seconds"] = (GC.GetTotalPauseDuration() - pause0).TotalSeconds;
            r["gen0_collections"] = GC.CollectionCount(0) - gen[0];
            r["gen1_collections"] = GC.CollectionCount(1) - gen[1];
            r["gen2_collections"] = GC.CollectionCount(2) - gen[2];
            r["managed_heap_bytes"] = GC.GetGCMemoryInfo().HeapSizeBytes;
            using Process me = Process.GetCurrentProcess();
            r["peak_working_set_bytes"] = me.PeakWorkingSet64;
        }
    }

    private static void KnobLatency(StudioSession session, AmpleDocument parsed, FuseChainVoice voice, int rate, long place, Dictionary<string, object?> r)
    {
        int total = rate * 3, turnAt = rate;
        int[] Pass(Func<bool>? turn, out double turnSeconds, out long turnedFrame)
        {
            int[] got = new int[Buffer * 2], all = new int[total * 2];
            voice.Prime(place, 20000);
            Task<bool>? turning = null;
            turnSeconds = double.NaN;
            turnedFrame = -1;
            Stopwatch call = new();
            long clock0 = Stopwatch.GetTimestamp();
            double tick = Stopwatch.Frequency * (double)Buffer / rate;
            int at = 0;
            for (int b = 0; at < total && b < 4 * total / Buffer; b++)   // a tree that gives nothing ends the pass
            {
                long due = clock0 + (long)(b * tick);
                while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                if (turn is not null && turning is null && at >= turnAt)
                {
                    turnedFrame = at;
                    call.Start();
                    turning = Task.Run(() => { bool ok = turn(); call.Stop(); return ok; });
                }

                int n = Math.Min(voice.Pull(got, Buffer), total - at);
                Array.Copy(got, 0, all, at * 2, Math.Max(0, n) * 2);
                at += Math.Max(n, 0);
            }

            if (turning is not null)
            {
                r["knob_turned"] = turning.Result ? 1 : 0;
                turnSeconds = call.Elapsed.TotalSeconds;
            }

            return all;
        }

        BlockNode? reverb = null;
        foreach (BlockNode node in parsed.Blocks.Where(b => b.Type == "reverb"))
        {
            if (voice.Tree().Any(v => v.Makers.ContainsKey(node.Name))) { reverb = node; break; }
        }

        if (reverb is null)
        {
            Say("knob: no reverb runs live in this tree");
            return;
        }

        int version = AmpleVersions.Of(parsed);
        Func<string, string> dry = FuseParameters.Of(reverb, session.Spec, [("mix", "0")], version);
        int[] untouched = Pass(null, out _, out _);
        int[] turned = Pass(() => voice.Turn(reverb, dry, Ample.Audio.Engine.ChannelMode.Of(reverb, parsed)), out double callSeconds, out long turnFrame);
        long first = -1;
        for (long f = turnFrame < 0 ? 0 : turnFrame; f < total; f++)
        {
            if (turned[2 * f] != untouched[2 * f] || turned[(2 * f) + 1] != untouched[(2 * f) + 1]) { first = f; break; }
        }

        long before = 0;
        for (long f = 0; f < Math.Max(0, turnFrame); f++) if (turned[2 * f] != untouched[2 * f]) before++;
        r["knob_call_seconds"] = callSeconds;
        // the untouched pass is the reference only when the two passes agree before the turn; otherwise the measure is void (null), the count says why
        r["knob_heard_seconds"] = first < 0 || before > 0 ? null : (first - turnFrame) / (double)rate;
        r["knob_differs_before_turn"] = before;
        Say($"knob: {reverb.Type} mix 0, call {callSeconds * 1000:0.0} ms, heard after "
            + (first < 0 ? "never (in 2 s)" : $"{(first - turnFrame) * 1000.0 / rate:0.0} ms") + $", frames that differ before the turn {before}");
    }

    // a place as a share of the take the chain plays (its loop); a voice without one (it never ends) jumps within the first 60 s
    private static long FrameOf(FuseChainVoice voice, double share, int rate) => (long)(voice.LoopFrames > 0 ? voice.LoopFrames * share : rate * 60 * share);

    private static double At(List<double> sorted, double p) => sorted[Math.Min(sorted.Count - 1, Math.Max(0, (int)Math.Ceiling(p * sorted.Count) - 1))];

    private static string Json(Dictionary<string, object?> r)
    {
        StringBuilder sb = new("{");
        foreach ((string k, object? v) in r)
        {
            if (sb.Length > 1) sb.Append(',');
            sb.Append('"').Append(k).Append("\":");
            sb.Append(v switch
            {
                null => "null",
                string t => "\"" + t.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal) + "\"",
                double d => double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : "null",
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => "\"" + v + "\"",
            });
        }

        return sb.Append('}').ToString();
    }
}
