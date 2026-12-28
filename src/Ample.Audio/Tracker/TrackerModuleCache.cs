using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The modules that were read, for every block, build and editor of this process. A key names the project, the content of the main file, the folder of the samples and the
/// limits; the sample files are looked at again at every request, by their hashes, so a changed sample is never played from memory. A load that is wanted twice at once runs
/// once: it has a token of its own, that ends only when nobody waits any more, and every caller waits with its own. A load is kept only while it is the load of its key: one that
/// everybody left, or that ran when the memory was cleared, gives its result to who still waits and to nobody else.
/// </summary>
public static class TrackerModuleCache
{
    /// <summary>The most modules and main files kept, together.</summary>
    public const int MostEntries = 80;

    /// <summary>The most bytes kept: samples, cells, texts and files, of modules and of main files together.</summary>
    public const long MostBytes = 512L << 20;

    private static readonly Lock Gate = new();
    private static readonly TrackerKept<object> Kept = new(MostEntries, MostBytes);
    private static readonly Dictionary<string, Flight> Flights = new(StringComparer.Ordinal);
    private static long clock;
    private static long cleared;
    private static long loads;

    /// <summary>A test: called when a load is done, with whether its result was kept.</summary>
    internal static readonly AsyncLocal<Action<bool>?> Decided = new();

    /// <summary>A test: called on the thread of a caller when it begins to wait for a load.</summary>
    internal static readonly AsyncLocal<Action?> Waits = new();

    /// <summary>Gets how many modules were really read (a test).</summary>
    public static long Loads => Interlocked.Read(ref loads);

    /// <summary>Gets the bytes the kept modules and main files take (shown by <c>ample build --stats</c> and the render trace of the Studio).</summary>
    public static long Bytes
    {
        get
        {
            lock (Gate) return Kept.Bytes;
        }
    }

    /// <summary>Gets the most callers that wait for one load right now (a test).</summary>
    internal static int MostWaiting
    {
        get
        {
            lock (Gate) return Flights.Count == 0 ? 0 : Flights.Values.Max(f => f.Waiting);
        }
    }

    /// <summary>Lets go of everything that is kept (the memory runs low, the project closes). A load that runs goes on for who waits for it, and is not kept.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Kept.Clear();
            Flights.Clear();
            cleared++;
        }
    }

    /// <summary>What the main file of a tracker is: a text, or a module when <paramref name="Text"/> is null.</summary>
    /// <param name="File">The file.</param>
    /// <param name="Text">Its text.</param>
    internal sealed record MainFile(TrackerFile File, string? Text);

    /// <summary>The main file with this hash, read again only when it changed.</summary>
    internal static MainFile MainOf(string scope, string path, string hash, Func<MainFile> read)
    {
        string key = "main\n" + scope + "\n" + path + (scope.Length == 0 ? "\n" + hash : string.Empty);   // two visitors may send another file under one name
        long before;
        lock (Gate)
        {
            if (Kept.Find(key) is MainFile known && known.File.Sha256 == hash) return known;
            before = cleared;
        }

        MainFile main = read();
        lock (Gate)
        {
            if (before == cleared) Kept.Keep(key, main, 400 + (2L * (key.Length + main.File.Full.Length + (main.Text?.Length ?? 0))), scope.Length == 0);
        }

        return main;
    }

    /// <summary>The module of a key, from memory, from a load that runs, or from a new load.</summary>
    internal static TrackerLoadResult Get(string key, TrackerFileReader reader, TrackerLimits limits, Func<CancellationToken, TrackerLoadResult> load, CancellationToken token)
    {
        long asked;
        lock (Gate) asked = ++clock;
        // at most twice: a load that began before this request may have read a sample that changed since, one that began after it cannot have
        while (true)
        {
            token.ThrowIfCancellationRequested();
            TrackerLoadResult? kept;
            lock (Gate) kept = Kept.Find(key) as TrackerLoadResult;
            if (kept is not null && StillTrue(kept, reader, limits)) return kept;
            Flight flight = Join(key, load);
            bool older = flight.Began < asked;
            try
            {
                Waits.Value?.Invoke();
                TrackerLoadResult result = flight.Task.WaitAsync(token).GetAwaiter().GetResult();
                if (!older || StillTrue(result, reader, limits)) return result;
            }
            catch (Exception ex) when (older && ex is not OperationCanceledException)
            {
                // what stopped the older load may be repaired since: look once more
            }
            finally
            {
                Leave(key, flight);
            }

            // the older load ends its flight itself, but maybe a moment later: a new one is wanted now
            lock (Gate) End(key, flight);
        }
    }

    private static Flight Join(string key, Func<CancellationToken, TrackerLoadResult> load)
    {
        lock (Gate)
        {
            if (!Flights.TryGetValue(key, out Flight? flight))
            {
                Flight own = flight = new Flight(++clock);
                Flights[key] = own;
                own.Task = Task.Factory.StartNew(() => Run(key, own, load), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                // a load that everybody left ends with an exception that nobody asks for
                own.Task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }

            flight.Waiting++;
            return flight;
        }
    }

    private static void Leave(string key, Flight flight)
    {
        lock (Gate)
        {
            // the last one that waited gives up: the load has no use any more
            if (--flight.Waiting > 0 || flight.Task.IsCompleted) return;
            End(key, flight);
        }

        flight.Stop.Cancel();
    }

    // whether this was still the load of the key; the lock is held
    private static bool End(string key, Flight flight) =>
        Flights.TryGetValue(key, out Flight? now) && ReferenceEquals(now, flight) && Flights.Remove(key);

    private static TrackerLoadResult Run(string key, Flight flight, Func<CancellationToken, TrackerLoadResult> load)
    {
        try
        {
            Interlocked.Increment(ref loads);
            TrackerLoadResult result = load(flight.Stop.Token);
            long size = result.Loaded is { } loaded ? TrackerSize.Of(loaded) + (2L * key.Length) : 0;
            bool kept;
            lock (Gate)
            {
                // a refusal is not kept: the next request looks at the file again (it may be there now, or be readable)
                kept = End(key, flight) && result.Loaded is not null;
                if (kept) Kept.Keep(key, result, size, result.Loaded!.Sent);
            }

            Decided.Value?.Invoke(kept);

            return result;
        }
        finally
        {
            lock (Gate) End(key, flight);
        }
    }

    // the main file is in the key; a sample that was there must have the same bytes, and a place where none could be read must still have none
    private static bool StillTrue(TrackerLoadResult result, TrackerFileReader reader, TrackerLimits limits)
    {
        if (result.Loaded is not { } loaded) return false;
        try
        {
            if (loaded.Files.Any(f => reader.Find(f.Path) != f.Full || reader.Hash(f.Path, limits.MaxFileBytes) != f.Sha256)) return false;
            return !loaded.Missing.Any(m => m.Why is not null) && !loaded.Passed.Any(p => Readable(reader, p, limits));
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException or UnauthorizedAccessException)
        {
            return false;   // a path that is refused now: the load says so
        }
    }

    private static bool Readable(TrackerFileReader reader, string path, TrackerLimits limits)
    {
        try
        {
            return reader.Hash(path, limits.MaxFileBytes) is not null;
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return false;   // refused, or over the limit: a load passes it over too
        }
    }

    private sealed class Flight(long began)
    {
        // when it began, on the clock of the requests
        public long Began { get; } = began;

        public CancellationTokenSource Stop { get; } = new();

        public Task<TrackerLoadResult> Task { get; set; } = null!;

        public int Waiting { get; set; }
    }
}
