using System.Diagnostics;

namespace Ample.Engine.Segments;

/// <summary>
/// The settings of Adaptive Live (plan/pulse/segments-on-demand.md 8 and 9.6): an opt-in, marked approximate mode for a seek whose exact key is not ready. It is off unless a caller sets
/// <see cref="SegmentJobs.AdaptiveLive"/>; the exact path is the same with or without it.
/// </summary>
public sealed record AdaptiveLiveOptions
{
    /// <summary>The settings of a song's <see cref="Ample.Language.PulseOptions"/>: null for <c>exact</c> and <c>jam</c> (the segment engine plays nothing approximate).</summary>
    /// <param name="options">The resolved options.</param>
    public static AdaptiveLiveOptions? From(Ample.Language.PulseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Mode is Ample.Language.PulseMode.Exact or Ample.Language.PulseMode.Jam) return null;
        bool stay = options.Mode == Ample.Language.PulseMode.Quick;
        return new AdaptiveLiveOptions
        {
            PreRollBars = options.LeadBars,
            TailBars = options.TailBars,
            StayApproximate = stay,
            Check = !stay,
            // quick asks for nothing exact, so there is nothing to wait for: the wait was 0.1 s of silence at every jump
            Grace = stay ? TimeSpan.Zero : new AdaptiveLiveOptions().Grace,
            FirstUnitBars = 1,
            KeepPlayedBytes = stay ? 128L << 20 : 0,
        };
    }

    /// <summary>Gets the most bars an echo or a reverb begins before the pre-roll of the other blocks (<c>pulse.tail</c>).</summary>
    public int TailBars { get; init; } = 4;

    /// <summary>Gets a value indicating whether the exact path is left alone (<c>pulse.mode quick</c>): nothing exact is computed and nothing takes over.</summary>
    public bool StayApproximate { get; init; }

    /// <summary>
    /// Gets the bytes of played frames that are kept, so a jump back to them does not make them again (0: none). Only where nothing exact takes over
    /// (<see cref="StayApproximate"/>). 128 MB is about 4 minutes of a float song.
    /// </summary>
    public long KeepPlayedBytes { get; init; }

    /// <summary>Gets what is told of every unit that is made, before it plays: its first frame, its 16-bit samples and its floats (null in a 16-bit song).</summary>
    public Action<long, short[][], float[][]?>? Made { get; init; }

    /// <summary>Gets how many bars before the place every stateful block starts from its fresh state (clamped to the block's own start).</summary>
    public int PreRollBars { get; init; } = 2;

    /// <summary>Gets how long after a seek the exact path gets to answer before the approximate one starts (a warm seek answers in milliseconds and costs nothing more).</summary>
    public TimeSpan Grace { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets the bars the first approximate unit holds at least (0: only what is left of the current segment). The second unit is made while the first one plays: with only
    /// the rest of a bar to play, it came too late and left one gap shortly after every seek.
    /// </summary>
    public int FirstUnitBars { get; init; }

    /// <summary>Gets how many bars one approximate unit covers after the first one (a unit pays the pre-roll again).</summary>
    public int UnitBars { get; init; } = 2;

    /// <summary>Gets how many inputs of a mixer or bus are made at the same time.</summary>
    public int Parallelism { get; init; } = 2;

    /// <summary>Gets the frames in which one approximate unit is blended into the next with a straight crossfade (0: none). Only Adaptive Live blends.</summary>
    public int CrossfadeFrames { get; init; } = 2048;

    /// <summary>Gets how many bars the ring is kept filled ahead of the audio thread.</summary>
    public int LeadBars { get; init; } = 4;

    /// <summary>
    /// Gets a value indicating whether what was played is compared afterwards with the exact sound, and the log told when it differs and in which blocks the difference
    /// starts. It makes the exact frames of the checked bars too, when the feeder has worked out their keys and the ring is filled.
    /// </summary>
    public bool Check { get; init; } = true;
}

