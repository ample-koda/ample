namespace Ample.Audio.Streaming;

/// <summary>
/// The running counts a new twin reads (the turns of an LFO whose rate moves). Until they are worked out as far as the place that is heard, the twin's first
/// buffer walks there itself, which late in a song takes far longer than a buffer lasts: the twin is handed to the audio thread once they are.
/// </summary>
public sealed class PlacesAhead
{
    // every count that a live reader reads, kept weakly, with where its take sits: what a jump asks ahead (AskAll)
    private static readonly List<(WeakReference<PlaceLanes.IFill> Fill, StreamTiming Timing)> Readers = [];

    [ThreadStatic]
    private static bool notReadySeen;

    [ThreadStatic]
    private static bool notReadyDry;

    private readonly List<(PlaceLanes.IFill Fill, StreamTiming Timing)> read = [];

    /// <summary>
    /// Whether the counts are known up to a frame of the take and a second past it. What is not known yet is asked for: a place past what is worked out
    /// without being asked (late in a long song) is worked out from then on. Not for the audio thread.
    /// </summary>
    /// <param name="takeFrame">The frame.</param>
    /// <returns>False while one of them is still behind it.</returns>
    public bool Reach(long takeFrame)
    {
        bool all = true;
        foreach ((PlaceLanes.IFill fill, StreamTiming timing) in read)
        {
            long sample = timing.SongSample(takeFrame + timing.DeviceRate);
            if (fill.Reaches(sample)) continue;
            fill.Want(sample);
            all = false;
        }

        return all;
    }

    /// <summary>Gets how many places the counts are behind a frame, all together: what a turn that waits for them watches come down.</summary>
    /// <param name="takeFrame">The frame.</param>
    /// <returns>The places that are still to be worked out before every count reaches it; 0 when they all do.</returns>
    public long Behind(long takeFrame)
    {
        long behind = 0;
        foreach ((PlaceLanes.IFill fill, StreamTiming timing) in read)
        {
            long sample = timing.SongSample(takeFrame + timing.DeviceRate);
            if (!fill.Reaches(sample)) behind += Math.Max(1, (sample / PlaceLanes.Every) + 1 - fill.Done);
        }

        return behind;
    }

    /// <summary>Gets how many places of these counts are worked out: a number that stands still means that nothing comes nearer.</summary>
    public long Done
    {
        get
        {
            long done = 0;
            foreach ((PlaceLanes.IFill fill, _) in read) done += fill.Done;
            return done;
        }
    }

    /// <summary>Gets why one of these counts is not worked out any further, or null: they then never reach a place they do not reach now.</summary>
    public string? Fault
    {
        get
        {
            foreach ((PlaceLanes.IFill fill, _) in read)
            {
                if (fill.Fault is { } fault) return fault;
            }

            return null;
        }
    }

    /// <summary>Has these counts worked out before all others: they are about to be heard.</summary>
    public void Ask() => read.ForEach(r => PlaceLanes.Ask(r.Fill));

