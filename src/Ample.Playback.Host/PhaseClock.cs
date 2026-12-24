namespace Ample.Playback.Host;

/// <summary>
/// The time of the start of a song in the host: one line per phase, once, with the milliseconds since the open began. A phase is named at the place that ends it
/// (<c>prepared</c>, <c>parsed</c>, <c>session</c>, <c>first-pull</c>, <c>first-pcm</c>), so the log says where the seconds before the first sound go.
/// </summary>
public sealed class PhaseClock
{
    private readonly Action<string>? log;
    private readonly TimeProvider clock;
    private readonly long start;
    private readonly List<string> phases = [];
    private readonly object gate = new();

    /// <summary>Initializes a new instance of the <see cref="PhaseClock"/> class and marks <c>open</c>.</summary>
    /// <param name="log">Gets each line; any thread. Null: the phases are only kept.</param>
    /// <param name="clock">The clock; null: the system clock.</param>
    public PhaseClock(Action<string>? log, TimeProvider? clock = null)
    {
        this.log = log;
        this.clock = clock ?? TimeProvider.System;
        start = this.clock.GetTimestamp();
        Mark("open");
    }

    /// <summary>Gets the phases marked so far, in the order they were marked.</summary>
    public IReadOnlyList<string> Phases
    {
        get
        {
            lock (gate) return [.. phases];
        }
    }

    /// <summary>Marks the end of a phase; a phase already marked is left as it was.</summary>
    /// <param name="phase">The name.</param>
    public void Mark(string phase)
    {
        string line;
        lock (gate)
        {
            if (phases.Contains(phase)) return;
            phases.Add(phase);
            line = $"phase {phase}: {(long)clock.GetElapsedTime(start).TotalMilliseconds} ms since open";
        }

        log?.Invoke(line);
    }
}
