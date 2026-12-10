using System.Diagnostics;
using System.IO;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// A measurement of the start: with AMPLE_STUDIO_TRACE_STARTUP set to a file, the start writes its marks (milliseconds since the process started, with the time
/// the runtime spent compiling code until then), the phases of the UI thread with their length, and every operation of the UI thread that ran 20 ms or longer
/// until the window is settled (the board drawn and the UI thread idle). Off by default: then a mark costs one check of a static field.
/// </summary>
public static class StartupTrace
{
    private static readonly string? File = Environment.GetEnvironmentVariable("AMPLE_STUDIO_TRACE_STARTUP") is { Length: > 0 } f ? f : null;
    private static readonly List<string> Lines = [];
    private static readonly Dictionary<string, double> Marks = new(StringComparer.Ordinal);
    private static readonly Dictionary<DispatcherOperation, long> Running = [];
    private static readonly long Origin = Stopwatch.GetTimestamp();
    private static readonly double OriginMs = SinceProcessStart();
    private static double busyMs;
    private static double longestOp;
    private static string longestName = string.Empty;
    private static bool watching;
    private static bool written;
    private static Dispatcher? ui;

    /// <summary>Gets whether the measurement is on.</summary>
    public static bool On => File is not null;

    /// <summary>Gets the time of a mark that was set (milliseconds since the process started), or null.</summary>
    /// <param name="name">The mark.</param>
    /// <returns>The time, or null.</returns>
    public static double? MarkAt(string name) => Marks.TryGetValue(name, out double at) ? at : null;

    /// <summary>Gets the milliseconds since the process started.</summary>
    public static double Now => OriginMs + Stopwatch.GetElapsedTime(Origin).TotalMilliseconds;

    /// <summary>Sets a mark once (a later mark of the same name is left out).</summary>
    /// <param name="name">What happened.</param>
    public static void Mark(string name)
    {
        if (File is null) return;
        lock (Lines)
        {
            if (!Marks.TryAdd(name, Now)) return;
            Add(FormattableString.Invariant($"{Now,8:0} ms  mark  {name}  (jit {System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds:0} ms, ")
                + FormattableString.Invariant($"{System.Runtime.JitInfo.GetCompiledMethodCount()} methods; {Thread(),2})"));
        }
    }

    /// <summary>Times a phase until the result is disposed.</summary>
    /// <param name="name">The phase.</param>
    /// <returns>The end of the phase (nothing when the measurement is off).</returns>
    public static IDisposable? Phase(string name)
    {
        if (File is null) return null;
        return new Span(name, Now, System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds);
    }

    /// <summary>Times every operation of the UI thread from now until the start has settled (a measurement: it reads a private field of WPF to name them).</summary>
    /// <param name="dispatcher">The UI thread.</param>
    public static void WatchDispatcher(Dispatcher dispatcher)
    {
        if (File is null || watching || dispatcher is null) return;
        watching = true;
        ui = dispatcher;
        dispatcher.Hooks.OperationStarted += Started;
        dispatcher.Hooks.OperationCompleted += Completed;
        dispatcher.Hooks.OperationAborted += Completed;
        // the first time the queue of the UI thread is empty after the window was shown
        dispatcher.BeginInvoke(() => Mark("first idle"), DispatcherPriority.ApplicationIdle);
        // a start that never settles (no song, a failed open) still writes what it saw
        DispatcherTimer limit = new(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(60) };
        limit.Tick += (_, _) =>
        {
            limit.Stop();
            Write("not settled after 60 s");
        };
        limit.Start();
    }

    /// <summary>Marks that the board of the first song is drawn, and writes the file at the next idle moment of the UI thread.</summary>
    public static void BoardDrawn()
    {
        if (File is null || written || ui is null || Marks.ContainsKey("board drawn")) return;
        Mark("board drawn");
        ui.BeginInvoke(
            () =>
            {
                Mark("settled (idle after the board)");
                Write("settled");
            },
            DispatcherPriority.ApplicationIdle);
    }

    private static void Started(object? sender, DispatcherHookEventArgs e)
    {
        if (!written) Running[e.Operation] = Stopwatch.GetTimestamp();
    }

    private static void Completed(object? sender, DispatcherHookEventArgs e)
    {
        if (!Running.Remove(e.Operation, out long start) || written) return;
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        busyMs += ms;
        if (ms < 20) return;
        string name = RenderTrace.NameOf(e.Operation);
        if (ms > longestOp)
        {
            longestOp = ms;
            longestName = name;
        }

        lock (Lines) Lines.Add(FormattableString.Invariant($"{Now - ms,8:0} ms  op    {ms,6:0} ms  {e.Operation.Priority}  {name}"));
    }

    // a line before the file is written goes into it in time order; a line after it (a phase that ends late) is added at its end (called under the lock)
    private static void Add(string line)
    {
        if (!written)
        {
            Lines.Add(line);
            return;
        }

        try
        {
            System.IO.File.AppendAllText(File!, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a measurement that cannot be written changes nothing
        }
    }

    private static string Thread() => ui is null || ui.CheckAccess() ? "ui" : "bg";

    private static void Write(string why)
    {
        if (File is null || written) return;
        if (ui is not null)
        {
            ui.Hooks.OperationStarted -= Started;
            ui.Hooks.OperationCompleted -= Completed;
            ui.Hooks.OperationAborted -= Completed;
        }

        // under the lock to the end: a phase that ends meanwhile waits and is then added at the end of the file
        lock (Lines)
        {
            WriteLocked(why);
            written = true;
        }
    }

    private static void WriteLocked(string why)
    {
        List<string> all = [.. Lines];
        all.Sort(StringComparer.Ordinal);   // every line starts with its time, right-aligned
        all.Add(FormattableString.Invariant($"end: {why}; UI thread busy in operations {busyMs:0} ms since the window was made, longest {longestOp:0} ms ({longestName})"));
        all.Add(FormattableString.Invariant($"jit total {System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds:0} ms, {System.Runtime.JitInfo.GetCompiledMethodCount()} methods; ")
            + FormattableString.Invariant($"assemblies {AppDomain.CurrentDomain.GetAssemblies().Length}; gc0 {GC.CollectionCount(0)} gc1 {GC.CollectionCount(1)} gc2 {GC.CollectionCount(2)}"));
        try
        {
            System.IO.File.WriteAllLines(File!, all);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a measurement that cannot be written changes nothing of the start
        }
    }

    private static double SinceProcessStart()
    {
        using Process me = Process.GetCurrentProcess();
        return (DateTime.Now - me.StartTime).TotalMilliseconds;
    }

    private sealed class Span(string name, double start, double jitAtStart) : IDisposable
    {
        private bool ended;

        public void Dispose()
        {
            if (ended) return;
            ended = true;
            double jit = System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds - jitAtStart;
            lock (Lines) Add(FormattableString.Invariant($"{start,8:0} ms  phase {Now - start,6:0} ms  {name}  (jit in it {jit:0} ms; {Thread()})"));
        }
    }
}