    /// <summary>
    /// Gets or sets a value indicating whether a running count on this thread was read at a place that is not worked out yet, and was not waited
    /// for (<see cref="LiveNotReady"/>). Whoever runs a block sets it to false before and reads it after: true means that what the block gave is
    /// not the build's.
    /// </summary>
    public static bool NotReadySeen
    {
        get => notReadySeen;
        set => notReadySeen = value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether a count that set <see cref="NotReadySeen"/> on this thread belongs to an effect of a project that says
    /// dry (<see cref="LiveNotReady.Dry"/>): whoever runs the block gives back what went in. Set to false and read with <see cref="NotReadySeen"/>.
    /// </summary>
    public static bool NotReadyDry
    {
        get => notReadyDry;
        set => notReadyDry = value;
    }

    /// <summary>
    /// Asks every running count that is read live for the places up to a frame: called when a jump or a loop is set, so the places are there
    /// before the sound is. Not for the audio thread (it takes a lock and can start a thread).
    /// </summary>
    /// <param name="takeFrame">The frame that will be played.</param>
    public static void AskAll(long takeFrame)
    {
        if (quiet) return;   // the playing thread: what it reads and is not there is wished for
        AsksHere++;
        // the counts are those of the process, not of one chain (a count does not know its chain): the newest AskMost of them are asked, so a
        // process that still holds the counts of older trees does not work all of those out at every jump
        List<(PlaceLanes.IFill Fill, StreamTiming Timing)> live = Live(AskMost);
        foreach ((PlaceLanes.IFill fill, StreamTiming timing) in live)
        {
            if (fill.Fault is null) fill.Want(timing.SongSample(Math.Max(0, takeFrame) + timing.DeviceRate));
        }

        live.Clear();   // kept, not the counts: they are held weakly
    }

    /// <summary>The most counts one jump asks for places (<see cref="AskAll"/>): the newest ones.</summary>
    internal const int AskMost = 64;

    [ThreadStatic]
    private static bool quiet;

    private static int wished;

    /// <summary>
    /// Gets or sets a value indicating whether this thread plays sound now: <see cref="AskAll"/> and <see cref="HandOver"/> then do nothing (they take
    /// a lock and can start a thread). A chain that is moved to another place while it is pulled only wishes.
    /// </summary>
    public static bool Quiet
    {
        get => quiet;
        set => quiet = value;
    }

    /// <summary>Gets how often this thread took the lock of the counts to ask for places (for a test).</summary>
    [field: ThreadStatic]
    internal static int AsksHere { get; private set; }

    /// <summary>
    /// Gets a number that goes up each time a count has all the places that were wanted of it: what was made without them can then be made again.
    /// </summary>
    public static long Worked => Interlocked.Read(ref worked);

    private static long worked;
    private static Timer? handing;   // under the lock of Readers

    internal static void HasWorked() => Interlocked.Increment(ref worked);

    // a count that does not wait is read from now on: what it wishes for on the playing thread is handed over from here, until nothing reads a count
    // any more. Not the task of a window: the Performance window plays without a song in the main one
    internal static void Watch()
    {
        lock (Readers)
        {
            handing ??= new Timer(_ => Watched(), null, HandMs, HandMs);
        }
    }

    private const int HandMs = 200;

    private static void Watched()
    {
        lock (Readers)
        {
            Readers.RemoveAll(r => !r.Fill.TryGetTarget(out _));
            if (Readers.Count == 0)
            {
                handing?.Dispose();
                handing = null;
                return;
            }
        }

        HandOver();
    }

    /// <summary>
    /// Notes that a count wished for places on a thread that must not take a lock (the playing thread, after a jump nobody asked ahead for: the
    /// lap of a loop that starts late). Lock-free; <see cref="HandOver"/> has them worked out.
    /// </summary>
    internal static void Wished() => Volatile.Write(ref wished, 1);

    /// <summary>
    /// Has the places worked out that a count wished for on the playing thread (<see cref="Wished"/>). Not for the audio thread: it takes a lock
    /// and can start a thread. A timer calls it for as long as there is a count that wishes, whoever plays it: the main window, a deck.
    /// </summary>
    /// <returns>True when there was a wish.</returns>
    public static bool HandOver()
    {
        if (quiet || Interlocked.Exchange(ref wished, 0) == 0) return false;
        AsksHere++;
        List<(PlaceLanes.IFill Fill, StreamTiming Timing)> live = Live(int.MaxValue);
        foreach ((PlaceLanes.IFill fill, _) in live)
        {
            if (fill.Fault is null) PlaceLanes.Again(fill);   // one with nothing more wanted is done at once
        }

        live.Clear();

        return true;
    }

    [ThreadStatic]
    private static List<(PlaceLanes.IFill Fill, StreamTiming Timing)>? listed;   // one list for each thread: a jump allocates nothing

    // the counts that are still read, the newest first; who reads the list clears it
    private static List<(PlaceLanes.IFill Fill, StreamTiming Timing)> Live(int most)
    {
        List<(PlaceLanes.IFill Fill, StreamTiming Timing)> live = listed ??= [];
        live.Clear();
        lock (Readers)
        {
            for (int i = Readers.Count - 1; i >= 0; i--)
            {
                if (!Readers[i].Fill.TryGetTarget(out PlaceLanes.IFill? fill)) Readers.RemoveAt(i);
                else if (live.Count < most) live.Add((fill, Readers[i].Timing));
            }
        }

        return live;
    }

    // a count that a reader was made for
    internal static void Known(PlaceLanes.IFill fill, StreamTiming timing)
    {
        lock (Readers)
        {
            if (Readers.Count > 256) Readers.RemoveAll(r => !r.Fill.TryGetTarget(out _));
            if (!Readers.Exists(r => r.Timing == timing && r.Fill.TryGetTarget(out PlaceLanes.IFill? held) && ReferenceEquals(held, fill)))
            {
                Readers.Add((new WeakReference<PlaceLanes.IFill>(fill), timing));
            }
        }
    }

    internal void Add(PlaceLanes.IFill fill, StreamTiming timing) => read.Add((fill, timing));
}

public static partial class StreamingEffects
{
    [ThreadStatic]
    private static PlacesAhead? gathering;

