using System.Diagnostics;
using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// A measurement for a slow view: with AMPLE_STUDIO_TRACE_RENDER set to a file, every second it writes how often each measured part ran and how long it took (average and longest).
/// Off by default: then a note costs one check of a static field.
/// </summary>
public static class RenderTrace
{
    private static readonly string? File = Environment.GetEnvironmentVariable("AMPLE_STUDIO_TRACE_RENDER") is { Length: > 0 } f ? f : null;
    private static readonly Dictionary<string, (int Count, double Total, double Longest)> Parts = [];
    private static long windowStart = Stopwatch.GetTimestamp();

    /// <summary>Gets whether the measurement is on.</summary>
    public static bool On => File is not null;

    private static readonly Dictionary<System.Windows.Threading.DispatcherOperation, long> Running = [];
    private static readonly System.Reflection.FieldInfo? MethodField =
        typeof(System.Windows.Threading.DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>Times every operation of the UI thread by the method it runs (a measurement: it reads a private field of WPF and is only on when the measurement is on).</summary>
    /// <param name="dispatcher">The UI thread.</param>
    public static void WatchDispatcher(System.Windows.Threading.Dispatcher dispatcher)
    {
        if (File is null || dispatcher is null) return;
        dispatcher.Hooks.OperationStarted += (_, e) => Running[e.Operation] = Stopwatch.GetTimestamp();
        dispatcher.Hooks.OperationCompleted += (_, e) =>
        {
            if (!Running.Remove(e.Operation, out long start)) return;
            string name = NameOf(e.Operation);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (ms >= StallMs) Stall(ms, name);
            Note("op " + name, start);
        };
        // a heartbeat: a timer that should tick every 20 ms; a longer gap is a stall of the UI thread, whatever ran (also work outside an operation)
        long beat = Stopwatch.GetTimestamp();
        System.Windows.Threading.DispatcherTimer heart = new(System.Windows.Threading.DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(20) };
        heart.Tick += (_, _) =>
        {
            double gap = Stopwatch.GetElapsedTime(beat).TotalMilliseconds;
            beat = Stopwatch.GetTimestamp();
            if (gap >= StallMs + 20) heartbeatGaps++;
            longestGap = Math.Max(longestGap, gap);
            if (Stopwatch.GetElapsedTime(lastTreeCount).TotalSeconds >= 1)
            {
                lastTreeCount = Stopwatch.GetTimestamp();
                CountVisuals();
            }
        };
        heart.Start();
        gcAtStart = Gcs();
        uiBytesAtStart = GC.GetAllocatedBytesForCurrentThread();
        allBytesAtStart = GC.GetTotalAllocatedBytes();
    }

    private static long lastTreeCount = Stopwatch.GetTimestamp();

    // a measurement: once a second the size of the visual tree, the biggest subtrees that do not hide their weight in one child, and the most common element types
    private static void CountVisuals()
    {
        if (System.Windows.Application.Current?.MainWindow is not { } window) return;
        List<(int Size, string Name)> heavy = [];
        Dictionary<string, int> byType = new(StringComparer.Ordinal);
        int Walk(System.Windows.DependencyObject node, string path, int depth)
        {
            int size = 1;
            int biggest = 0;
            string type = node.GetType().Name;
            byType[type] = byType.GetValueOrDefault(type) + 1;
            string name = node is System.Windows.FrameworkElement { Name.Length: > 0 } fe ? type + "#" + fe.Name : type;
            string here = depth < 40 ? path + "/" + name : path;
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                int child = Walk(System.Windows.Media.VisualTreeHelper.GetChild(node, i), here, depth + 1);
                size += child;
                biggest = Math.Max(biggest, child);
            }

            if (size >= 500 && biggest < size * 0.8) heavy.Add((size, here.Length > 160 ? "..." + here[^157..] : here));
            return size;
        }

        int total = Walk(window, "", 0);
        string top = string.Join(" | ", heavy.OrderByDescending(h => h.Size).Take(6).Select(h => $"{h.Size} {h.Name}"));
        string types = string.Join(", ", byType.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} {kv.Value}"));
        (long poolHits, long poolMisses, long poolMissBytes) = Ample.Audio.Engine.ScratchPool.Counters;
        Line($"{DateTime.Now:HH:mm:ss.fff} visuals {total}; heavy: {top}; types: {types}; scratch pool hits {poolHits} misses {poolMisses} ({poolMissBytes / 1048576} MB) held {Ample.Audio.Engine.ScratchPool.RetainedBytes / 1048576} MB");
    }

    /// <summary>A stall of the UI thread: an operation that ran this long or longer is written at once (with what ran).</summary>
    public const double StallMs = 50;

