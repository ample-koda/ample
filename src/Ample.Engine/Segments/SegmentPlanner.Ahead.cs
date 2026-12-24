using System.Globalization;
using System.Runtime.ExceptionServices;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// Before a range is made, the segments it will read are made level by level through the graph: blocks that do not feed each other at the same time. The range is then
/// made as always and finds them in the store, so what is made and how is unchanged; only the order and the threads differ.
/// </summary>
internal sealed partial class SegmentPlanner
{
    /// <summary>Gets how many blocks are made at once ahead of a request (below 2: none, everything is made where it is read).</summary>
    public int AheadThreads { get; init; }

    private void MakeAhead(string name, long a, long b, Func<bool>? obsolete, CancellationToken token)
    {
        WaitBeside(name, a, b, obsolete);
        MakeLevels(ReadsOf(name, a, b).Where(r => r.Block != name), obsolete, token);
    }

    private void MakeLevels(IEnumerable<(string Block, int Bar, int Level)> reads, Func<bool>? obsolete, CancellationToken token)
    {
        foreach (IGrouping<int, (string Block, int Bar, int Level)> level in reads.GroupBy(r => r.Level).OrderBy(g => g.Key))
        {
            // one block's bars stay on one thread and in order: its state goes on from bar to bar
            var blocks = level.GroupBy(r => r.Block, StringComparer.Ordinal).ToArray();
            try
            {
                Parallel.ForEach(blocks, new ParallelOptions { MaxDegreeOfParallelism = AheadThreads, CancellationToken = token }, block =>
                {
                    SegmentPlanner front = Fork();
                    PlanContext ctx = new(obsolete, token: token);
                    foreach ((string _, int bar, int _) in block.OrderBy(r => r.Bar))
                    {
                        try
                        {
                            _ = front.Range(ctx, block.Key, bar * (long)Bar, (bar + 1) * (long)Bar);
                        }
                        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                        {
                            return;   // the request itself comes to it and says so
                        }
                    }
                });
            }
            catch (AggregateException e) when (e.InnerExceptions.Count > 0)
            {
                ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();   // as the same failure in the request itself would be
            }
        }
    }

