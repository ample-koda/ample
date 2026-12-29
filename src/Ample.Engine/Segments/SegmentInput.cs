using System.Diagnostics;

namespace Ample.Engine.Segments;

/// <summary>What one <see cref="SegmentInput.Feed"/> call did.</summary>
public enum SegmentFeed
{
    /// <summary>At least one exact segment was copied into the ring.</summary>
    Filled,

    /// <summary>The ring has no room for the next segment.</summary>
    Full,

    /// <summary>The next frames are not held as exact segments: see <see cref="SegmentInput.MissingStart"/>; nothing was invented.</summary>
    Missing,

    /// <summary>The end of the take is in the ring.</summary>
    End,
}

/// <summary>
/// When a <see cref="SegmentInput"/> starts to deliver after a seek or a cold start (plan/pulse/segments-on-demand.md, priming). The input holds playback
/// until the ready-ahead frames cover what the producer will fall short of over <see cref="HorizonSeconds"/> at the rate it has shown since the seek, or
/// the ring is full, or the end of the take is in the ring, or <see cref="MaxWaitSeconds"/> passed. A warm seek (a window already there) starts at once.
/// </summary>
/// <param name="SampleRate">The frames per second of real time (what playback consumes).</param>
/// <param name="HorizonSeconds">The stretch of playing after the start that the ready-ahead has to carry.</param>
/// <param name="MaxWaitSeconds">The longest wait from the seek; after it playback starts with what there is.</param>
/// <param name="Margin">The production rate counts only at this fraction of what was measured (1.25: a producer must show 25% over real time to need no lead).</param>
/// <param name="MinMeasureSeconds">The rate is believed only after this long between the first and the latest published frames.</param>
public sealed record SegmentPriming(int SampleRate = 44100, double HorizonSeconds = 15, double MaxWaitSeconds = 8, double Margin = 1.25, double MinMeasureSeconds = 0.5)
{
    /// <summary>Gets the rule that starts at the first frame (no priming).</summary>
    public static SegmentPriming Off { get; } = new(MaxWaitSeconds: 0);

    /// <summary>Gets the default rule.</summary>
    public static SegmentPriming Default { get; } = new();
}

/// <summary>
/// A branch bottom that plays a block's take from exact segments of a <see cref="SegmentStore"/> (plan/pulse/segments-on-demand.md 5.1, layer 2).
/// The take is cut into windows of <c>windowBars</c> bars on the bar grid; a window is the range the segment planner is asked for (its canonical cover is
/// the same on both sides). A worker calls <see cref="Feed"/> (it reads the store, takes its lock, may touch the disk tier) and copies exact frames into a
/// ring; the audio thread calls <see cref="Pull"/>, which only reads the ring: no lock, no allocation. Frames that are not there are never made up:
/// <see cref="Pull"/> gives fewer frames than asked and counts what is missing in <see cref="Underruns"/>; whether silence is played for them is the caller's
/// choice, and silence it plays is not audio of this take. A <see cref="Seek"/> makes every frame of the old place unreadable at once.
/// </summary>
public sealed class SegmentInput
{
    private readonly SegmentStore store;
    private readonly Func<long, long, Func<bool>, string> keyOf;
    private long length;   // shortened once by CutAt (the tail of the master)
    private readonly long windowFrames;
    private readonly int mask;
    private readonly short[][] ring;
    private readonly float[][]? ringF;   // ample 3: the same frames as floats (null for a 16-bit song)
    private readonly Func<long, long, float[][]?>? floatSource;
    private float[][]? heldTailF;

    // written by the worker (Feed), read by the audio thread
    private long writeFrame;
    private long ringStart;
    private int ringEpoch;
    private volatile MissingWindow? missing;   // one object: the frames and the place they belong to are never seen apart

    // written by the audio thread, read by the worker
    private long readFrame;
    private int readEpoch;

    // written by any thread (Seek)
    private int seeksBegun;   // raised before the target is written, seekEpoch after it: they differ while a seek is on its way
    private long seekTarget;
    private int seekEpoch;

    private int feederEpoch;
    private long blockedAt = -1, blockedEnd;   // worker only: the segment that did not fit when the next frame was `blockedAt` (its cover depends on that frame alone)
    private long underruns;

