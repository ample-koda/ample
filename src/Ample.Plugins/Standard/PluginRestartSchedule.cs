namespace Ample.Plugins.Standard;

/// <summary>
/// When a plugin that stopped is started again: after 1 s, then 2 s, 4 s and so on up to 30 s, and the count starts again when the plugin ran well for 60 s. A plugin that
/// stops at once is therefore tried a few times with growing pauses, never in a loop. It reads a <see cref="TimeProvider"/> so a test can move the time.
/// </summary>
/// <param name="clock">The clock, or null for the system clock.</param>
internal sealed class PluginRestartSchedule(TimeProvider? clock = null)
{
    /// <summary>The pause before the first restart.</summary>
    public static readonly TimeSpan First = TimeSpan.FromSeconds(1);

    /// <summary>The longest pause.</summary>
    public static readonly TimeSpan Cap = TimeSpan.FromSeconds(30);

    /// <summary>How long a plugin must have run without stopping for the pauses to start again from <see cref="First"/>.</summary>
    public static readonly TimeSpan GoodRun = TimeSpan.FromSeconds(60);

    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private DateTimeOffset? ranSince;
    private DateTimeOffset notBefore;
    private int attempts;

    /// <summary>Gets how many restarts were planned since the count last started again.</summary>
    public int Attempts => attempts;

    /// <summary>Gets the time before which no restart is made.</summary>
    public DateTimeOffset NotBefore => notBefore;

    /// <summary>Gets whether a restart may be made now.</summary>
    public bool Due => time.GetUtcNow() >= notBefore;

    /// <summary>The plugin runs (the first start, or a restart that worked).</summary>
    public void Started() => ranSince = time.GetUtcNow();

    /// <summary>The plugin stopped, or did not start again: plans the next restart.</summary>
    /// <returns>The pause before it.</returns>
    public TimeSpan Stopped()
    {
        DateTimeOffset now = time.GetUtcNow();
        if (ranSince is { } since && now - since >= GoodRun) attempts = 0;
        ranSince = null;
        TimeSpan pause = attempts >= 5 ? Cap : TimeSpan.FromTicks(Math.Min(Cap.Ticks, First.Ticks << attempts));
        attempts++;
        notBefore = now + pause;
        return pause;
    }
}
