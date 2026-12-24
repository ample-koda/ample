namespace Ample.Serendipity;

/// <summary>
/// When the Studio gives the memory of a build back: a build ended, and after it nothing went on for <see cref="Quiet"/> without a break. The collection stops the whole program for a moment, so it
/// never runs while something plays, records, builds, or while the person plays or works.
/// </summary>
/// <param name="busy">What goes on now, or null for nothing.</param>
/// <param name="clock">The clock.</param>
internal sealed class AfterBuildRelief(Func<string?> busy, TimeProvider clock)
{
    /// <summary>How long nothing may go on before the collection.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    private DateTimeOffset? quietSince;

    /// <summary>Gets whether a build ended whose memory was not looked at yet.</summary>
    public bool Waiting { get; private set; }

    /// <summary>A build ended, or a project was closed.</summary>
    public void Ended()
    {
        Waiting = true;
        quietSince = null;
    }

    /// <summary>Looks once (about once a second while it waits).</summary>
    /// <returns>True once per <see cref="Ended"/>: the collection can run now.</returns>
    public bool Look()
    {
        if (!Waiting) return false;
        if (busy() is not null)
        {
            quietSince = null;
            return false;
        }

        DateTimeOffset now = clock.GetUtcNow();
        quietSince ??= now;
        if (now - quietSince < Quiet) return false;
        Waiting = false;
        return true;
    }
}