    [ThreadStatic]
    private static string? makingAs;

    /// <summary>Makes a twin and gathers the running counts it reads.</summary>
    /// <param name="make">Makes the twin, on this thread.</param>
    /// <param name="ahead">Its counts.</param>
    /// <returns>The twin, or null when there is none.</returns>
    public static IStreamingEffect? WithPlaces(Func<IStreamingEffect?> make, out PlacesAhead ahead)
    {
        ArgumentNullException.ThrowIfNull(make);
        PlacesAhead? before = gathering;
        gathering = ahead = new PlacesAhead();
        try
        {
            return make();
        }
        finally
        {
            gathering = before;
        }
    }

    /// <summary>Tells the twin that is being made (<see cref="WithPlaces"/>) that it reads a count.</summary>
    internal static void Reads(PlaceLanes.IFill fill, StreamTiming timing)
    {
        gathering?.Add(fill, timing);
        PlacesAhead.Known(fill, timing);
    }

    /// <summary>
    /// Makes an effect whose running counts do what one choice of <see cref="LiveNotReady"/> says, whatever its values say: for a test, and for
    /// a count that is made without the values of a block.
    /// </summary>
    /// <param name="notReady">The choice.</param>
    /// <param name="make">Makes the effect, on this thread.</param>
    /// <returns>What <paramref name="make"/> gave.</returns>
    internal static IStreamingEffect? MadeAs(string notReady, Func<IStreamingEffect?> make)
    {
        string? before = makingAs;
        makingAs = notReady;
        try
        {
            return make();
        }
        finally
        {
            makingAs = before;
        }
    }

    /// <summary>A state that runs on sample by sample from a first one, at any sample: the values of <see cref="Places{T}"/>, walked on from the nearest one before it.</summary>
    internal class Running<T>
        where T : struct
    {
        private readonly Places<T> places;
        private readonly Func<T, long, T> step;
        private readonly bool waits, dry;
        private long at;
        private T value;
        private bool loose;   // it runs on from a place that was there, not from the one before its sample: not the build's count

        public Running(Places<T> places, StreamTiming timing)
        {
            (this.places, step, value) = (places, places.Walker(), places.Start);
            // what the values of its effect say (LiveNotReady.Of, kept by Create while the effect is made); a count made beside an effect waits
            string choice = makingAs ?? LiveNotReady.Wait;
            (waits, dry) = (choice == LiveNotReady.Wait, choice == LiveNotReady.Dry);
            Reads(places, timing);
            if (!waits) PlacesAhead.Watch();
        }

        /// <summary>
        /// The state before a sample. It is walked from the nearest known place before it: less than <see cref="PlaceLanes.Every"/> steps where the places
        /// reach the sample (<see cref="PlacesAhead.Reach"/>), and every step from the last known place where they do not.
        /// </summary>
        /// <param name="sample">The sample, counted from the first one.</param>
        public T At(long sample)
        {
            if (!waits) return Unwaited(sample);
            if (sample < at) (at, value) = places.Before(sample, 0, places.Start);
            else if (sample - at > PlaceLanes.Every) (at, value) = places.Before(sample, at, value);
            for (; at < sample; at++) value = step(value, at);
            return value;
        }

        // the count for a project that does not wait (LiveNotReady.Inexact and Dry): a jump to a sample whose place is not worked out yet is not
        // walked on this thread. The count runs on from the last place that is there, which is not the build's count, the place is asked for,
        // and PlacesAhead.NotReadySeen says so to whoever runs the block; as soon as the place is there the count is the build's again. A count
        // that ran on goes over at the start of a buffer only (NotReadySeen is false again), so whoever runs the block can make that step soft. A count
        // with a fault gets no more places: it is walked, as when the project waits, or it would never be right again.
        private T Unwaited(long sample)
        {
            bool jump = sample < at || sample - at > PlaceLanes.Every;
            if (loose || jump)
            {
                if (!(loose && PlacesAhead.NotReadySeen) && (places.Reaches(sample) || places.Fault is not null))
                {
                    (at, value) = loose || sample < at ? places.Before(sample, 0, places.Start) : places.Before(sample, at, value);
                    loose = false;
                }
                else
                {
                    PlacesAhead.NotReadySeen = true;
                    if (dry) PlacesAhead.NotReadyDry = true;
                    // this can be the playing thread: no lock, PlacesAhead.HandOver has it worked out. Not only at the jump: the sound goes on
                    // while the places are worked out, and can be past the last one that was asked for by the time that one is there
                    places.Wish(sample);
                    if (jump)
                    {
                        (_, value) = places.Before(sample, 0, places.Start);
                        (at, loose) = (sample, true);
                    }
                }
            }

            for (; at < sample; at++) value = step(value, at);
            return value;
        }
    }