    // Adaptive Live (approximate frames): the ring has one writer at a time, taken under ringLock for the moment of a copy (never while a key is worked out); the spans say which
    // frames of the current place were put in as approximate, so the audio thread can count them as it reads them
    private readonly object ringLock = new();
    private const int Spans = 64;
    private readonly long[] spanFrom = new long[Spans], spanTo = new long[Spans];
    private int spanCount;
    private bool lastWriteApproximate;
    private short[][]? heldTail;   // approximate frames [heldStart, heldEnd) that are not in the ring: the next approximate unit blends into them, or the exact segments take over after them
    private long heldStart, heldEnd;
    private long approximateWritten, approximatePlayed, handOvers;
    // priming (plan/pulse/segments-on-demand.md): whoever writes the ring (the feeder, or Adaptive Live) decides under ringLock and publishes primedEpoch;
    // the audio thread only compares. The prime* fields below are touched under ringLock only
    private readonly SegmentPriming priming;
    private readonly Func<double> clock;
    private double seekTime;                 // written by Seek, read by the audio thread (a double is written atomically on 64 bit)
    private int primedEpoch;                 // written under ringLock, read by the audio thread
    private readonly TaskCompletionSource firstPrimed = new(TaskCreationOptions.RunContinuationsAsynchronously);   // the first start that was decided (never on the audio thread)
    private int startedEpoch;                // audio thread only: the place that started to deliver
    private int playingEpoch;                // written by the audio thread: the place whose pulls were all served since its last short one (0: none)
    private long heldFrames;                 // frames asked while the start was held
    private int primeEpoch;                  // the place the rate below belongs to
    private long primeFirstFrame = -1;
    private double primeFirstTime;
    private long primedAheadFrames;          // the frames ready when the start was decided, for the report
    private double primedRate;               // the frames per second the start was decided on (0: not measured)
    private long ceilingWrite = -1;          // the write position at which a producer of the place ceilingEpoch last stopped for lack of room or lead (under ringLock)
    private int ceilingEpoch;
    private readonly long reserveFrames;

