using System.Diagnostics;

namespace Ample.Language;

/// <summary>
/// What all the evaluations of helper code and note pipelines of one task may use together: steps, wall-clock time and allocated memory (security finding 164).
/// The limits of a song (<see cref="LangLimits"/>) count for one evaluation, and a song can hold any number of them; a host that works for strangers puts this
/// around the whole task. When it is spent, every further evaluation of the task stops at once with the safety stop <c>cap-time</c> (AMP5701), so the task still
/// ends with its other problems.
/// </summary>
/// <remarks>
/// It is in force for the thread that calls <see cref="Use"/> and for the evaluation threads started from there, so a parse inside a parse (a component file, the
/// check of a migration) shares it without passing it on. It is not kept over an <c>await</c>: use it around work that does not wait. Without one nothing changes.
/// </remarks>
/// <param name="steps">The evaluation steps of the task.</param>
/// <param name="time">Its wall-clock time, from now on.</param>
/// <param name="allocatedBytes">The bytes its evaluations may allocate: more than they can hold at one moment.</param>
/// <param name="timeSource">A monotonic timer in <see cref="Stopwatch.Frequency"/> units, or null for the clock of the machine.</param>
public sealed class EvaluationAllowance(long steps, TimeSpan time, long allocatedBytes, Func<long>? timeSource = null)
{
    // the clock and the counter of the memory are read once per this many steps
    private const int LookEvery = 256;

    [ThreadStatic]
    private static EvaluationAllowance? current;

    [ThreadStatic]
    private static long seenAllocated;

    private readonly Func<long> now = timeSource ?? Stopwatch.GetTimestamp;
    private readonly long started = (timeSource ?? Stopwatch.GetTimestamp)();
    private long used;
    private long allocated;
    private long sinceLook = LookEvery;

    /// <summary>Gets what was used up: null while there is something left, otherwise words for a message.</summary>
    public string? Spent { get; private set; }

    /// <summary>Gets the allowance of this thread, or null when there is none.</summary>
    internal static EvaluationAllowance? Current => current;

    /// <summary>The message of the stop.</summary>
    internal string Message => $"The notes and helpers of this song were not worked out further: the check used {Spent}. A build has its own limits";

    /// <summary>Puts this allowance in force on this thread.</summary>
    /// <returns>Puts back what was in force before.</returns>
    public IDisposable Use()
    {
        Scope before = new(current, seenAllocated);
        current = this;
        seenAllocated = GC.GetAllocatedBytesForCurrentThread();
        return before;
    }

    /// <summary>Takes steps before the work they pay for.</summary>
    /// <param name="count">How many.</param>
    /// <param name="look">Whether the clock and the memory are looked at in any case (before work that is large for its steps).</param>
    /// <returns>False when the allowance is spent: the work must not be done.</returns>
    internal bool Take(long count, bool look = false)
    {
        if (Spent is not null) return false;
        used += count;
        sinceLook += count;
        if (used > steps) Spent = $"the {steps} evaluation steps the server gives it";
        else if (look || sinceLook >= LookEvery) Look();
        return Spent is null;
    }

    private void Look()
    {
        sinceLook = 0;
        long total = GC.GetAllocatedBytesForCurrentThread();
        allocated += total - seenAllocated;
        seenAllocated = total;
        if (allocated > allocatedBytes) Spent = $"the {allocatedBytes / 1024 / 1024} MB of memory the server gives it";
        else if (Stopwatch.GetElapsedTime(started, now()) > time) Spent = $"the {time.TotalSeconds:0.#} seconds the server gives it";
    }

    private sealed class Scope(EvaluationAllowance? before, long seenBefore) : IDisposable
    {
        public void Dispose()
        {
            current = before;
            seenAllocated = seenBefore;
        }
    }
}
