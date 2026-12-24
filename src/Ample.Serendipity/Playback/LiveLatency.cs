namespace Ample.Serendipity.Playback;

/// <summary>What the person chose for the buffers while live playing is active (Settings, Audio &amp; playback).</summary>
public static class LiveLatencyChoices
{
    /// <summary>Small buffers in shared mode: other programs keep their sound.</summary>
    public const string Small = "small";

    /// <summary>The device for the Studio alone, with the smallest buffers.</summary>
    public const string Exclusive = "exclusive";

    /// <summary>The same buffers as plain playback.</summary>
    public const string Safe = "safe";

    /// <summary>Holds a value from a file to a known one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or <see cref="Small"/>.</returns>
    public static string Known(string? value) => value is Exclusive or Safe ? value : Small;

    /// <summary>Gets the choices with their words.</summary>
    public static IReadOnlyList<(string Value, string Label)> Labels { get; } = [(Small, "Small buffers"), (Exclusive, "Exclusive"), (Safe, "Normal")];

    /// <summary>Gets the buffer sizes that can be asked for in the small and exclusive modes, in milliseconds; 0 is the smallest the device takes.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [0, 5, 10];

    /// <summary>Holds a buffer size to a known one.</summary>
    /// <param name="ms">The size.</param>
    /// <returns>The size, or 0.</returns>
    public static int KnownSize(int ms) => Sizes.Contains(ms) ? ms : 0;
}

/// <summary>How the output is opened.</summary>
public enum OutputShare
{
    /// <summary>The normal way: shared, with the latency of plain playback.</summary>
    Safe,

    /// <summary>Shared, with a small period.</summary>
    Shared,

    /// <summary>The device for the Studio alone.</summary>
    Exclusive,
}

/// <summary>One step of the ladder from fast to safe.</summary>
/// <param name="Share">How the output is opened.</param>
/// <param name="PeriodMs">The time between two buffers that is asked for; 0 asks for the shortest.</param>
public readonly record struct LatencyStep(OutputShare Share, double PeriodMs);

/// <summary>
/// Decides when the output takes bigger buffers (plan M25, LK4): three buffers missed within five seconds is one step back, to the next bigger period and at last to the
/// normal output. It never goes forward by itself: only a new session of live playing, or another choice, starts at the top again. It knows no device; a test gives it
/// a clock.
/// </summary>
/// <param name="time">The clock.</param>
public sealed class LatencyGovernor(TimeProvider time)
{
    /// <summary>The missed buffers that make a step back.</summary>
    public const int Most = 3;

    /// <summary>The time they must fall in.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    /// <summary>The time after an output opened in which misses do not count: opening and the first samples of a sound cost a buffer.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    private readonly Queue<long> misses = new();   // when each one was seen, the last ones
    private LatencyStep[] ladder = [new(OutputShare.Safe, 0)];
    private int at;
    private int seen;
    private long opened;

    /// <summary>Gets the step the output should be at.</summary>
    public LatencyStep Current => ladder[at];

    /// <summary>Gets how many steps back were taken since <see cref="Start"/>.</summary>
    public int StepsBack => at;

    /// <summary>Gets a value indicating whether a step back was for buffers that came too late; false when the device only refused steps.</summary>
    public bool AfterDropouts { get; private set; }

    /// <summary>The steps of a choice, from fast to safe.</summary>
    /// <param name="choice">One of <see cref="LiveLatencyChoices"/>.</param>
    /// <param name="smallestMs">The smallest buffer that is wanted, or 0 for the smallest there is.</param>
    /// <returns>The steps; the last one is always the normal output.</returns>
    public static IReadOnlyList<LatencyStep> LadderOf(string? choice, int smallestMs = 0) =>
        [.. StepsOf(choice).Where(s => smallestMs <= 0 || s.Share == OutputShare.Safe || s.PeriodMs >= smallestMs)];

    private static LatencyStep[] StepsOf(string? choice) => LiveLatencyChoices.Known(choice) switch
    {
        LiveLatencyChoices.Exclusive =>
        [
            new(OutputShare.Exclusive, 3), new(OutputShare.Exclusive, 5), new(OutputShare.Exclusive, 10),
            new(OutputShare.Shared, 10), new(OutputShare.Safe, 0),
        ],
        LiveLatencyChoices.Safe => [new(OutputShare.Safe, 0)],
        _ => [new(OutputShare.Shared, 0), new(OutputShare.Shared, 5), new(OutputShare.Shared, 10), new(OutputShare.Safe, 0)],
    };

    /// <summary>Starts a session at the top of the ladder of a choice.</summary>
    /// <param name="choice">One of <see cref="LiveLatencyChoices"/>.</param>
    /// <param name="smallestMs">The smallest buffer that is wanted, or 0 for the smallest there is.</param>
    public void Start(string? choice, int smallestMs = 0)
    {
        ladder = [.. LadderOf(choice, smallestMs)];
        at = 0;
        AfterDropouts = false;
        Opened();
    }

    /// <summary>The output was opened at <see cref="Current"/>: its count of misses starts at 0.</summary>
    public void Opened()
    {
        opened = time.GetTimestamp();
        seen = 0;
        misses.Clear();
    }

    /// <summary>Looks at the count of missed buffers of the open output.</summary>
    /// <param name="missed">The buffers missed since it opened.</param>
    /// <returns>True when it took a step back: the output must be opened at <see cref="Current"/>.</returns>
    public bool Observe(int missed)
    {
        long now = time.GetTimestamp();
        int fresh = Math.Max(0, missed - seen);
        seen = missed;
        if (time.GetElapsedTime(opened, now) < Grace) return false;
        for (int i = 0; i < Math.Min(fresh, Most); i++) misses.Enqueue(now);
        while (misses.TryPeek(out long first) && time.GetElapsedTime(first, now) > Window) misses.Dequeue();
        if (misses.Count < Most || !StepBack()) return false;
        AfterDropouts = true;
        return true;
    }

    /// <summary>Takes one step back (the device refused this step, or it missed too much).</summary>
    /// <returns>False when it is at the normal output already.</returns>
    public bool StepBack()
    {
        misses.Clear();
        if (at >= ladder.Length - 1) return false;
        at++;
        return true;
    }
}

/// <summary>The latency of the output, as asked and as it is.</summary>
/// <param name="Share">How the output is open.</param>
/// <param name="AskedMs">The period that was asked for, in milliseconds (0: the shortest).</param>
/// <param name="PeriodMs">The time between two buffers.</param>
/// <param name="QueueMs">The sound that waits in the buffers of the device.</param>
/// <param name="MeasuredMs">The time from the Studio to the device by the clock of the device, or 0 when it is not measured.</param>
/// <param name="Missed">The buffers missed since it opened.</param>
/// <param name="StepsBack">The steps back in this session of live playing.</param>
/// <param name="AfterDropouts">Whether a step back was for dropouts; false when the device only refused steps.</param>
/// <param name="Since">When the count of missed buffers started, or null.</param>
public readonly record struct OutputLatencyReport(
    OutputShare Share, double AskedMs, double PeriodMs, double QueueMs, double MeasuredMs, int Missed, int StepsBack, bool AfterDropouts = false, DateTimeOffset? Since = null)
{
    /// <summary>Gets the best figure there is for the latency of the output.</summary>
    public double RealMs => MeasuredMs > 0 ? MeasuredMs : QueueMs;
}