    /// <summary>
    /// A running state at every <see cref="PlaceLanes.Every"/>th sample, worked out once on another thread and shared by the twins with the same values.
    /// The first <see cref="Eager"/> places are worked out without being asked; a later one when it is asked for (<see cref="Want"/>).
    /// </summary>
    internal sealed class Places<T> : PlaceLanes.IFill
        where T : struct
    {
        /// <summary>The places that are worked out without being asked: ten minutes at 44.1 kHz (less than five at 96 kHz).</summary>
        public const int Eager = (10 * 60 * 44100 / PlaceLanes.Every) + 1;

        /// <summary>The places a wish asks for past the one that is read: a minute and a half at 44.1 kHz.</summary>
        public const int WishAhead = 256;

        /// <summary>The most places a count has: a day at 192 kHz. A place past them is never reached.</summary>
        public const int Most = 1 << 20;

        // one thread at a time fills them, and it puts a longer list in their place before it says that a place past the old one is there
        private T[] values = new T[Eager];
        private int filled = 1;
        private int wanted = Eager;
        private string? fault;
        private readonly Func<T, long, T>? stretch;
        private Func<T, long, T>? filling;
        private long order;

        /// <summary>Initializes a new instance of the <see cref="Places{T}"/> class.</summary>
        /// <param name="walker">Makes the step of one reader: the state after a sample, from the state before it. Each reader has its own (a curve keeps its place).</param>
        /// <param name="start">The state before the first sample.</param>
        /// <param name="stretch">The state a number of samples on, for a step that is the same at every sample: the same sums, without a call for each.</param>
        public Places(Func<Func<T, long, T>> walker, T start, Func<T, long, T>? stretch = null)
        {
            (Walker, Start, this.stretch) = (walker, start, stretch);
            values[0] = start;
            PlaceLanes.Add(this);
        }

        public Func<Func<T, long, T>> Walker { get; }

        public T Start { get; }

        public long Order { get => Volatile.Read(ref order); set => Volatile.Write(ref order, value); }

        public int Done => Volatile.Read(ref filled);

        public bool More => Volatile.Read(ref fault) is null && Volatile.Read(ref filled) < Volatile.Read(ref wanted);

        public string? Fault
        {
            get => Volatile.Read(ref fault);
            set => Volatile.Write(ref fault, value);
        }

        /// <summary>The last known state at or before a sample, or the caller's own when that is nearer.</summary>
        public (long At, T Value) Before(long sample, long own, T ownValue)
        {
            // first how many, then the list: the list that is read then holds at least that many
            int known = Volatile.Read(ref filled);
            T[] now = Volatile.Read(ref values);
            int index = (int)Math.Min(sample / PlaceLanes.Every, known - 1);
            return (long)index * PlaceLanes.Every > own ? ((long)index * PlaceLanes.Every, now[index]) : (own, ownValue);
        }

        public bool Reaches(long sample) => Volatile.Read(ref filled) - 1 >= sample / PlaceLanes.Every;

        public void Want(long sample)
        {
            if (Raise(sample)) PlaceLanes.Again(this);
        }

        /// <summary>
        /// The same for a thread that must not take a lock: the wish is kept, and <see cref="PlacesAhead.HandOver"/> has it worked out. It asks for
        /// <see cref="WishAhead"/> places more, so what is worked out gets ahead of a sound that goes on.
        /// </summary>
        /// <param name="sample">The sample.</param>
        public void Wish(long sample)
        {
            long place = sample / PlaceLanes.Every;
            if (place < Volatile.Read(ref wanted) || place >= Most) return;
            if (Raise(Math.Min(Most - 1, place + WishAhead) * PlaceLanes.Every)) PlacesAhead.Wished();
        }

        // true when more places are wanted than before
        private bool Raise(long sample)
        {
            long places = (sample / PlaceLanes.Every) + 1;
            if (places > Most) return false;
            int before = Volatile.Read(ref wanted);
            while (places > before)
            {
                int seen = Interlocked.CompareExchange(ref wanted, (int)places, before);
                if (seen == before) return true;
                before = seen;
            }

            return false;
        }

        public bool FillOne()
        {
            int i = filled, ask = Volatile.Read(ref wanted);
            // a count with a fault stays as it is: its walker stopped in the middle of a place, and what it gave from there would be a wrong place
            if (i >= ask || Volatile.Read(ref fault) is not null) return false;
            T[] now = values;
            if (i >= now.Length)
            {
                T[] longer = new T[Math.Max(ask, (int)Math.Min(Most, 2L * now.Length))];
                Array.Copy(now, longer, i);
                Volatile.Write(ref values, now = longer);
            }

            T state = now[i - 1];
            if (stretch is not null) state = stretch(state, PlaceLanes.Every);
            else filling ??= Walker();
            for (long s = (long)(i - 1) * PlaceLanes.Every; filling is not null && s < (long)i * PlaceLanes.Every; s++) state = filling(state, s);
            now[i] = state;
            Volatile.Write(ref filled, i + 1);
            return i + 1 < Volatile.Read(ref wanted);
        }
    }
}

/// <summary>
/// Works out the places of running counts on a few threads: first those that are asked for, then the newest. A curve that is dragged gives new counts at each
/// step, and most of them are never heard. Counts that nothing holds any more are dropped, also while they are worked out. A count that throws keeps its
/// fault (<see cref="IFill.Fault"/>) and is left alone; its thread goes on with the next one.
/// </summary>
internal static class PlaceLanes
{
    /// <summary>The samples between two known places.</summary>
    public const int Every = 1 << 14;