    private static int stalls;
    private static double longestStall;
    private static long heartbeatGaps;
    private static double longestGap;
    private static (int G0, int G1, int G2, TimeSpan Pause) gcAtStart;
    private static long uiBytesAtStart;
    private static long allBytesAtStart;
    private static readonly System.Reflection.FieldInfo? ArgsField =
        typeof(System.Windows.Threading.DispatcherOperation).GetField("_args", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private static (int G0, int G1, int G2, TimeSpan Pause) Gcs() => (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration());

    private static void Stall(double ms, string name)
    {
        stalls++;
        longestStall = Math.Max(longestStall, ms);
        Line($"{DateTime.Now:HH:mm:ss.fff} stall {ms:0} ms {name} {GcText()}");
    }

    // the collections per generation and their pause time since the meter started
    private static string GcText()
    {
        (int g0, int g1, int g2, TimeSpan pause) = Gcs();
        return $"gc0 {g0 - gcAtStart.G0} gc1 {g1 - gcAtStart.G1} gc2 {g2 - gcAtStart.G2} pause {(pause - gcAtStart.Pause).TotalMilliseconds:0} ms"
            + $" alloc ui {(GC.GetAllocatedBytesForCurrentThread() - uiBytesAtStart) / 1e6:0} MB all {(GC.GetTotalAllocatedBytes() - allBytesAtStart) / 1e6:0} MB";   // called on the UI thread
    }

    private static readonly List<double> barGaps = [];
    private static readonly List<double> inputDelays = [];
    private static long lastBarMove;

    /// <summary>Notes that the play bar moved (a measurement: the gaps between its moves; the cost when off is one check).</summary>
    public static void PlayBarMoved()
    {
        if (File is null) return;
        long now = Stopwatch.GetTimestamp();
        if (lastBarMove != 0) barGaps.Add(Stopwatch.GetElapsedTime(lastBarMove, now).TotalMilliseconds);
        lastBarMove = now;
    }

    /// <summary>Notes how long an operation at the priority of input waited in the queue of the UI thread (a click or a key waits like this).</summary>
    /// <param name="ms">The wait.</param>
    public static void InputWaited(double ms) => inputDelays.Add(ms);

    private static string Spread(List<double> values, string name)
    {
        if (values.Count == 0) return name + " none";
        double[] sorted = [.. values.OrderBy(v => v)];
        return $"{name} n {sorted.Length}, median {sorted[sorted.Length / 2]:0.0} ms, p95 {sorted[(int)(sorted.Length * 0.95)]:0} ms, worst {sorted[^1]:0} ms";
    }

    private static readonly Dictionary<string, (long Count, long Bytes)> AllocByType = [];
    private static AllocListener? allocListener;

    /// <summary>
    /// The memory of the process now: working set and its peak, the private bytes, the heap and what the caches of the tracker keep of it
    /// (what the Studio holds, for the check of a GC set-up).
    /// </summary>
    /// <returns>One piece of the line.</returns>
    public static string MemoryText()
    {
        using Process me = Process.GetCurrentProcess();
        me.Refresh();
        const long Mb = 1048576;
        return $"memory: working set {me.WorkingSet64 / Mb} MB (peak {me.PeakWorkingSet64 / Mb} MB), private {me.PrivateMemorySize64 / Mb} MB, GC heap {GC.GetTotalMemory(false) / Mb} MB, "
            + $"tracker caches {(Ample.Audio.Tracker.TrackerModuleCache.Bytes + Ample.Audio.Tracker.TrackerPlanCache.Bytes) / Mb} MB";
    }

    /// <summary>
    /// Starts counting what is allocated by type (the runtime's allocation ticks, about one per 100 KB): AMPLE_STUDIO_TRACE_ALLOC=1 with the measurement on.
    /// The top types go to the log at every Summary.
    /// </summary>
    public static void WatchAllocations()
    {
        if (File is null || Environment.GetEnvironmentVariable("AMPLE_STUDIO_TRACE_ALLOC") != "1") return;
        allocListener ??= new AllocListener();
    }

    /// <summary>Gives the types that were allocated most since the measurement began.</summary>
    /// <returns>One line.</returns>
    public static string TopAllocations()
    {
        lock (AllocByType)
        {
            return string.Join("; ", AllocByType.OrderByDescending(p => p.Value.Bytes).Take(8).Select(p => $"{p.Key} {p.Value.Bytes / 1e6:0} MB ({p.Value.Count} ticks)"));
        }
    }

    private sealed class AllocListener : System.Diagnostics.Tracing.EventListener
    {
        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            // the GC keyword (0x1) gives the GCAllocationTick event
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
        }

        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
        {
            if (e.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || e.Payload is null || e.PayloadNames is null) return;
            int type = e.PayloadNames.IndexOf("TypeName"), amount = e.PayloadNames.IndexOf("AllocationAmount64");
            if (type < 0 || amount < 0) return;
            string name = e.Payload[type]?.ToString() ?? "?";
            long bytes = Convert.ToInt64(e.Payload[amount], System.Globalization.CultureInfo.InvariantCulture);
            lock (AllocByType)
            {
                AllocByType.TryGetValue(name, out (long Count, long Bytes) now);
                AllocByType[name] = (now.Count + 1, now.Bytes + bytes);
            }
        }
    }

