using System.Collections.Concurrent;

namespace Ample.Audio.Engine;

/// <summary>
/// A pool for the scratch arrays of the engine: the buffers a renderer needs while it works and drops when it is done (the long and int arrays of a limiter, a reverb, a delay, a filter),
/// as long as the song. A background build of a big song made about 500 MB a second of such arrays, and the garbage collector had to find them. Rented arrays come back in a <c>finally</c>
/// and are used again by the next block, so the build does not allocate them again.
/// Rules for a caller: the array may be LONGER than asked (use the length you asked for, never <c>Length</c>); it may hold the numbers of the last user (ask for <c>clear</c> when the code
/// reads before it writes); and it is never returned to the caller of the renderer or kept anywhere (the takebank, <c>RenderOutput.Data</c>, a result of the method): only scratch.
/// The pool keeps at most <see cref="BudgetBytes"/> of returned arrays; a build that needs more still gets its arrays (it allocates as before), and the bytes that did not fit are counted in
/// <see cref="TakeOverflowBytes"/>, so the host can say so once per build.
/// </summary>
public static class ScratchPool
{
    private const int Step = 1 << 16;   // arrays of nearly the same length share a size: lengths are rounded up to a whole number of these

    private static long retainedBytes;
    private static long overflowBytes;
    private static long budgetBytes = 512L * 1024 * 1024;

    /// <summary>
    /// Gets or sets how many bytes of returned arrays the pool keeps (0 turns the pool off: every array is allocated and dropped as before). A lower budget lets go of
    /// the arrays above it at once, so 0 also empties the pool.
    /// </summary>
    public static long BudgetBytes
    {
        get => Interlocked.Read(ref budgetBytes);
        set
        {
            Interlocked.Exchange(ref budgetBytes, Math.Max(0, value));
            Trim(Math.Max(0, value));
        }
    }

    private static long hits;
    private static long missBytes;
    private static long misses;

    /// <summary>Gets how many rents were served from the pool, how many allocated a new array and how many bytes those were (a measurement of the pool).</summary>
    public static (long Hits, long Misses, long MissBytes) Counters => (Interlocked.Read(ref hits), Interlocked.Read(ref misses), Interlocked.Read(ref missBytes));

    /// <summary>Gets how many bytes the pool holds now.</summary>
    public static long RetainedBytes => Interlocked.Read(ref retainedBytes);

    /// <summary>Gets the bytes that were returned but did not fit in the budget since the last call, and starts counting again.</summary>
    /// <returns>The bytes the pool was too small by.</returns>
    public static long TakeOverflowBytes() => Interlocked.Exchange(ref overflowBytes, 0);

    /// <summary>Lends an array of at least the asked length.</summary>
    /// <typeparam name="T">The element type (int, long, short, double).</typeparam>
    /// <param name="length">The length that is needed.</param>
    /// <param name="clear">Whether the array must be all zeros (when the code reads before it writes).</param>
    /// <returns>The array: at least <paramref name="length"/> long, to be given back with <see cref="Return{T}"/>.</returns>
    public static T[] Rent<T>(int length, bool clear = false)
        where T : unmanaged
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        int size = SizeFor(length);
        if (Bucket<T>.Free.TryGetValue(size, out ConcurrentStack<T[]>? stack) && stack.TryPop(out T[]? found))
        {
            Interlocked.Add(ref retainedBytes, -Bytes(found));
            Interlocked.Increment(ref hits);
            if (clear) Array.Clear(found, 0, length);
            return found;
        }

        Interlocked.Increment(ref misses);
        Interlocked.Add(ref missBytes, (long)size * System.Runtime.CompilerServices.Unsafe.SizeOf<T>());
        return new T[size];   // a new array is zeros
    }

    /// <summary>Gives an array back (in a <c>finally</c>). Do not use it afterwards.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="array">The array from <see cref="Rent{T}"/>, or null.</param>
    public static void Return<T>(T[]? array)
        where T : unmanaged
    {
        if (array is null || array.Length == 0) return;
        long bytes = Bytes(array);
        if (Interlocked.Add(ref retainedBytes, bytes) > BudgetBytes)
        {
            Interlocked.Add(ref retainedBytes, -bytes);
            Interlocked.Add(ref overflowBytes, bytes);   // the pool is full: this one goes to the collector, and the build is told
            return;
        }

        Bucket<T>.Free.GetOrAdd(array.Length, _ => new ConcurrentStack<T[]>()).Push(array);
    }

    /// <summary>Lets go of every array the pool holds (the memory comes back to the collector).</summary>
    public static void Clear() => Trim(0);

    // takes arrays out until the pool holds at most the given bytes; every array taken out is subtracted, so rents and returns on other threads keep the count right
    private static void Trim(long keep)
    {
        Bucket<int>.Trim(keep);
        Bucket<long>.Trim(keep);
        Bucket<short>.Trim(keep);
        Bucket<double>.Trim(keep);
    }

    /// <summary>The length of the arrays that serve a request: small ones to a power of two, big ones to a whole number of 64 K elements.</summary>
    /// <param name="length">The length asked for.</param>
    /// <returns>The length of the array that is made or lent.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The length is above <see cref="MaxLength"/>: no array of the pool can hold it.</exception>
    public static int SizeFor(int length)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaxLength);
        return length <= Step
            ? (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(16, length))
            : (int)(((long)length + Step - 1) / Step * Step);
    }

    /// <summary>The longest array the pool serves (a whole number of 64 K elements, half of the longest .NET array).</summary>
    public const int MaxLength = int.MaxValue / 2 / Step * Step;

    private static long Bytes<T>(T[] array)
        where T : unmanaged => (long)array.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();

    private static class Bucket<T>
        where T : unmanaged
    {
        public static readonly ConcurrentDictionary<int, ConcurrentStack<T[]>> Free = new();

        public static void Trim(long keep)
        {
            foreach (ConcurrentStack<T[]> stack in Free.Values)
            {
                while (RetainedBytes > keep && stack.TryPop(out T[]? array)) Interlocked.Add(ref retainedBytes, -Bytes(array));
            }
        }
    }
}
