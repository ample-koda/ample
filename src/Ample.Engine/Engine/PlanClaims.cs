namespace Ample.Engine.Engine;

/// <summary>
/// One render per plan at a time, for every build that shares this object (one per project in a host that runs builds side by side): a block claims its
/// plan id before it looks in the takebank and keeps the claim until its take is stored, so a second build of the same plan waits and then finds the
/// take, while builds of other plans run on. A dry run (<see cref="BuildOptions.PlanOnly"/>) never claims: it only looks.
/// </summary>
/// <remarks>A block holds a claim only while it renders itself (its inputs are done before its plan exists), so two claims never wait on each other.</remarks>
public sealed class PlanClaims
{
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);

    /// <summary>Gets how many plans are claimed or waited for now (a test).</summary>
    public int Count
    {
        get
        {
            lock (entries) return entries.Count;
        }
    }

    /// <summary>Gets how many claims wait for another one of the same plan now (a test).</summary>
    public int Waiting
    {
        get
        {
            lock (entries) return entries.Values.Sum(e => e.Users - 1);
        }
    }

    /// <summary>Claims a plan; waits while another build renders it.</summary>
    /// <param name="planId">The plan id.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The claim; dispose it when the take is stored (or the render ended).</returns>
    public async ValueTask<IDisposable> ClaimAsync(string planId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(planId);
        Entry entry;
        lock (entries)
        {
            if (!entries.TryGetValue(planId, out Entry? known)) entries[planId] = known = new Entry();
            known.Users++;
            entry = known;
        }

        try
        {
            await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Leave(planId, entry);
            throw;
        }

        return new Claim(this, planId, entry);
    }

    /// <summary>A claim with an owner that can hand it on: a take that is written behind the build is found by another build only when it is written.</summary>
    /// <param name="claim">The claim, or null.</param>
    internal sealed class Held(IDisposable? claim) : IDisposable
    {
        private IDisposable? mine = claim;

        /// <summary>Hands the claim on: this one lets go of nothing any more.</summary>
        /// <returns>The claim, or null.</returns>
        public IDisposable? HandOn() => Interlocked.Exchange(ref mine, null);

        /// <inheritdoc/>
        public void Dispose() => HandOn()?.Dispose();
    }

    private void Leave(string planId, Entry entry)
    {
        lock (entries)
        {
            if (--entry.Users > 0) return;
            entries.Remove(planId);
        }

        entry.Gate.Dispose();
    }

    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public int Users { get; set; }
    }

    private sealed class Claim(PlanClaims owner, string planId, Entry entry) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            entry.Gate.Release();   // first: a waiter still counts as a user, so the gate is not disposed under it
            owner.Leave(planId, entry);
        }
    }
}
