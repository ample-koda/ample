using System.Diagnostics;
using System.Globalization;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One line of the build log.</summary>
/// <param name="Seq">The number of the line (grows; the window asks for the lines after the last one it has).</param>
/// <param name="Run">The build the line belongs to.</param>
/// <param name="Level">"error", "warning", "info" or "header" (the first line of a build).</param>
/// <param name="Text">The text.</param>
/// <param name="Block">The block the line is about, or null.</param>
/// <param name="Line">The line of the song the line is about, or null.</param>
/// <param name="At">Seconds since the build started.</param>
public sealed record BuildLogLine(long Seq, int Run, string Level, string Text, string? Block = null, int? Line = null, double At = 0);

/// <summary>How far the running build is, for the status bar.</summary>
/// <param name="Title">What is built ("song.amplet", "kick").</param>
/// <param name="Done">Blocks that are done.</param>
/// <param name="Total">Blocks the engine has queued so far.</param>
/// <param name="Fraction">How far the whole build is, 0 to 1.</param>
/// <param name="Current">The block that renders now (the one furthest along), or null.</param>
public sealed record BuildProgress(string Title, int Done, int Total, double Fraction, string? Current)
{
    /// <summary>The text of the status bar: "Building song.amplet: 3 of 12 blocks, 42 % (kick)".</summary>
    public string Text => Total == 0
        ? $"Building {Title}…"
        : string.Create(CultureInfo.InvariantCulture, $"Building {Title}: {Done} of {Total} blocks, {Math.Round(Fraction * 100)} %{(Current is null ? string.Empty : $" ({Current})")}");
}

/// <summary>
/// The build log of the Studio (plan/native-studio-build-log.md BL1-BL3): every build adds its lines here from the build thread, and the window and the status bar read
/// them on a timer (the newest state wins, so a big song never floods the UI thread). Keeps a cap of lines; the oldest go first. Thread-safe; no WPF.
/// </summary>
public sealed class BuildLog
{
    /// <summary>The most lines the log keeps.</summary>
    public const int MaxLines = 5000;

    private readonly object gate = new();
    private readonly List<BuildLogLine> lines = [];
    private long seq;
    private int runs;
    private readonly List<BuildRun> open = [];   // the ones that have not ended, oldest first

    /// <summary>Grows with every change (a new line, a progress report); the UI redraws only when it moved.</summary>
    public long Version { get; private set; }

    /// <summary>Starts the log of a build.</summary>
    /// <param name="title">What is built (the song file, or a block).</param>
    /// <param name="kind">The kind of build ("Build and play", "Live", "Block").</param>
    /// <param name="clock">The time of day the build starts (for the header line).</param>
    /// <param name="build">False for a run that is only lines, such as the log of what Fuse does while it plays: it is no progress.</param>
    /// <returns>The build, to report to.</returns>
    public BuildRun Begin(string title, string kind, DateTimeOffset clock, bool build = true)
    {
        lock (gate)
        {
            BuildRun run = new(this, ++runs, title);
            if (build) open.Add(run);
            AddLocked(run.Id, "header", $"{kind}: {title}, {clock.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)}", null, null, 0);
            return run;
        }
    }

    /// <summary>The lines after a given line number.</summary>
    /// <param name="after">The last line number the caller has (0 for all).</param>
    /// <returns>The newer lines, oldest first.</returns>
    public IReadOnlyList<BuildLogLine> LinesAfter(long after)
    {
        lock (gate)
        {
            int start = lines.FindIndex(l => l.Seq > after);
            return start < 0 ? [] : lines.GetRange(start, lines.Count - start);
        }
    }

    /// <summary>The number of lines the log keeps now.</summary>
    public int Count
    {
        get
        {
            lock (gate)
            {
                return lines.Count;
            }
        }
    }

    /// <summary>
    /// How far the running build is, or null when none runs. A run that opened later for one line, and ended, does not hide it. Of several that run the one with the
    /// most blocks counts (the build of the song, not of one take in it), and of two alike the newest.
    /// </summary>
    public BuildProgress? Progress()
    {
        lock (gate)
        {
            open.RemoveAll(r => r.Ended);
            return Enumerable.Reverse(open).MaxBy(r => r.TotalLocked)?.ProgressLocked();   // the first of the largest
        }
    }

    /// <summary>Removes every line (a running build goes on adding its own).</summary>
    public void Clear()
    {
        lock (gate)
        {
            lines.Clear();
            Version++;
        }
    }

    internal object Gate => gate;

    internal void Touch() => Version++;

    internal void AddLocked(int run, string level, string text, string? block, int? line, double at)
    {
        lines.Add(new BuildLogLine(++seq, run, level, text, block, line, at));
        if (lines.Count > MaxLines) lines.RemoveRange(0, lines.Count - MaxLines);
        Version++;
    }
}

