namespace Ample.Audio.Streaming;

/// <summary>
/// The running counts a new twin reads (the turns of an LFO whose rate moves). Until they are worked out as far as the place that is heard, the twin's first
/// buffer walks there itself, which late in a song takes far longer than a buffer lasts: the twin is handed to the audio thread once they are.
/// </summary>
public sealed class PlacesAhead
{
    private readonly List<(PlaceLanes.IFill Fill, StreamTiming Timing)> read = [];

    /// <summary>Whether the counts are known up to a frame of the take and a second past it.</summary>
    /// <param name="takeFrame">The frame.</param>
    /// <returns>False while one of them is still behind it.</returns>
    public bool Reach(long takeFrame) => read.TrueForAll(r => r.Fill.Reaches(r.Timing.SongSample(takeFrame + r.Timing.DeviceRate)));

    /// <summary>Has these counts worked out before all others: they are about to be heard.</summary>
    public void Ask() => read.ForEach(r => PlaceLanes.Ask(r.Fill));

    internal void Add(PlaceLanes.IFill fill, StreamTiming timing) => read.Add((fill, timing));
}

public static partial class StreamingEffects
{
    [ThreadStatic]
    private static PlacesAhead? gathering;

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

    /// <summary>A state that runs on sample by sample from a first one, at any sample: the values of <see cref="Places{T}"/>, walked on from the nearest one before it.</summary>
    private class Running<T>
        where T : struct
    {
        private readonly Places<T> places;
        private readonly Func<T, long, T> step;
        private long at;
        private T value;

        public Running(Places<T> places, StreamTiming timing)
        {
            (this.places, step, value) = (places, places.Walker(), places.Start);
            gathering?.Add(places, timing);
        }

        /// <summary>The state before a sample.</summary>
        /// <param name="sample">The sample, counted from the first one.</param>
        public T At(long sample)
        {
            if (sample < at) (at, value) = places.Before(sample, 0, places.Start);
            else if (sample - at > PlaceLanes.Every) (at, value) = places.Before(sample, at, value);
            for (; at < sample; at++) value = step(value, at);
            return value;
        }
    }

    /// <summary>A running state at every <see cref="PlaceLanes.Every"/>th sample, worked out once on another thread and shared by the twins with the same values.</summary>
    private sealed class Places<T> : PlaceLanes.IFill
        where T : struct
    {
        // ten minutes at 44.1 kHz; past them the state is walked from the last value
        private readonly T[] values = new T[(10 * 60 * 44100 / PlaceLanes.Every) + 1];
        private int filled = 1;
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

        /// <summary>The last known state at or before a sample, or the caller's own when that is nearer.</summary>
        public (long At, T Value) Before(long sample, long own, T ownValue)
        {
            int index = (int)Math.Min(sample / PlaceLanes.Every, Volatile.Read(ref filled) - 1);
            return (long)index * PlaceLanes.Every > own ? ((long)index * PlaceLanes.Every, values[index]) : (own, ownValue);
        }

        public bool Reaches(long sample) => Volatile.Read(ref filled) - 1 >= Math.Min(sample / PlaceLanes.Every, values.Length - 1);

        public bool FillOne()
        {
            int i = filled;
            if (i >= values.Length) return false;
            T state = values[i - 1];
            if (stretch is not null) state = stretch(state, PlaceLanes.Every);
            else filling ??= Walker();
            for (long s = (long)(i - 1) * PlaceLanes.Every; filling is not null && s < (long)i * PlaceLanes.Every; s++) state = filling(state, s);
            values[i] = state;
            Volatile.Write(ref filled, i + 1);
            return i + 1 < values.Length;
        }
    }
}

/// <summary>
/// Works out the places of running counts on a few threads: first those that are asked for, then the newest. A curve that is dragged gives new counts at each
/// step, and most of them are never heard. Counts that nothing holds any more are dropped.
/// </summary>
internal static class PlaceLanes
{
    /// <summary>The samples between two known places.</summary>
    public const int Every = 1 << 14;

    private const long Asked = 1L << 40;   // every count that is asked for goes before the others
    private static readonly int Most = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
    private static readonly Lock Gate = new();
    private static readonly List<WeakReference<IFill>> Waiting = [];
    private static long order;
    private static int running;

    /// <summary>What is worked out place by place, by one thread at a time.</summary>
    internal interface IFill
    {
        /// <summary>Gets or sets its turn: the highest goes first.</summary>
        long Order { get; set; }

        /// <summary>Whether the places are known up to a sample.</summary>
        /// <param name="sample">The sample.</param>
        /// <returns>False while they are behind it.</returns>
        bool Reaches(long sample);

        /// <summary>Works out the next place.</summary>
        /// <returns>False when it was the last.</returns>
        bool FillOne();
    }

    public static void Ask(IFill fill)
    {
        lock (Gate) fill.Order = Asked + ++order;
    }

    public static void Add(IFill fill)
    {
        lock (Gate)
        {
            fill.Order = ++order;
            Waiting.Add(new WeakReference<IFill>(fill));
            if (running >= Most) return;
            running++;
        }

        // fire-and-forget-ok: it only works out places ahead; a reader that finds none walks there itself
        _ = Task.Run(Work);
    }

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

    private static void Work()
    {
        while (true)
        {
            IFill? mine;
            lock (Gate)
            {
                mine = First();
                if (mine is null)
                {
                    running--;
                    return;
                }

                Waiting.RemoveAll(w => w.TryGetTarget(out IFill? fill) && fill == mine);
            }

            while (mine.FillOne())
            {
                lock (Gate)
                {
                    if (First() is not { } other || other.Order < mine.Order) continue;
                    Waiting.Add(new WeakReference<IFill>(mine));   // it goes on after the other one
                    break;
                }
            }
        }
    }
}