/// <summary>What Adaptive Live did so far (every counter is its own: nothing here is counted as exact work).</summary>
/// <param name="Units">Approximate units made.</param>
/// <param name="FramesComputed">Frames the instruments and effects computed for them (pre-roll included).</param>
/// <param name="BlockRanges">Block ranges made.</param>
/// <param name="ApproximateStarts">Instruments and effects that started fresh after their own first frame.</param>
/// <param name="Failed">Units that failed (the planner refused the top block, or another failure).</param>
/// <param name="HandOvers">Times exact segments took over from approximate frames.</param>
/// <param name="FirstUnitMs">The milliseconds from the seek to the first approximate frames in the ring, of the latest seek (-1: none yet).</param>
public sealed record AdaptiveStats(long Units, long FramesComputed, long BlockRanges, long ApproximateStarts, long Failed, long HandOvers, double FirstUnitMs);

public sealed partial class SegmentJobs
{
    private AdaptiveLiveOptions? adaptive;
    private Thread? adaptiveThread;
    private long adaptiveUnits, adaptiveFrames, adaptiveBlocks, adaptiveStarts, adaptiveFailed, handOvers;
    private long firstUnitTicks = -1;
    private readonly CancellationTokenSource adaptiveStop = new();

    /// <summary>
    /// Gets or sets Adaptive Live. Null (the default) is Exact mode: nothing here runs and every delivered sample is Build's or is not delivered. Not null: when a seek's exact
    /// frames are not ready, the approximate frames are made from a short pre-roll and played; the exact ones take over at a segment boundary when they are ready.
    /// </summary>
    public AdaptiveLiveOptions? AdaptiveLive
    {
        get => Volatile.Read(ref adaptive);
        set
        {
            if (value is not null && planner is not IApproximatePlanner) throw new NotSupportedException("Adaptive Live needs a planner that can make a range approximately");
            if (value is not null) ((IApproximatePlanner)planner).QuickTailBars = value.TailBars;
            Volatile.Write(ref adaptive, value);
            if (value is not null) EnsureAdaptiveThread();
        }
    }