    /// <summary>Starts a probe of the input wait: every 250 ms an operation at input priority is queued and its wait is noted (the time a click would have waited).</summary>
    /// <param name="dispatcher">The UI thread.</param>
    public static void ProbeInput(System.Windows.Threading.Dispatcher dispatcher)
    {
        if (File is null || dispatcher is null) return;
        System.Windows.Threading.DispatcherTimer probe = new(System.Windows.Threading.DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        probe.Tick += (_, _) =>
        {
            long queued = Stopwatch.GetTimestamp();
            _ = dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => InputWaited(Stopwatch.GetElapsedTime(queued).TotalMilliseconds));
        };
        probe.Start();
    }

    /// <summary>Gets the totals since the meter started: the stalls over <see cref="StallMs"/>, the longest, the heartbeat gaps and the collections.</summary>
    /// <returns>One line.</returns>
    public static string Summary() =>
        $"stalls >= {StallMs:0} ms: {stalls}, longest {longestStall:0} ms; heartbeat gaps >= {StallMs + 20:0} ms: {heartbeatGaps}, longest {longestGap:0} ms; "
        + GcText() + $"; latency mode {System.Runtime.GCSettings.LatencyMode}; " + Spread(barGaps, "play bar gaps") + "; " + Spread(inputDelays, "input wait")
        + "; " + MemoryText()
        + (allocListener is null ? string.Empty : "; top allocations: " + TopAllocations());

    /// <summary>Starts the totals of <see cref="Summary"/> again (the measured window begins).</summary>
    public static void ResetTotals()
    {
        stalls = 0;
        longestStall = 0;
        heartbeatGaps = 0;
        longestGap = 0;
        barGaps.Clear();
        inputDelays.Clear();
        gcAtStart = Gcs();
        uiBytesAtStart = GC.GetAllocatedBytesForCurrentThread();
        allBytesAtStart = GC.GetTotalAllocatedBytes();
    }

    // what an operation runs: the method, or for the continuation of an await (a posted callback) the async method it continues
    internal static string NameOf(System.Windows.Threading.DispatcherOperation operation)
    {
        if (MethodField?.GetValue(operation) is not Delegate d) return "op";
        string name = Of(d);
        if (ArgsField?.GetValue(operation) is Delegate posted) name += " > " + Of(posted);
        return name;
    }

    private static string Of(Delegate x)
    {
        if (x.Target?.GetType() is { IsGenericType: true } box && box.GenericTypeArguments.FirstOrDefault(a => a.Name.Contains(">d__", StringComparison.Ordinal)) is { } machine)
        {
            return (machine.DeclaringType?.Name ?? "?") + "." + machine.Name;   // the continuation of an async method: its state machine
        }

        Type? t = x.Method.DeclaringType;
        while (t is { DeclaringType: { } outer } && t.Name.StartsWith('<')) t = outer;   // a lambda's closure: the class it is written in
        return (t?.Name ?? "?") + "." + x.Method.Name;
    }

    /// <summary>Writes one line at once (a measurement script reads it).</summary>
    /// <param name="line">The line.</param>
    public static void Line(string line)
    {
        if (File is null) return;
        try { System.IO.File.AppendAllText(File, line + Environment.NewLine); }
        catch (IOException) { /* a measurement never stops the Studio */ }
    }

    /// <summary>Notes one run of a part that started at a timestamp.</summary>
    /// <param name="part">The part.</param>
    /// <param name="start">Its <see cref="Stopwatch.GetTimestamp"/> at the start.</param>
    public static void Note(string part, long start)
    {
        if (File is null) return;
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        (int count, double total, double longest) = Parts.TryGetValue(part, out var v) ? v : (0, 0, 0);
        Parts[part] = (count + 1, total + ms, Math.Max(longest, ms));
        if (Stopwatch.GetElapsedTime(windowStart).TotalSeconds < 1) return;
        // the parts that took the most time in this second (at most eight), so a busy UI thread shows what keeps it busy
        string line = DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + " "
            + string.Join("  ", Parts.OrderByDescending(p => p.Value.Total).Take(8)
                .Select(p => $"{p.Key} {p.Value.Count}x avg {p.Value.Total / p.Value.Count:0.00} max {p.Value.Longest:0.00} ms")) + "  | " + GcText();
        try { System.IO.File.AppendAllText(File, line + Environment.NewLine); }
        catch (IOException) { /* a measurement never stops the Studio */ }
        Parts.Clear();
        windowStart = Stopwatch.GetTimestamp();
    }
}