    private const long Asked = 1L << 40;   // every count that is asked for goes before the others
    private static readonly int Most = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
    private static readonly Lock Gate = new();
    private static readonly List<WeakReference<IFill>> Waiting = [];
    private static readonly List<WeakReference<IFill>> Busy = [];   // what a thread works out now: it is not waiting, and not given to a second thread
    private static long order;
    private static int running;

    /// <summary>What is worked out place by place, by one thread at a time.</summary>
    internal interface IFill
    {
        /// <summary>Gets or sets its turn: the highest goes first.</summary>
        long Order { get; set; }

        /// <summary>Gets how many places are worked out.</summary>
        int Done { get; }

        /// <summary>Gets a value indicating whether a place that is wanted is not worked out yet.</summary>
        bool More { get; }

        /// <summary>Gets or sets why it is not worked out any further, or null.</summary>
        string? Fault { get; set; }

        /// <summary>Whether the places are known up to a sample.</summary>
        /// <param name="sample">The sample.</param>
        /// <returns>False while they are behind it.</returns>
        bool Reaches(long sample);

        /// <summary>Asks for the places up to a sample (not the audio thread): they are worked out from then on, when there can be that many.</summary>
        /// <param name="sample">The sample.</param>
        void Want(long sample);

        /// <summary>Works out the next place.</summary>
        /// <returns>False when no further place is wanted.</returns>
        bool FillOne();
    }