    /// <summary>Initializes a new instance of the <see cref="SegmentInput"/> class.</summary>
    /// <param name="store">The exact segments.</param>
    /// <param name="keyOf">The content key of the segment <c>[start, end)</c> of this block (for example <c>SegmentPlanner.SegKey</c> of the block).</param>
    /// <param name="length">The take's length in frames.</param>
    /// <param name="windowBars">The size of a window in bars (a power of two, at most the store's largest segment).</param>
    /// <param name="priming">When to start after a seek (null: <see cref="SegmentPriming.Default"/>).</param>
    /// <param name="clock">The seconds of a monotonic clock (null: the monotonic clock); a test passes a fake one.</param>
    public SegmentInput(SegmentStore store, Func<long, long, string> keyOf, long length, int windowBars = 4, SegmentPriming? priming = null, Func<double>? clock = null)
        : this(store, Wrap(keyOf), length, windowBars, priming, clock, 0)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SegmentInput"/> class with a key function that can stop early.</summary>
    /// <param name="store">The exact segments.</param>
    /// <param name="keyOf">The content key of the segment <c>[start, end)</c>; it is given a function that turns true when a <see cref="Seek"/> made the question obsolete,
    /// and may throw <see cref="OperationCanceledException"/> then (a state pass that works out a key can take seconds).</param>
    /// <param name="length">The take's length in frames.</param>
    /// <param name="windowBars">The size of a window in bars (a power of two, at most the store's largest segment).</param>
    /// <param name="priming">When to start after a seek (null: <see cref="SegmentPriming.Default"/>).</param>
    /// <param name="clock">The seconds of a monotonic clock (null: the monotonic clock); a test passes a fake one.</param>
    /// <param name="reserveFrames">The frames that must fit ahead of the audio thread besides a window (the reserve of <c>pulse.buffer</c>): the ring is made large
    /// enough, and Adaptive Live leads at least this far, so the reserve can be reached (0: two windows, the lead in bars).</param>
    /// <param name="floatSource">The float frames of the segment <c>[start, end)</c> of a float take (ample 3), or null when the take is 16 bit.</param>
    public SegmentInput(
        SegmentStore store, Func<long, long, Func<bool>, string> keyOf, long length, int windowBars = 4, SegmentPriming? priming = null, Func<double>? clock = null,
        long reserveFrames = 0, Func<long, long, float[][]?>? floatSource = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(keyOf);
        if (windowBars < 1 || (windowBars & (windowBars - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(windowBars), "a power of two");
        this.store = store;
        this.keyOf = keyOf;
        this.length = length;
        this.priming = priming ?? SegmentPriming.Default;
        this.clock = clock ?? MonotonicSeconds;
        windowFrames = windowBars * store.BarFrames;
        int capacity = 1;
        this.reserveFrames = Math.Max(0, reserveFrames);
        while (capacity < 2 * windowFrames || capacity < windowFrames + this.reserveFrames) capacity <<= 1;   // pre-allocated once: two windows, or the reserve and a window
        mask = capacity - 1;
        ring = [new short[capacity], new short[capacity]];
        if (floatSource is not null) ringF = [new float[capacity], new float[capacity]];
        this.floatSource = floatSource;
        Interlocked.Exchange(ref seeksBegun, 1);
        Interlocked.Exchange(ref seekEpoch, 1);   // epoch 0 is "no place yet"
    }

    private static readonly double SecondsPerTick = 1.0 / Stopwatch.Frequency;

    private static double MonotonicSeconds() => Stopwatch.GetTimestamp() * SecondsPerTick;

    private static Func<long, long, Func<bool>, string> Wrap(Func<long, long, string> keyOf)
    {
        ArgumentNullException.ThrowIfNull(keyOf);
        return (a, b, _) => keyOf(a, b);
    }

    /// <summary>Gets the frames that were put in the ring as approximate (Adaptive Live; always 0 in exact mode).</summary>
    public long ApproximateWritten => Interlocked.Read(ref approximateWritten);

    /// <summary>Gets the approximate frames the audio thread read (counted by <see cref="Pull"/>; 0 in exact mode).</summary>
    public long ApproximatePlayed => Interlocked.Read(ref approximatePlayed);

    /// <summary>Gets how many times the exact segments took over from approximate frames.</summary>
    public long HandOvers => Interlocked.Read(ref handOvers);

    /// <summary>Occurs when exact frames follow approximate ones in the ring (the frame where the exact ones start); raised on the feeder thread, outside the ring's lock.</summary>
    public event Action<long>? HandedOver;

    /// <summary>Gets the length of the take in frames.</summary>
    public long Length => Interlocked.Read(ref length);

    /// <summary>Ends the take at <paramref name="end"/> when that is earlier (the master's tail is cut where it is quiet): frames from there on are not played. Any thread.</summary>
    /// <param name="end">The new end in frames.</param>
    public void CutAt(long end)
    {
        long now = Interlocked.Read(ref length);
        while (end < now && Interlocked.CompareExchange(ref length, Math.Max(0, end), now) is long seen && seen != now) now = seen;
    }

    /// <summary>Gets the frame the next <see cref="Pull"/> reads from.</summary>
    public long Position => Volatile.Read(ref readFrame);

    /// <summary>Gets the place it plays: after a <see cref="Seek"/> the frame that was asked for, until its first frames are there (<see cref="Position"/> is the old place till then).</summary>
    public long Place => Volatile.Read(ref readEpoch) == Volatile.Read(ref seekEpoch) ? Volatile.Read(ref readFrame) : Volatile.Read(ref seekTarget);

    internal long Written => Volatile.Read(ref writeFrame);

    /// <summary>Gets the frames that were asked of <see cref="Pull"/> and were not there (not audio; the caller decides what it plays instead).</summary>
    public long Underruns => Volatile.Read(ref underruns);

    /// <summary>Gets the number of the current place: it changes with every <see cref="Seek"/>, so work asked for an older place can tell it is not wanted any more.</summary>
    public int SeekGeneration => Volatile.Read(ref seekEpoch);

    /// <summary>Gets the first frame of the window that is not held as exact segments, or -1 when nothing is missing.</summary>
    public long MissingStart => missing?.Start ?? -1;

    /// <summary>Gets the end of the missing window (clamped to the take's length), or -1.</summary>
    public long MissingEnd => missing?.End ?? -1;

    /// <summary>Gets the missing window with the place it was found for, or null. After a seek this is the window of the old place until the next <see cref="Feed"/>.</summary>
    internal MissingWindow? Missing => missing;

    /// <summary>Gets the frames in the ring that the audio thread has not read yet (0 while a seek waits for its first frames).</summary>
    public long BufferedFrames
    {
        get
        {
            int epoch = Volatile.Read(ref ringEpoch);
            if (epoch == 0 || epoch != Volatile.Read(ref seekEpoch)) return 0;
            long from = Volatile.Read(ref readEpoch) == epoch ? Volatile.Read(ref readFrame) : Volatile.Read(ref ringStart);
            return Math.Max(0, Volatile.Read(ref writeFrame) - from);
        }
    }

    /// <summary>Gets the frames the audio thread was asked for and held back while waiting for the start (not gaps: nothing had started yet).</summary>
    public long HeldFrames => Volatile.Read(ref heldFrames);

    /// <summary>Gets a value indicating whether the feeder has decided that the current place may start (the wait cap can start it earlier).</summary>
    public bool Primed => Volatile.Read(ref primedEpoch) == Volatile.Read(ref seekEpoch);

    /// <summary>Gets a task that ends when the feeder first decided that enough is ready to start: work that can wait (the measures of the follows) starts after it.</summary>
    public Task FirstPrimed => firstPrimed.Task;

    /// <summary>Gets the frames that were ready when the last start was decided.</summary>
    public long PrimedAheadFrames => Volatile.Read(ref primedAheadFrames);

    /// <summary>Gets the production rate (frames per wall second) that the last start was decided on; 0 when it was not measured (a whole window was there).</summary>
    public double PrimedRate => Volatile.Read(ref primedRate);

    /// <summary>
    /// Gets a value indicating whether every producer of the current place stopped for lack of room (a full ring) or because its lead is reached, and nothing was
    /// written since: waiting brings no more frames until some are played. A reserve larger than this can never be reached.
    /// </summary>
    public bool Saturated
    {
        get
        {
            int epoch = Volatile.Read(ref seekEpoch);
            return Volatile.Read(ref ceilingEpoch) == epoch && Volatile.Read(ref ringEpoch) == epoch && Volatile.Read(ref ceilingWrite) == Volatile.Read(ref writeFrame);
        }
    }

    /// <summary>Gets a value indicating whether the current place is being played: a pull gave frames and none fell short since (false again after a seek or a gap).</summary>
    public bool Playing
    {
        get
        {
            int playing = Volatile.Read(ref playingEpoch);
            return playing != 0 && playing == Volatile.Read(ref seekEpoch);
        }
    }

    /// <summary>Gets the frames the ring holds ahead besides a window, which Adaptive Live leads at least (the reserve of <c>pulse.buffer</c>; 0: none).</summary>
    public long ReserveFrames => reserveFrames;

    /// <summary>Adaptive Live: the producer stops because the frames ahead reach its lead (it writes again when some are played).</summary>
    /// <param name="epoch">The place.</param>
    public void LeadReached(int epoch)
    {
        lock (ringLock)
        {
            if (Volatile.Read(ref seekEpoch) != epoch || Volatile.Read(ref feederEpoch) != epoch) return;
            AtCeiling();
            Prime(SegmentFeed.Full, 0);   // as a full ring: waiting brings nothing more
        }
    }

    // under the ring's lock: a producer of the current place stops until frames are played. A write after it moves writeFrame, which ends the state
    private void AtCeiling()
    {
        int epoch = feederEpoch;
        if (epoch == 0 || Volatile.Read(ref seekEpoch) != epoch) return;
        Volatile.Write(ref ceilingWrite, Volatile.Read(ref writeFrame));
        Volatile.Write(ref ceilingEpoch, epoch);
    }

    /// <summary>Gets the frames of one window (what the feeder asks for at a time).</summary>
    public long WindowFrames => windowFrames;

    /// <summary>Gets a value indicating whether the ring already holds the rest of the take from the current place on.</summary>
    public bool FedToEnd => Volatile.Read(ref ringEpoch) == Volatile.Read(ref seekEpoch) && Volatile.Read(ref ringEpoch) != 0 && Volatile.Read(ref writeFrame) >= length;

    /// <summary>Gets a value indicating whether the end of the take was read.</summary>
    public bool Finished => Volatile.Read(ref readFrame) >= length && Volatile.Read(ref readEpoch) == Volatile.Read(ref ringEpoch) && Volatile.Read(ref ringEpoch) != 0;

    /// <summary>Gets or sets a seam for tests: called in a seek after its target is written and before its epoch is raised.</summary>
    internal Action? BeforeSeekIsVisible { get; set; }

    /// <summary>Moves the play position: frames of the old place are unreadable from this call on, new ones come as the worker feeds them. Any thread.</summary>
    /// <param name="frame">The frame to play from (0 to the take's length).</param>
    public void Seek(long frame)
    {
        Interlocked.Increment(ref seeksBegun);
        Volatile.Write(ref seekTarget, Math.Clamp(frame, 0, length));
        Volatile.Write(ref seekTime, clock());   // before the new epoch is visible: a Pull that sees the epoch sees this time
        BeforeSeekIsVisible?.Invoke();
        Interlocked.Increment(ref seekEpoch);
    }

    /// <summary>Audio thread: copies the frames that are there, in order, and returns how many (0 while a seek waits for its first frames). Never pads, never allocates.</summary>
    /// <param name="left">The left channel; only the first returned frames are written.</param>
    /// <param name="right">The right channel, as long as <paramref name="left"/>.</param>
    /// <returns>The frames copied (fewer than asked when the rest is not held or the take ended).</returns>
    public int Pull(Span<short> left, Span<short> right)
    {
        int asked = Math.Min(left.Length, right.Length);
        if (!PullBegin(asked, out int epoch, out long at, out int n)) return 0;
        for (int i = 0; i < n; i++)
        {
            int slot = (int)((at + i) & mask);
            left[i] = ring[0][slot];
            right[i] = ring[1][slot];
        }

        return PullEnd(asked, epoch, at, n);
    }

    /// <summary>Gets a value indicating whether the input keeps floats too (ample 3): <see cref="PullFloat"/> then gives the samples of Build's float take.</summary>
    public bool HasFloat => ringF is not null;

    /// <summary>Audio thread: as <see cref="Pull(Span{short}, Span{short})"/>, but the floats. Only for an input made with floats.</summary>
    /// <param name="left">The left channel; only the first returned frames are written.</param>
    /// <param name="right">The right channel, as long as <paramref name="left"/>.</param>
    /// <returns>The frames copied.</returns>
    public int PullFloat(Span<float> left, Span<float> right)
    {
        float[][] floats = ringF ?? throw new InvalidOperationException("this input keeps no floats");
        int asked = Math.Min(left.Length, right.Length);
        if (!PullBegin(asked, out int epoch, out long at, out int n)) return 0;
        for (int i = 0; i < n; i++)
        {
            int slot = (int)((at + i) & mask);
            left[i] = floats[0][slot];
            right[i] = floats[1][slot];
        }

        return PullEnd(asked, epoch, at, n);
    }

    // the part of a pull before the copy: the place, the start rule, and how many frames are there
    private bool PullBegin(int asked, out int epoch, out long at, out int n)
    {
        at = 0;
        n = 0;
        epoch = Volatile.Read(ref ringEpoch);
        if (epoch != Volatile.Read(ref seekEpoch) || epoch == 0)
        {
            Interlocked.Add(ref underruns, asked);
            return false;   // a seek is waiting for its first frames: the old ones are not played
        }

        if (startedEpoch != epoch)
        {
            // priming: the feeder says when enough is ready (one int to compare); a late start is the wait cap, which only reads the clock
            if (Volatile.Read(ref primedEpoch) != epoch && clock() - Volatile.Read(ref seekTime) < priming.MaxWaitSeconds)
            {
                Interlocked.Add(ref heldFrames, asked);   // not yet started: waiting is not a gap
                return false;
            }

            startedEpoch = epoch;
        }

        if (epoch != readEpoch)
        {
            readFrame = Volatile.Read(ref ringStart);
            Volatile.Write(ref readEpoch, epoch);
        }

        at = readFrame;
        long available = Math.Min(Volatile.Read(ref writeFrame), Interlocked.Read(ref length)) - at;   // the ring can hold frames from before CutAt that lie behind the new end
        n = (int)Math.Min(asked, Math.Max(0, available));
        return true;
    }

    // the part after the copy: a seek during it voids the copy, the read position moves, the shortage is counted
    private int PullEnd(int asked, int epoch, long at, int n)
    {
        if (Volatile.Read(ref ringEpoch) != epoch || Volatile.Read(ref seekEpoch) != epoch) n = 0;   // a seek began while copying: what was copied may be new frames
        if (n > 0) CountApproximate(at, at + n);
        Volatile.Write(ref readFrame, at + n);
        long wanted = Math.Min(asked, Math.Max(0, length - at));   // asking past the end of the take is not a shortage
        if (n < wanted) Interlocked.Add(ref underruns, wanted - n);
        if (n < wanted) Volatile.Write(ref playingEpoch, 0);   // a gap: the reserve is built again
        else if (n > 0) Volatile.Write(ref playingEpoch, epoch);
        return n;
    }

    // the audio thread: how many of the frames [from, to) were put in as approximate (a fixed array, no allocation, no lock)
    private void CountApproximate(long from, long to)
    {
        int count = Volatile.Read(ref spanCount);
        if (count == 0) return;
        long sum = 0;
        for (int i = Math.Max(0, count - Spans); i < count; i++)
        {
            long lo = Math.Max(from, Volatile.Read(ref spanFrom[i % Spans])), hi = Math.Min(to, Volatile.Read(ref spanTo[i % Spans]));
            if (hi > lo) sum += hi - lo;
        }

        if (sum > 0) Interlocked.Add(ref approximatePlayed, sum);
    }

    // the new place is taken over by the ring: from here the audio thread can read it. Under the ring's lock; false when another seek came in
    private bool Adopt(int epoch)
    {
        lock (ringLock)
        {
            if (Volatile.Read(ref feederEpoch) == epoch) return true;
            long target = Volatile.Read(ref seekTarget);
            // a seek that wrote its target and has not raised the epoch yet: its place belongs to the epoch that comes, or it would be played twice
            if (Volatile.Read(ref seeksBegun) != epoch || Volatile.Read(ref seekEpoch) != epoch) return false;
            missing = null;
            ringStart = target;
            Volatile.Write(ref spanCount, 0);
            lastWriteApproximate = false;
            heldTail = null;
            heldTailF = null;
            Volatile.Write(ref writeFrame, target);
            Volatile.Write(ref feederEpoch, epoch);
            Volatile.Write(ref ringEpoch, epoch);   // last: the audio thread adopts the new start only after this
            return true;
        }
    }

    /// <summary>Gets the place Adaptive Live works for: the frame the current seek asked for.</summary>
    public long SeekFrame => Volatile.Read(ref seekTarget);

    /// <summary>
    /// Adaptive Live: where the approximate frames of a place go on, and how much of the ring is unread. False when the place is not the current one any more.
    /// </summary>
    /// <param name="epoch">The place (<see cref="SeekGeneration"/> when the work began).</param>
    /// <param name="next">The first frame no one has put in the ring (the seek's frame while nothing was).</param>
    /// <param name="buffered">The frames in the ring the audio thread has not read.</param>
    /// <returns>True when <paramref name="epoch"/> is current.</returns>
    public bool TryCursor(int epoch, out long next, out long buffered)
    {
        next = 0;
        buffered = 0;
        lock (ringLock)
        {
            if (Volatile.Read(ref seekEpoch) != epoch) return false;
            if (Volatile.Read(ref feederEpoch) != epoch && !Adopt(epoch)) return false;   // the place is taken over here when the feeder is busy with a key
            next = Volatile.Read(ref writeFrame);
            long from = Volatile.Read(ref readEpoch) == epoch ? Volatile.Read(ref readFrame) : ringStart;
            buffered = Math.Max(0, next - from);
            return true;
        }
    }

    /// <summary>
    /// Adaptive Live: puts approximate frames in the ring, marked. They are taken only when they start at or before the first frame nobody has put in the ring (no gap), and the frames
    /// of them that the ring holds already (exact ones that came meanwhile) are left as they are. Exact frames never wait for these: <see cref="Feed"/> goes on after them.
    /// </summary>
    /// <param name="epoch">The place the frames were made for.</param>
    /// <param name="start">The take frame of the first frame.</param>
    /// <param name="frames">Two channels.</param>
    /// <returns>Taken, or the reason they were not.</returns>
    /// <param name="tail">Approximate frames that follow <paramref name="frames"/> and are held back, not put in the ring: the next unit blends into them, or the exact segments
    /// that come next take them over as they are (so the exact frames start at a segment boundary); null for none.</param>
    /// <param name="framesPerSecond">The frames of this unit per wall second it took to make them (its pre-roll included), or 0 when not known. The start rule takes
    /// it as the producer's rate, so a unit made fast enough starts the place with its own frames instead of after the measuring time.</param>
    /// <param name="floatFrames">The same frames as floats (a float take, ample 3), or null.</param>
    /// <param name="floatTail">The same tail as floats, or null.</param>
    public ApproximatePut PutApproximate(
        int epoch, long start, short[][] frames, short[][]? tail = null, double framesPerSecond = 0, float[][]? floatFrames = null, float[][]? floatTail = null)
    {
        ArgumentNullException.ThrowIfNull(frames);
        lock (ringLock)
        {
            if (Volatile.Read(ref seekEpoch) != epoch) return ApproximatePut.Stale;
            if (Volatile.Read(ref feederEpoch) != epoch && !Adopt(epoch)) return ApproximatePut.Stale;
            long at = Volatile.Read(ref writeFrame), end = Math.Min(length, start + frames[0].Length);
            if (start > at) return ApproximatePut.Gap;
            if (end <= at) return ApproximatePut.Covered;
            long readAt = Volatile.Read(ref readEpoch) == epoch ? Volatile.Read(ref readFrame) : ringStart;
            if (end - readAt > mask + 1)
            {
                AtCeiling();
                Prime(SegmentFeed.Full, 0);   // a full ring leaves nothing more to wait for
                return ApproximatePut.Full;
            }
            for (long f = at; f < end; f++)
            {
                int slot = (int)(f & mask);
                ring[0][slot] = frames[0][f - start];
                ring[1][slot] = frames[frames.Length > 1 ? 1 : 0][f - start];
                if (ringF is not null)
                {
                    ringF[0][slot] = floatFrames is null ? frames[0][f - start] / 32768f : floatFrames[0][f - start];
                    ringF[1][slot] = floatFrames is null ? frames[frames.Length > 1 ? 1 : 0][f - start] / 32768f : floatFrames[floatFrames.Length > 1 ? 1 : 0][f - start];
                }
            }

            int index = Volatile.Read(ref spanCount);
            Volatile.Write(ref spanFrom[index % Spans], at);
            Volatile.Write(ref spanTo[index % Spans], end);
            Volatile.Write(ref spanCount, index + 1);
            lastWriteApproximate = true;
            Interlocked.Add(ref approximateWritten, end - at);
            Volatile.Write(ref writeFrame, end);
            heldTail = tail is { Length: > 0 } && tail[0].Length > 0 ? tail : null;
            heldTailF = heldTail is null ? null : floatTail;
            heldStart = end;
            heldEnd = end + (heldTail?[0].Length ?? 0);
            Prime(end >= length && heldTail is null ? SegmentFeed.End : SegmentFeed.Filled, framesPerSecond);   // pulse.mode quick: nothing else decides the start
            return ApproximatePut.Taken;
        }
    }

    /// <summary>Adaptive Live: puts the held tail in the ring as it is (no unit follows it). False when the ring has no room; nothing to do is true.</summary>
    /// <param name="epoch">The place.</param>
    /// <returns>True when there is nothing held any more.</returns>
    public bool FlushHeld(int epoch)
    {
        lock (ringLock)
        {
            if (Volatile.Read(ref seekEpoch) != epoch || Volatile.Read(ref feederEpoch) != epoch) return true;
            return heldTail is null || (Volatile.Read(ref writeFrame) == heldStart ? FlushHeld() : DropHeld());
        }
    }

    private bool DropHeld()
    {
        heldTail = null;   // the frames before it are not the ones it follows
        heldTailF = null;
        return true;
    }

    // under the ring's lock: the held tail goes in the ring
    private bool FlushHeld()
    {
        if (heldTail is not { } tail) return true;
        int epoch = Volatile.Read(ref feederEpoch);
        long readAt = Volatile.Read(ref readEpoch) == epoch ? Volatile.Read(ref readFrame) : ringStart;
        if (heldEnd - readAt > mask + 1) return false;
        for (long f = heldStart; f < heldEnd; f++)
        {
            int slot = (int)(f & mask);
            ring[0][slot] = tail[0][f - heldStart];
            ring[1][slot] = tail[1][f - heldStart];
            if (ringF is not null)
            {
                ringF[0][slot] = heldTailF is null ? tail[0][f - heldStart] / 32768f : heldTailF[0][f - heldStart];
                ringF[1][slot] = heldTailF is null ? tail[1][f - heldStart] / 32768f : heldTailF[1][f - heldStart];
            }
        }

        int index = Volatile.Read(ref spanCount);
        Volatile.Write(ref spanFrom[index % Spans], heldStart);
        Volatile.Write(ref spanTo[index % Spans], heldEnd);
        Volatile.Write(ref spanCount, index + 1);
        lastWriteApproximate = true;
        Interlocked.Add(ref approximateWritten, heldEnd - heldStart);
        Volatile.Write(ref writeFrame, heldEnd);
        heldTail = null;
        heldTailF = null;
        Prime(SegmentFeed.Filled, 0);
        return true;
    }

    // worker: where the audio thread reads from; a place it has not adopted yet is read from its start. Only grows, so an older value only says "full" too early
    private long ReadAt(int epoch) => Volatile.Read(ref readEpoch) == epoch ? Volatile.Read(ref readFrame) : ringStart;

    // the feed itself (Feed adds the start rule): copies the next exact segments into the ring
    private SegmentFeed FeedUnprimed()
    {
        int current = Volatile.Read(ref seekEpoch);
        if (current == feederEpoch && Volatile.Read(ref writeFrame) == blockedAt && blockedEnd - ReadAt(current) > mask + 1) return SegmentFeed.Full;   // still no room: no cover list, no key, no read
        return FeedCore();
    }

    /// <summary>Worker thread: copies the next exact segments into the ring and decides when playback may start. One worker at a time; takes the store's lock and may read the disk tier.</summary>
    /// <returns>What happened.</returns>
    public SegmentFeed Feed()
    {
        SegmentFeed result = FeedUnprimed();
        lock (ringLock)
        {
            if (result == SegmentFeed.Full) AtCeiling();
            Prime(result, 0);
        }

        return result;
    }

    /// <summary>
    /// The start rule. Called under the ring's lock after every feed and every put of approximate frames (Adaptive Live; in <c>pulse.mode quick</c> those are the only
    /// writes). It starts when the ring holds a whole window (a warm seek: the segments were there), or when the end of the take or a full ring leaves nothing more
    /// to wait for, or when the frames ready ahead cover what the producer falls short of over the horizon at its rate: need = horizon * (1 - rate / (real time *
    /// margin)). The rate is what an approximate unit says it was made at, or else the frames made per wall second between the first frames of the place and now,
    /// so the time to the first segment (a state pass) is not counted as a slow rate. The audio thread is not involved.
    /// </summary>
    private void Prime(SegmentFeed result, double unitRate)
    {
        int epoch = feederEpoch;
        if (epoch == 0 || Volatile.Read(ref seekEpoch) != epoch || Volatile.Read(ref primedEpoch) == epoch || Volatile.Read(ref ringEpoch) != epoch) return;
        long written = Volatile.Read(ref writeFrame);
        long ahead = written - ringStart;
        if (ahead <= 0) return;
        double now = clock();
        if (primeEpoch != epoch)
        {
            primeEpoch = epoch;
            primeFirstFrame = written;   // the first instant at which frames of this place exist
            primeFirstTime = now;
        }

        double rate = 0;
        bool start = result is SegmentFeed.End or SegmentFeed.Full || written >= length || ahead >= windowFrames;
        if (!start)
        {
            double elapsed = now - primeFirstTime;
            long made = written - primeFirstFrame;
            if (unitRate > 0) rate = unitRate;   // measured over the whole making of the unit (its pre-roll counts as slow work)
            else if (elapsed >= priming.MinMeasureSeconds && made > 0) rate = made / elapsed;
            if (rate > 0)
            {
                double horizon = Math.Min(priming.HorizonSeconds * priming.SampleRate, length - ringStart);
                double need = horizon * (1 - rate / (priming.SampleRate * priming.Margin));
                start = ahead >= need;
            }
        }

        if (!start) return;
        primedAheadFrames = ahead;
        primedRate = rate;
        Volatile.Write(ref primedEpoch, epoch);
        firstPrimed.TrySetResult();
    }

    // apart from FeedUnprimed so that the closure of Obsolete (allocated on entry) is not made for a full ring
    private SegmentFeed FeedCore()
    {
        int epoch = Volatile.Read(ref seekEpoch);
        if (Volatile.Read(ref feederEpoch) != epoch && !Adopt(epoch)) return SegmentFeed.Filled;   // another seek came in: start over at the next call

        long at = Volatile.Read(ref writeFrame);
        if (at >= length) return SegmentFeed.End;
        long windowStart = at / windowFrames * windowFrames;
        long windowEnd = Math.Min(length, windowStart + windowFrames);
        SegmentRange span = store.Aligned(windowStart, windowEnd);
        bool Obsolete() => Volatile.Read(ref seekEpoch) != epoch;
        bool any = false;
        foreach (SegmentRange seg in store.Cover(span.Start, span.End))
        {
            long segEnd = Math.Min(seg.End, length);
            if (segEnd <= at) continue;
            if (segEnd - ReadAt(epoch) > mask + 1)   // before the key and the read: a full ring costs nothing
            {
                blockedAt = at;
                blockedEnd = segEnd;
                return any ? SegmentFeed.Filled : SegmentFeed.Full;
            }

            lock (ringLock)
            {
                if (heldTail is not null && Volatile.Read(ref writeFrame) == heldStart && seg.End == heldEnd) continue;   // its last frames are the held tail: not asked of the exact path
            }

            string key;
            try
            {
                key = keyOf(seg.Start, seg.End, Obsolete);
            }
            catch (OperationCanceledException) when (Obsolete())
            {
                return SegmentFeed.Filled;   // a seek came while the key was worked out: the next call starts at the new place
            }

            if (!store.TryGet(key, seg.Start, seg.End, out short[][] samples))
            {
                if (Obsolete()) return SegmentFeed.Filled;   // a seek came after the last look at the place: the next call starts at the new one
                missing = new MissingWindow(Math.Max(windowStart, seg.Start), windowEnd, epoch);   // behind the first missing segment is held or not wanted: made from here on
                return any ? SegmentFeed.Filled : SegmentFeed.Missing;
            }

            float[][]? exactFloats = ringF is null ? null : floatSource!(seg.Start, seg.End);   // the exact floats of the same segment (null: widen the 16-bit ones)
            bool handedOver = false;
            long handFrame = 0;
            lock (ringLock)
            {
                if (Volatile.Read(ref seekEpoch) != epoch || Volatile.Read(ref feederEpoch) != epoch) return any ? SegmentFeed.Filled : SegmentFeed.Missing;   // a seek came in
                if (heldTail is not null && Volatile.Read(ref writeFrame) == heldStart && seg.Start == heldEnd && !FlushHeld()) return any ? SegmentFeed.Filled : SegmentFeed.Full;
                at = Volatile.Read(ref writeFrame);   // Adaptive Live may have put frames in the ring while the key was worked out: the exact ones go on after them
                if (segEnd <= at) continue;
                long from = Math.Max(at, seg.Start);
                long readAt = Volatile.Read(ref readEpoch) == epoch ? Volatile.Read(ref readFrame) : ringStart;   // a place the audio thread has not adopted yet is read from its start
                if (segEnd - readAt > mask + 1) return any ? SegmentFeed.Filled : SegmentFeed.Full;
                for (long f = from; f < segEnd; f++)
                {
                    int slot = (int)(f & mask);
                    ring[0][slot] = samples[0][f - seg.Start];
                    ring[1][slot] = samples[samples.Length > 1 ? 1 : 0][f - seg.Start];
                    if (ringF is not null)
                    {
                        ringF[0][slot] = exactFloats is null ? samples[0][f - seg.Start] / 32768f : exactFloats[0][f - seg.Start];
                        ringF[1][slot] = exactFloats is null ? samples[samples.Length > 1 ? 1 : 0][f - seg.Start] / 32768f : exactFloats[exactFloats.Length > 1 ? 1 : 0][f - seg.Start];
                    }
                }

                at = segEnd;
                Volatile.Write(ref writeFrame, at);   // the frames are in the ring before the audio thread can see them
                if (lastWriteApproximate)
                {
                    lastWriteApproximate = false;
                    handedOver = true;
                    handFrame = from;
                    Interlocked.Increment(ref handOvers);
                }
            }

            if (handedOver) HandedOver?.Invoke(handFrame);
            any = true;
        }

        missing = null;
        return any ? SegmentFeed.Filled : SegmentFeed.End;
    }
}

/// <summary>Frames an input needs and does not find in the store.</summary>
/// <param name="Start">The first missing frame.</param>
/// <param name="End">The end of the window.</param>
/// <param name="Epoch">The place they are needed for (<see cref="SegmentInput.SeekGeneration"/>).</param>
internal sealed record MissingWindow(long Start, long End, int Epoch);

/// <summary>What <see cref="SegmentInput.PutApproximate"/> did.</summary>
public enum ApproximatePut
{
    /// <summary>The frames are in the ring.</summary>
    Taken,

    /// <summary>The place is not the current one any more.</summary>
    Stale,

    /// <summary>The frames start after the first frame nobody has put in the ring; nothing was taken.</summary>
    Gap,

    /// <summary>The ring holds these frames already.</summary>
    Covered,

    /// <summary>The ring has no room.</summary>
    Full,
}