    /// <summary>
    /// The frames of a range are made after its key, and a key that reads a follow not measured yet waits for it: on a cold exact open of Transcendence the start made
    /// nothing for 4 s while sun_presence was measured, then the whole first segment (5 s). While such a follow is open, the blocks the range reads that wait for no
    /// follow are made ahead on the side, as <see cref="MakeAhead"/> makes them (the same bars, one block's bars in order on one thread); the range's own work ahead
    /// waits for it first, so nothing is made twice. Only the order changes: every block is made by its own Range and found in the store by its own key.
    /// </summary>
    /// <param name="name">The block of the range.</param>
    /// <param name="a">The first frame.</param>
    /// <param name="b">The frame after the last one.</param>
    /// <returns>The work, or null when nothing waits for a follow or there is nothing else to make.</returns>
    internal Task? AheadBesideFollows(string name, long a, long b)
    {
        if (AheadThreads < 2 || ledger is null || segments is null || shared.BesideStop.IsCancellationRequested) return null;
        Dictionary<string, bool> memo = new(StringComparer.Ordinal);
        if (!WaitsForFollow(name, memo)) return null;
        lock (shared.Beside)
        {
            if (shared.Beside.TryGetValue((name, a, b), out Task? running)) return running;
            // it stops only when the session closes: the key that started it is often told it is obsolete while it still waits for the follow (the feeder's start moves
            // its epoch, not its place: on Transcendence it asked for the same first bar again once the follow was in), and what it makes is exact for any later request
            CancellationToken stop = shared.BesideStop.Token;
            Task work = Task.Run(() =>
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    // a block that reads an open follow itself is not looked into: its shape (Block) is bound to its controls, so reading it waits for the follow too;
                    // nor the look-ahead of a block that waits (its twin asks the channels of what is under it): the range is read one bar further instead, the bar
                    // the play asks next (a look-ahead of up to a bar; what it reads past that the range makes itself). Transcendence: 200 bars so, 423 with the extra bar
                    List<(string Block, int Bar, int Level)> reads = [.. ReadsOf(name, a, Math.Min(b + Bar, Length(name)), ReadsOpenFollow, block => WaitsForFollow(block, memo))
                        .Where(r => r.Block != name && !WaitsForFollow(r.Block, memo))];
                    MakeLevels(reads, null, stop);
                    int blocks = reads.Select(r => r.Block).Distinct(StringComparer.Ordinal).Count();
                    double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
                    StreamLog?.Invoke(string.Create(CultureInfo.InvariantCulture,
                        $"Pulse: {blocks} blocks ({reads.Count} bars) made ahead of {name} while it waited for a follow, {seconds:0.00} s"));
                }
                catch (Exception e) when (e is OperationCanceledException or NotSupportedException or InvalidOperationException)
                {
                    // stopped, or a shape the planner refuses: the range makes what is missing itself, or says so
                }
            });
            shared.Beside[(name, a, b)] = work;
            return work;
        }
    }

    /// <summary>Stops the work begun beside the follows and waits for it (closing the session: it reads the store and the ledger).</summary>
    internal void StopBeside()
    {
        Task[] running;
        lock (shared.Beside)
        {
            shared.BesideStop.Cancel();
            running = [.. shared.Beside.Values];
        }

        foreach (Task t in running) t.Wait();   // each catches its own stop
    }

    // the range's own work ahead waits for the work begun beside its follows (a caller that no longer wants the range stops waiting; the range then stops itself)
    private void WaitBeside(string name, long a, long b, Func<bool>? obsolete)
    {
        Task? beside;
        lock (shared.Beside)
        {
            if (!shared.Beside.Remove((name, a, b), out beside)) return;
        }

        while (!beside.Wait(5))
        {
            if (obsolete?.Invoke() == true) return;
        }
    }

    // whether making a block waits for a follow that is not measured yet: it reads one as a control, or something under it does (a played take reads nothing). A follow
    // measured during the bake is taken when it is first read (Given), so it counts as measured once that measure has ended well
    private bool WaitsForFollow(string name, Dictionary<string, bool> memo)
    {
        if (memo.TryGetValue(name, out bool known)) return known;
        memo[name] = true;   // while it is worked out (a loop is refused where the song is read)
        BlockNode node = doc.Blocks.Single(b => b.Name == name);   // as written: Block() binds the controls, and that waits for the follow
        bool waits = !PlaysTake(name) && (ReadsOpenFollow(name) || node.ControlRefs.Any(c => WaitsForFollow(c.Block, memo))
            || node.Froms.Any(f => !f.Disabled && WaitsForFollow(f.Block, memo)));
        memo[name] = waits;
        return waits;
    }

    private bool ReadsOpenFollow(string name) =>
        doc.Blocks.Single(b => b.Name == name).ControlRefs.Any(c => NotYetMeasured(c) && !MeasuredInBake(c.Block));

    private bool MeasuredInBake(string follow) =>
        shared.GivenFollows is { } given && given.TryGetValue(follow, out Task<GivenFollow>? task) && task.IsCompletedSuccessfully;

    // every whole bar of every block that making [a, b) of a block reads, by the same rules as LocalKey (look-ahead included), with the block's level in the graph
    internal List<(string Block, int Bar, int Level)> ReadsOf(string name, long a, long b, Func<string, bool>? notInto = null, Func<string, bool>? noLookAhead = null)
    {
        Dictionary<string, int> levels = new(StringComparer.Ordinal);
        HashSet<(string Block, int Bar)> bars = [];
        int Visit(string block, long x, long y)
        {
            int level = levels.GetValueOrDefault(block, 0);
            if (notInto?.Invoke(block) == true) return level - 1;   // left out with all it reads
            long length = Length(block);
            long from = Math.Max(0, x), to = Math.Min(y, length);
            if (from >= to) return level - 1;
            BlockNode node = Block(block);
            for (int bar = (int)(from / Bar); bar <= (int)((to - 1) / Bar); bar++)
            {
                if (!bars.Add((block, bar)) || IsInstrument(block) || PlaysTake(block)) continue;
                long first = bar * (long)Bar, last = first + Bar;
                if (node.Type == "reverse")
                {
                    long n = Length(Input(node).Block);
                    level = Math.Max(level, Visit(Input(node).Block, n - last, n - first) + 1);
                }
                else if (IsSumming(node))
                {
                    foreach (FromLine f in node.Froms.Where(f => !f.Disabled))
                    {
                        long shift = ReadShift(node, f);
                        level = Math.Max(level, Visit(f.Block, first - shift, last - shift) + 1);
                    }
                }
                else
                {
                    long shift = Shift(node), end = last - shift + (noLookAhead?.Invoke(block) == true ? 0 : LatencyOf(block));
                    level = Math.Max(level, Visit(Input(node).Block, first - shift, end) + 1);
                    if (KeyOf(node) is { } key) level = Math.Max(level, Visit(key.Block, first - shift, end) + 1);
                }
            }

            levels[block] = Math.Max(levels.GetValueOrDefault(block, 0), level);
            return levels[block];
        }

        Visit(name, a, b);
        return [.. bars.Where(r => (r.Bar + 1) * (long)Bar <= Length(r.Block)).Select(r => (r.Block, r.Bar, levels.GetValueOrDefault(r.Block, 0)))];
    }
}
