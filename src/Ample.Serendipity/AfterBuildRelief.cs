namespace Ample.Serendipity;

/// <summary>
/// When the Studio gives the memory of a build back: a build ended, and after it nothing went on for <see cref="Quiet"/> without a break. The collection stops the whole program for a moment, so it
/// never runs while something plays, records, builds, or while the person plays or works. Someone who works on without a rest would never get it: after <see cref="Patience"/> a large
/// Studio takes the first <see cref="ShortQuiet"/> without a click or a key.
/// </summary>
/// <param name="busy">What goes on now, or null for nothing.</param>
/// <param name="clock">The clock.</param>
/// <param name="large">Whether the Studio holds so much memory that a short rest is enough; null for never.</param>
internal sealed class AfterBuildRelief(Func<string?> busy, TimeProvider clock, Func<bool>? large = null)
{
    /// <summary>How long nothing may go on before the collection.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    /// <summary>How long a large Studio waits for <see cref="Quiet"/> before <see cref="ShortQuiet"/> is enough.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    /// <summary>The rest that is enough for a large Studio that waited for <see cref="Patience"/> (the pause was 252 ms in a Studio of 3.4 GB, 2026-12-25).</summary>
    public static readonly TimeSpan ShortQuiet = TimeSpan.FromSeconds(2);

    private DateTimeOffset? quietSince;
    private DateTimeOffset waitingSince;

    /// <summary>Gets whether a build ended whose memory was not looked at yet.</summary>
    public bool Waiting { get; private set; }

    /// <summary>Gets how long it waits already (zero when it does not).</summary>
    public TimeSpan Waited => Waiting ? clock.GetUtcNow() - waitingSince : TimeSpan.Zero;

    /// <summary>Gets what held it back at the last look, or null.</summary>
    public string? HeldBy { get; private set; }

    /// <summary>A build ended, or a project was closed.</summary>
    public void Ended()
    {
        if (!Waiting) waitingSince = clock.GetUtcNow();   // builds that follow each other do not start the wait again
        Waiting = true;
        quietSince = null;
    }

    /// <summary>Looks once (about once a second while it waits).</summary>
    /// <returns>True once per <see cref="Ended"/>: the collection can run now.</returns>
    public bool Look()
    {
        if (!Waiting) return false;
        HeldBy = busy();
        if (HeldBy is not null)
        {
            quietSince = null;
            return false;
        }

        DateTimeOffset now = clock.GetUtcNow();
        quietSince ??= now;
        TimeSpan needed = Waited >= Patience && large?.Invoke() == true ? ShortQuiet : Quiet;
        if (now - quietSince < needed) return false;
        Waiting = false;
        return true;
    }
}