    /// <summary>Gets how many threads work out places now.</summary>
    internal static int Running
    {
        get
        {
            lock (Gate) return running;
        }
    }

    public static void Ask(IFill fill)
    {
        lock (Gate) fill.Order = Asked + ++order;
    }

    public static void Add(IFill fill) => Queue(fill, true);

    /// <summary>Has a count worked out further: more places of it are wanted than when it was added.</summary>
    public static void Again(IFill fill) => Queue(fill, false);

    private static void Queue(IFill fill, bool first)
    {
        lock (Gate)
        {
            if (first) fill.Order = ++order;
            else if (fill.Fault is not null) return;   // it is left alone, also when more of it is asked
            else if (Holds(Busy, fill) || Holds(Waiting, fill)) return;   // the thread that has it sees what is wanted now
            Waiting.Add(new WeakReference<IFill>(fill));
            if (running >= Most) return;
            running++;
        }

        // fire-and-forget-ok: it only works out places ahead; a reader that finds none walks there itself, and Work keeps the fault of a count with the count
        _ = Task.Run(Work);
    }

    private static bool Holds(List<WeakReference<IFill>> list, IFill fill) => list.Exists(w => w.TryGetTarget(out IFill? held) && held == fill);

    // the waiting one whose turn it is; what nothing holds any more goes
    private static IFill? First()
    {
        IFill? first = null;
        for (int i = Waiting.Count - 1; i >= 0; i--)
        {
            if (!Waiting[i].TryGetTarget(out IFill? fill)) Waiting.RemoveAt(i);
            else if (first is null || fill.Order > first.Order) first = fill;
        }

        return first;
    }

    // takes the waiting one whose turn it is. A thread keeps it only weakly between two places, so a count that nothing holds any more ends there
    private static WeakReference<IFill>? Take()
    {
        if (First() is not { } mine) return null;
        Waiting.RemoveAll(w => w.TryGetTarget(out IFill? fill) && fill == mine);
        WeakReference<IFill> held = new(mine);
        Busy.Add(held);
        return held;
    }

    private static void Work()
    {
        bool back = false;
        try
        {
            while (true)
            {
                WeakReference<IFill>? mine;
                lock (Gate)
                {
                    mine = Take();
                    if (mine is null)
                    {
                        running--;
                        back = true;
                        return;
                    }
                }

                try
                {
                    Fill(mine);
                }
                finally
                {
                    // also when Fill does not come back (out of memory): the count is not kept as busy, or it would never be worked out again
                    lock (Gate)
                    {
                        Busy.Remove(mine);
                        if (mine.TryGetTarget(out IFill? fill) && !fill.More) PlacesAhead.HasWorked();
                        else if (fill is not null) Waiting.Add(mine);   // it goes on after another one, or more of it was asked meanwhile
                    }
                }
            }
        }
        finally
        {
            // a thread that ends in another way than above gives its place back too: the next count that is added starts a new one
            if (!back)
            {
                lock (Gate) running--;
            }
        }
    }

    // works out places of one count until it has all that are wanted, another one goes first, nothing holds it any more, or it throws
    private static void Fill(WeakReference<IFill> mine)
    {
        try
        {
            while (Step(mine))
            {
                lock (Gate)
                {
                    if (Yields(mine)) return;
                }
            }
        }
        catch (Exception fault) when (fault is not OutOfMemoryException)
        {
            // whatever a count throws (a curve that cannot be read after all, a step of a block) ends that count only, and whoever waits for it reads why
            if (mine.TryGetTarget(out IFill? fill)) fill.Fault = fault.GetType().Name + ": " + fault.Message;
        }
    }

    private static bool Step(WeakReference<IFill> mine) => mine.TryGetTarget(out IFill? fill) && fill.FillOne();

    private static bool Yields(WeakReference<IFill> mine) =>
        !mine.TryGetTarget(out IFill? fill) || (First() is { } other && other.Order >= fill.Order);
}