    // units that were played and wait for their check: a few at most (each holds the frames of every block)
    private const int MaxUnchecked = 3;

    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Block, long From, long To, ApproximateResult Made, int Lead)> toCheck = new();
    private Task? checking;
    private readonly HashSet<string> reported = new(StringComparer.Ordinal);   // blocks named as where a difference starts: once each

    /// <summary>Gets how many played units were compared with the exact sound.</summary>
    public long Checked => Interlocked.Read(ref checkedUnits);

    /// <summary>Gets how many of them differed.</summary>
    public long CheckedDifferent => Interlocked.Read(ref differentUnits);

    private long checkedUnits, differentUnits;

    /// <summary>Gets or sets a function that is told one line for each approximate unit and hand-over (a log); called on the adaptive thread or the feeder thread.</summary>
    public Action<string>? AdaptiveLog { get; set; }

    /// <summary>Gets what Adaptive Live did so far.</summary>
    public AdaptiveStats AdaptiveCounters => new(
        Interlocked.Read(ref adaptiveUnits), Interlocked.Read(ref adaptiveFrames), Interlocked.Read(ref adaptiveBlocks), Interlocked.Read(ref adaptiveStarts),
        Interlocked.Read(ref adaptiveFailed), Interlocked.Read(ref handOvers), Volatile.Read(ref firstUnitTicks) < 0 ? -1 : Volatile.Read(ref firstUnitTicks) * 1000.0 / Stopwatch.Frequency);

    /// <summary>
    /// Gets or sets a task the exact path waits for before it works out its first key (completed: none). Dynamic sets it when the exact frames need whole-song measurements
    /// first: the approximation that starts the song then has the cores to itself, and the exact path takes over as before once it has caught up.
    /// </summary>
    internal Task ExactStart { get; set; } = Task.CompletedTask;

    private void WaitForExactStart(Func<bool>? obsolete)
    {
        while (!ExactStart.IsCompleted)
        {
            if (Volatile.Read(ref closing) != 0 || obsolete?.Invoke() == true) throw new OperationCanceledException("nobody waits for this any more");
            Thread.Sleep(5);
        }
    }

    private void EnsureAdaptiveThread()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (adaptiveThread is not null) return;
            adaptiveThread = new Thread(AdaptiveLoop) { IsBackground = true, Name = "segment-adaptive" };
            adaptiveThread.Start();
        }
    }

    // the state of one input's approximate work for the current place (only the adaptive thread touches it)
    private sealed class AdaptiveState
    {
        public int Epoch { get; set; } = -1;

        public long Since { get; set; }

        public bool FirstDone { get; set; }

        public bool Failed { get; set; }

        // the question "is the exact segment ready" under way, and the frame it was asked for
        public Task<bool>? Asked { get; set; }

        public long AskedAt { get; set; }

        public short[][]? Tail { get; set; }

        // ample 3: the held tail as floats (null for a 16-bit song)
        public float[][]? TailFloat { get; set; }

        // quick: what this input played already
        public PlayedFrames? Played { get; set; }

        public long TailStart { get; set; }

        public long TailEnd { get; set; }
    }

    private void AdaptiveLoop()
    {
        Dictionary<Attachment, AdaptiveState> states = [];
        while (true)
        {
            Attachment[] now;
            lock (gate)
            {
                if (disposed) return;
                now = [.. attached];
            }

            bool worked = false;
            foreach (Attachment gone in states.Keys.Except(now).ToArray()) states.Remove(gone);   // with the frames it kept
            if (AdaptiveLive is { } options)
            {
                foreach (Attachment a in now)
                {
                    if (a.Owner is null || a.Failed) continue;
                    if (!states.TryGetValue(a, out AdaptiveState? state)) states[a] = state = new AdaptiveState();
                    try
                    {
                        worked |= AdaptiveStep(a, state, options);
                    }
                    catch (OperationCanceledException)
                    {
                        if (adaptiveStop.IsCancellationRequested) return;
                        // a seek moved the place while the unit was made: the next round starts at the new place
                    }
                    catch (Exception e)
                    {
                        // the unit failed (the planner refuses the block, or another failure): counted and told; the exact path is not affected and the input is asked again at the next seek
                        Interlocked.Increment(ref adaptiveFailed);
                        state.Failed = true;   // not tried again at this place
                        state.Tail = null;
                        AdaptiveLog?.Invoke($"adaptive: {a.Block}: {e.GetType().Name}: {e.Message}");
                    }
                }
            }

            // a check asks the same slow questions as the exact side and makes exact frames: never on this thread, which must keep the ring fed
            if (!worked && AdaptiveLive is { Check: true } && checking is not { IsCompleted: false } && CheckMayRun(now)) checking = Task.Run(CheckOne);
            if (!worked) Thread.Sleep(5);
        }
    }

    private static readonly Dictionary<string, string> NothingRefused = [];

    private bool AdaptiveStep(Attachment a, AdaptiveState state, AdaptiveLiveOptions options)
    {
        SegmentInput input = a.Input;
        int epoch = input.SeekGeneration;
        if (state.Epoch != epoch)
        {
            state.Epoch = epoch;
            state.Since = Stopwatch.GetTimestamp();
            state.FirstDone = false;
            state.Failed = false;
            state.Tail = null;
            state.Asked = null;
        }

        if (state.Failed) return false;
        bool keeps = options.StayApproximate && options.KeepPlayedBytes > 0;
        if (Stopwatch.GetElapsedTime(state.Since) < options.Grace && !(keeps && state.Played is not null)) return false;
        if (!input.TryCursor(epoch, out long next, out long buffered)) return false;
        long barFrames = store.BarFrames;
        // what was played before needs no grace: nothing is made for it
        if (Stopwatch.GetElapsedTime(state.Since) < options.Grace && !state.Played!.Holds(next, Math.Min(next + barFrames, input.Length))) return false;
        // before the place has started, the lead may grow to a window: the start rule then has a whole window and nothing waits for the cap
        // and it reaches the reserve of pulse.buffer until the place plays (again after a gap), or the reserve could never be ready; while it plays, LeadBars
        long lead = Math.Max(input.Playing ? 0 : input.ReserveFrames, input.Primed ? options.LeadBars * barFrames : Math.Max(options.LeadBars * barFrames, input.WindowFrames));
        if (buffered >= lead)
        {
            input.LeadReached(epoch);   // nothing more comes until frames are played: a wait for more is over
            return false;
        }

        if (state.Tail is not null && next != state.TailStart) state.Tail = null;   // the exact frames went on without the held tail
        long cursor = state.Tail is null ? next : state.TailEnd;
        if (cursor >= input.Length)
        {
            Flush(input, epoch, state);
            return false;
        }

        if (!options.StayApproximate && !a.ExactFailed && ExactReadyNow(a.Block, cursor, state))
        {
            Flush(input, epoch, state);   // the exact segments take over from here, at a segment boundary
            return false;
        }

        IApproximatePlanner approximate = (IApproximatePlanner)planner;
        long from = next, crossfade = Math.Max(0, options.CrossfadeFrames);
        long end = SegmentEnd(from);
        // the first unit is short (a short wait), but long enough to keep playing while the second one is made
        long wanted = state.FirstDone ? Math.Max(1, options.UnitBars) * barFrames : Math.Max(0, options.FirstUnitBars) * barFrames;
        while ((end - from < wanted || end - from < 2 * crossfade) && end < input.Length) end = SegmentEnd(end);
        end = Math.Min(end, input.Length);
        Func<bool> stale = () => input.SeekGeneration != epoch;
        long t0 = Stopwatch.GetTimestamp();
        bool keep = options.Check && !a.ExactFailed && toCheck.Count < MaxUnchecked;   // a check compares with exact frames, which this block has not
        ApproximateResult made = keeps && state.Played?.Take(from, end) is { } again
            ? new ApproximateResult(again.Steps, from, 0, 0, 0, NothingRefused) { FloatFrames = again.Floats }
            : approximate.ApproxRange(a.Block, from, end, options.PreRollBars, options.Parallelism, keep, stale, adaptiveStop.Token);
        double seconds = Stopwatch.GetElapsedTime(t0).TotalSeconds;
        double rate = seconds > 0 ? (end - from) / seconds : 0;   // the unit's frames per second of making it, its pre-roll included: what the start rule may count on
        short[][] frames = made.Frames;
        float[][]? framesF = made.FloatFrames;
        if (state.Tail is { } tail) Blend(tail, frames);
        if (framesF is not null && state.Tail is not null && state.TailFloat is { } tailF) Blend(tailF, framesF);
        options.Made?.Invoke(from, frames, framesF);
        // kept as it is heard, blended. Not when a level in it was still a guess or a block was silent: the next time may be better
        if (keeps && made.Estimated.Count == 0 && made.Refused.Count == 0) (state.Played ??= new PlayedFrames(barFrames, options.KeepPlayedBytes)).Put(from, frames, framesF);
        int hold = end < input.Length ? (int)Math.Min(crossfade, (end - from) / 2) : 0;   // the last frames wait for the next unit's start to blend with
        int head = frames[0].Length - hold;
        short[][] part = hold == 0 ? frames : [frames[0][..head], frames[1][..head]];
        short[][]? held = hold == 0 ? null : [frames[0][head..], frames[1][head..]];
        float[][]? partF = framesF is null ? null : hold == 0 ? framesF : [framesF[0][..head], framesF[1][..head]];
        float[][]? heldF = framesF is null || hold == 0 ? null : [framesF[0][head..], framesF[1][head..]];
        ApproximatePut put = input.PutApproximate(epoch, from, part, held, rate, partF, heldF);
        Interlocked.Increment(ref adaptiveUnits);
        Interlocked.Add(ref adaptiveFrames, made.RenderedFrames);
        Interlocked.Add(ref adaptiveBlocks, made.BlocksMade);
        Interlocked.Add(ref adaptiveStarts, made.ApproximateStarts);
        TimeSpan took = Stopwatch.GetElapsedTime(t0);
        foreach (string follow in made.Estimated.Where(f => reported.Add("estimate:" + f)))
        {
            AdaptiveLog?.Invoke($"Pulse: follow \"{follow}\" is not measured yet: its level is estimated from the part played, so what it drives may be off until it is.");
        }

        if (put == ApproximatePut.Taken && keep) toCheck.Enqueue((a.Block, from, end, made, options.PreRollBars));
        if (!state.FirstDone && put == ApproximatePut.Taken)
        {
            string checkNote = options.StayApproximate ? " (pulse.mode quick: not checked)" : " until it is checked";
            AdaptiveLog?.Invoke(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Pulse: quick start at {Clock(from)} ({options.PreRollBars} bars lead). This playback is an approximation{checkNote}."));
            Volatile.Write(ref firstUnitTicks, Stopwatch.GetTimestamp() - state.Since);   // from the moment the worker saw the seek (the grace is in it)
        }

        state.FirstDone = true;
        AdaptiveLog?.Invoke($"adaptive: {a.Block} [{from}, {end}) {put} in {took.TotalMilliseconds:0} ms, {made.RenderedFrames} frames computed, {made.BlocksMade} block ranges, "
            + $"{made.ApproximateStarts} fresh starts, {made.Refused.Count} left silent");
        if (put == ApproximatePut.Taken && held is not null)
        {
            state.Tail = held;
            state.TailFloat = heldF;
            state.TailStart = from + head;
            state.TailEnd = end;
        }
        else
        {
            state.Tail = null;
        }

        return true;
    }

    // m:ss of a frame
    private static string Clock(long frame) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{frame / 44100 / 60}:{frame / 44100 % 60:00}");

    // a check starts only when every ring has bars to spare
    private bool CheckMayRun(Attachment[] now)
    {
        if (toCheck.IsEmpty) return false;
        foreach (Attachment a in now)
        {
            if (a.Owner is not null && !a.Failed && a.Input.TryCursor(a.Input.SeekGeneration, out long next, out long buffered)
                && next < a.Input.Length && buffered < 2L * store.BarFrames) return false;
        }

        return true;
    }

    // one played unit against the exact sound, when its keys are worked out
    private void CheckOne()
    {
        if (Volatile.Read(ref closing) != 0 || planner is not IApproximatePlanner approximate || !toCheck.TryPeek(out var waiting)) return;
        (string block, long from, long to, ApproximateResult made, int lead) = waiting;
        IReadOnlyList<QuickDeviation> found;
        try
        {
            if (!approximate.IsWarm(block, from, to)) return;
            EnterPlanner(null);
            try
            {
                found = approximate.CheckApproximate(block, made, from, to, adaptiveStop.Token);
            }
            finally
            {
                LeavePlanner();
            }
        }
        catch (OperationCanceledException)
        {
            return;   // the jobs are being disposed
        }
        catch (Exception e)   // as a unit: a check that fails is told and dropped, it never takes the thread (and the process) with it
        {
            toCheck.TryDequeue(out _);
            AdaptiveLog?.Invoke($"Pulse: the quick start at {Clock(from)} could not be checked: {e.Message}");
            return;
        }

        toCheck.TryDequeue(out _);
        long first = (from / store.BarFrames) + 1, last = ((to - 1) / store.BarFrames) + 1;
        if (found.Count == 0)
        {
            AdaptiveLog?.Invoke(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Pulse: checked, equal to Build, bars {first}-{last}."));
        }
        else
        {
            Interlocked.Increment(ref differentUnits);
            static string Db(int d) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{20 * Math.Log10(Math.Max(1, d) / 32768.0):0} dB");
            // the blocks that are off the most (the master is the sum of what is heard, not a place to look)
            string most = string.Join(", ", found.Where(d => d.Type != "master").OrderByDescending(d => d.Largest).Take(5).Select(d => $"\"{d.Block}\" ({d.Type}, {Db(d.Largest)})"));
            int largest = found.Max(d => d.Largest);
            string starts = string.Join(", ", found.Where(d => d.Cause).Select(d => $"\"{d.Block}\" ({d.Type})"));
            AdaptiveLog?.Invoke(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"Pulse: this playback was an approximation. Bars {first}-{last} differ from Build, largest {Db(largest)} of full scale ({lead} bars lead). "
                + $"{found.Count} blocks differ, most in: {most}. The difference starts in: {starts}."));
            foreach (QuickDeviation d in found.Where(d => d.Cause && reported.Add(d.Block))) AdaptiveLog?.Invoke(d.ToString());
        }

        Interlocked.Increment(ref checkedUnits);
    }

    // the held tail is put in as it is (no unit follows it): a hand-over at its end is a segment boundary
    private static void Flush(SegmentInput input, int epoch, AdaptiveState state)
    {
        if (state.Tail is null) return;
        if (input.FlushHeld(epoch)) state.Tail = null;
    }

    // a straight (equal-gain) fade over the tail's length. The two units hold the same stretch of the same song and are mostly the same samples: an equal-power fade would
    // raise such a stretch by up to 3 dB, this one leaves equal samples as they are. Whole numbers only, so every machine gets the same frames
    // the same blend over floats (a float song): the tail and the new frames in double, one rounding to float
    internal static void Blend(float[][] tail, float[][] frames)
    {
        int n = Math.Min(tail[0].Length, frames[0].Length);
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < n; i++) frames[c][i] = (float)(tail[c][i] + (((double)frames[c][i] - tail[c][i]) * (i + 1) / (n + 1)));
        }
    }

    internal static void Blend(short[][] tail, short[][] frames)
    {
        int n = Math.Min(tail[0].Length, frames[0].Length);
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < n; i++) frames[c][i] = (short)(tail[c][i] + ((long)(frames[c][i] - tail[c][i]) * (i + 1) / (n + 1)));
        }
    }

    // the end of the store's segment that holds a frame
    private long SegmentEnd(long frame)
    {
        SegmentRange span = store.Aligned(frame, frame + 1);
        foreach (SegmentRange seg in store.Cover(span.Start, span.End))
        {
            if (seg.End > frame) return seg.End;
        }

        return span.End;
    }

    // the same without waiting: the first time on a cold song the question itself takes many seconds (every block is looked at), and playing must not stand still for it.
    // It is asked on a thread of its own; until it answers the segment counts as not ready
    private bool ExactReadyNow(string block, long frame, AdaptiveState state)
    {
        if (state.Asked is { IsCompleted: true } done)
        {
            state.Asked = null;
            if (done.IsCompletedSuccessfully && done.Result && state.AskedAt == frame) return true;
        }

        if (state.Asked is null)
        {
            state.AskedAt = frame;
            state.Asked = Task.Run(() => Volatile.Read(ref closing) == 0 && ExactReady(block, frame));
        }

        // a warm answer comes at once: wait a moment for it, so a ready segment is not approximated
        if (!state.Asked.Wait(20)) return false;
        bool ready = state.Asked.IsCompletedSuccessfully && state.Asked.Result;
        state.Asked = null;
        return ready;
    }

    // whether the exact segment that holds a frame is in the store: only when its chains are worked out (asking for the key then starts no state pass)
    private bool ExactReady(string block, long frame)
    {
        if (planner is not IApproximatePlanner approximate || !ExactStart.IsCompleted) return false;
        try
        {
            SegmentRange span = store.Aligned(frame, frame + 1);
            foreach (SegmentRange seg in store.Cover(span.Start, span.End))
            {
                if (seg.End <= frame) continue;
                if (!approximate.IsWarm(block, seg.Start, seg.End)) return false;
                string key = KeyOf(block, seg.Start, seg.End, null);
                return store.Missing(key, seg.Start, seg.End).Count == 0;
            }

            return false;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or OperationCanceledException)
        {
            return false;
        }
    }
}
