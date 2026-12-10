namespace Ample.Serendipity;

/// <summary>
/// Tells whether a RENDER badge that waits for its moment is still wanted (Z80): a chain that is prepared before the moment comes (its takes were in the cache) ends the wait, and a newer preparation
/// replaces an older one. Pure, so the rule can be tested without a chain.
/// </summary>
public sealed class RenderBadgeGate
{
    private int stamp;

    /// <summary>A preparation begins; the badge it asks for is wanted until it ends or another begins.</summary>
    /// <returns>The number to ask <see cref="Wanted"/> with.</returns>
    public int Begin() => Interlocked.Increment(ref stamp);

    /// <summary>The preparation ended: a badge that waits is not shown any more.</summary>
    public void End() => Interlocked.Increment(ref stamp);

    /// <summary>Whether the badge of a preparation is still wanted.</summary>
    /// <param name="number">The number <see cref="Begin"/> gave.</param>
    /// <returns>True while that preparation is the newest and has not ended.</returns>
    public bool Wanted(int number) => number == Volatile.Read(ref stamp);
}