/// <summary>The log of one build: the engine reports to it from its own threads.</summary>
public sealed class BuildRun
{
    private readonly BuildLog log;
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly List<string> order = [];
    private readonly Dictionary<string, (string State, double Fraction, bool Done)> blocks = new(StringComparer.Ordinal);

    internal BuildRun(BuildLog log, int id, string title)
    {
        this.log = log;
        Id = id;
        Title = title;
    }

    /// <summary>The number of the build.</summary>
    public int Id { get; }

    /// <summary>What is built.</summary>
    public string Title { get; }

    /// <summary>Whether the build has ended (built, failed or stopped).</summary>
    public bool Ended { get; private set; }

    /// <summary>Called on the build's thread with every report of a block, before it is logged (a Debug build stops at a block line here).</summary>
    public Action<string, string>? Reported { get; set; }

    /// <summary>A block is queued or renders (the Detail of the engine).</summary>
    /// <param name="block">The block.</param>
    /// <param name="state">"queued", "rendering", ...</param>
    /// <param name="fraction">How far the block is, 0 to 1.</param>
    public void Report(string block, string state, double fraction)
    {
        Reported?.Invoke(block, state);   // outside the lock: a Debug build may wait here at a block breakpoint
        lock (log.Gate)
        {
            if (Ended) return;
            if (!blocks.TryGetValue(block, out var known)) order.Add(block);
            else if (known.Done) return;
            blocks[block] = (state, Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1), false);
            log.Touch();
        }
    }

    /// <summary>A block is done (the Progress of the engine).</summary>
    /// <param name="block">The block.</param>
    /// <param name="status">Its status ("rendered", "cached", "failed", ...).</param>
    public void Finish(string block, string status)
    {
        lock (log.Gate)
        {
            if (Ended || blocks.TryGetValue(block, out var known) && known.Done) return;
            if (!blocks.ContainsKey(block)) order.Add(block);
            blocks[block] = (status, 1, true);
            log.AddLocked(Id, LevelOf(status), $"{block}: {Describe(status)}", block, null, Seconds);
        }
    }

    /// <summary>Writes one line into the run (the Fuse runtime log, W65).</summary>
    /// <param name="level">info, warning or error.</param>
    /// <param name="text">The line.</param>
    /// <param name="block">The block it is about, or null.</param>
    public void Note(string level, string text, string? block = null)
    {
        lock (log.Gate)
        {
            if (Ended) return;
            log.AddLocked(Id, level, text, block, null, Seconds);
        }
    }

    /// <summary>Ends a run that has no build report (the Fuse runtime log, W65).</summary>
    public void Close()
    {
        lock (log.Gate)
        {
            Ended = true;
            log.Touch();
        }
    }

    /// <summary>The warnings of the song (and other problems that do not stop the build), each with its line.</summary>
    /// <param name="problems">The problems.</param>
    public void Problems(IEnumerable<Diagnostic> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        lock (log.Gate)
        {
            foreach (Diagnostic d in problems)
            {
                string level = d.Severity == Severity.Error ? "error" : d.Severity == Severity.Warning ? "warning" : "info";
                log.AddLocked(Id, level, $"{d.Code} line {d.Line}: {d.Message}", null, d.Line, Seconds);
            }
        }
    }

    /// <summary>The build is done: the blocks the engine did not report yet, the messages of the failed ones, the slowest blocks and a summary.</summary>
    /// <param name="report">The report of the engine.</param>
    public void End(BuildReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (log.Gate)
        {
            if (Ended) return;
            foreach (BlockResult result in report.Blocks)
            {
                bool done = blocks.TryGetValue(result.Block, out var known) && known.Done;
                if (!done)
                {
                    if (!blocks.ContainsKey(result.Block)) order.Add(result.Block);
                    blocks[result.Block] = (result.Status, 1, true);
                    log.AddLocked(Id, LevelOf(result.Status), $"{result.Block}: {Describe(result.Status)}", result.Block, null, Seconds);
                }

                if (result.Message is { Length: > 0 } message && result.Status is "failed" or "skipped" or "disabled" or "stale")
                {
                    log.AddLocked(Id, LevelOf(result.Status), $"{result.Block}: {message}", result.Block, null, Seconds);
                }
            }

            BlockResult[] slow = [.. report.Blocks.Where(b => b.Status == "rendered" && b.Seconds is > 0.05).OrderByDescending(b => b.Seconds).Take(3)];
            if (slow.Length > 0)
            {
                log.AddLocked(Id, "info", "Slowest: " + string.Join(", ", slow.Select(Timing)), null, null, Seconds);
            }

            // BL5 c, d: for every block that rendered again, why and where the time went (a long build shows at most 30)
            BlockResult[] again = [.. report.Blocks.Where(b => b.Status == "rendered" && b.Why is { Length: > 0 })];
            foreach (BlockResult b in again.Take(MaxExplained)) log.AddLocked(Id, "info", ExplainedLine(b), b.Block, null, Seconds);
            if (again.Length > MaxExplained) log.AddLocked(Id, "info", $"and {again.Length - MaxExplained} more blocks rendered again", null, null, Seconds);

            int failed = report.Blocks.Count(b => b.Status == "failed");
            string seconds = report.ElapsedSeconds.ToString("0.0", CultureInfo.InvariantCulture);
            // a build that was stopped is not a broken one: what it did not make is counted apart (Misses has those blocks in it)
            int cancelled = report.Blocks.Count(b => b.Status == "cancelled");
            int rendered = cancelled > 0 ? report.Blocks.Count(b => b.Status == "rendered") : report.Misses;
            string end = $"{(cancelled > 0 ? "Stopped after" : "Built in")} {seconds} s: {report.Hits} from the cache, {rendered} rendered"
                + $"{(failed > 0 ? $", {failed} failed" : string.Empty)}{(cancelled > 0 ? $", {cancelled} cancelled" : string.Empty)}.";
            log.AddLocked(Id, failed > 0 ? "error" : cancelled > 0 ? "warning" : "info", end, null, null, Seconds);
            Ended = true;
        }
    }

    /// <summary>The build did not run or did not end well.</summary>
    /// <param name="message">Why.</param>
    /// <param name="stopped">Whether it was stopped (a warning) rather than failed (an error).</param>
    public void Fail(string message, bool stopped = false)
    {
        lock (log.Gate)
        {
            if (Ended) return;
            log.AddLocked(Id, stopped ? "warning" : "error", message, null, null, Seconds);
            Ended = true;
        }
    }

    /// <summary>One block of the run as it stands.</summary>
    /// <param name="Block">The block (<c>import/block</c> for a block of an imported song).</param>
    /// <param name="State">"queued", "rendering", or its status when done.</param>
    /// <param name="Fraction">How far it is, 0 to 1.</param>
    /// <param name="Done">Whether it is done.</param>
    public sealed record BlockState(string Block, string State, double Fraction, bool Done);

    /// <summary>Every block the run heard of, in the order they first reported.</summary>
    /// <returns>A copy.</returns>
    public IReadOnlyList<BlockState> Blocks()
    {
        lock (log.Gate)
        {
            List<BlockState> all = new(order.Count);
            foreach (string block in order)
            {
                var (state, fraction, done) = blocks[block];
                all.Add(new BlockState(block, state, fraction, done));
            }

            return all;
        }
    }

    internal int TotalLocked => order.Count;

    internal BuildProgress ProgressLocked()
    {
        int done = 0;
        double sum = 0;
        string? current = null;
        double best = -1;
        foreach (string block in order)
        {
            var (state, fraction, finished) = blocks[block];
            if (finished)
            {
                done++;
                sum += 1;
                continue;
            }

            sum += fraction;
            if (state == "rendering" && fraction > best)
            {
                best = fraction;
                current = block;
            }
        }

        return new BuildProgress(Title, done, order.Count, order.Count == 0 ? 0 : sum / order.Count, current);
    }

    private double Seconds => watch.Elapsed.TotalSeconds;

    private static string LevelOf(string status) => status switch
    {
        "failed" => "error",
        "skipped" or "disabled" or "stale" or "cancelled" => "warning",
        _ => "info",
    };

    private static string Describe(string status) => status switch
    {
        "cached" => "from the cache",
        "frozen" => "frozen (from the cache)",
        "adopted" => "adopted from another take",
        "rendered" => "rendered",
        _ => status,
    };

    private const int MaxExplained = 30;

    /// <summary>The line that says why a block rendered again and where its time went (BL5 c, d).</summary>
    /// <param name="b">The result.</param>
    /// <returns>One line.</returns>
    public static string ExplainedLine(BlockResult b)
    {
        ArgumentNullException.ThrowIfNull(b);
        string Round(double? v) => (v ?? 0).ToString("0.00", CultureInfo.InvariantCulture);
        string time = b.Seconds is { } total ? $" in {Round(total)} s (load {Round(b.LoadSeconds)}, render {Round(b.RenderSeconds)}, store {Round(b.StoreSeconds)})" : string.Empty;
        return $"{b.Block}: rendered{time} because {b.Why}";
    }

    private static string Timing(BlockResult b)
    {
        string Round(double? s) => (s ?? 0).ToString("0.0", CultureInfo.InvariantCulture);
        return b.RenderSeconds is { } render ? $"{b.Block} {Round(b.Seconds)} s (render {Round(render)} s)" : $"{b.Block} {Round(b.Seconds)} s";
    }
}
