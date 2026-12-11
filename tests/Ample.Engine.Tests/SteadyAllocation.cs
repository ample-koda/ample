namespace Ample.Core.Tests;

/// <summary>
/// The bytes a piece of code allocates on this thread once it is warm. A pass is repeated (at most <c>passes</c> times, it stops at the first pass that allocates
/// nothing) and the smallest count counts: code that makes garbage makes it in every pass, while the one-off allocation of the runtime that lands in a pass on a
/// loaded machine (the thread pool and tiered compiler start up on the calling thread when a method has been called often enough) does not repeat.
/// </summary>
internal static class SteadyAllocation
{
    /// <summary>Runs <paramref name="pass"/> until one allocates nothing, at most <paramref name="passes"/> times, and returns the smallest count; the pass returns what it measured.</summary>
    public static long Minimum(Func<long> pass, int passes = 5)
    {
        long least = long.MaxValue;
        for (int i = 0; i < passes && least != 0; i++) least = Math.Min(least, pass());
        return least;
    }
}
