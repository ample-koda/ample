using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>The Fuse settings (W44): how much look-ahead a live chain may have, whether the board shows LIVE/TAKE, whether the runtime log is written.</summary>
public sealed class FuseSettings
{
    /// <summary>The smallest and largest look-ahead limit, in milliseconds.</summary>
    public const double MinLatencyMs = 0, MaxLatencyMsLimit = 4000;

    /// <summary>The look-ahead presets of the plan (W7), in milliseconds; any value between is allowed too. The limit is a ceiling, not a target.</summary>
    public static IReadOnlyList<int> Presets { get; } = [20, 50, 100, 250, 500, 1000, 2000, 4000];

    /// <summary>Gets the settings the Studio runs with (the main window points it at the loaded settings).</summary>
    public static FuseSettings Current { get; set; } = new();

    /// <summary>Gets or sets the largest look-ahead latency of a live chain, in milliseconds; above it the block plays from its take.</summary>
    public double MaxLatencyMs { get; set; } = 100;

    /// <summary>
    /// Gets or sets the largest look-ahead of a written song that plays, in milliseconds. A song is known ahead of time, so a delay there is only heard as a knob
    /// that sounds later; notes that are played live keep <see cref="MaxLatencyMs"/>.
    /// </summary>
    public double SongLatencyMs { get; set; } = 2000;

    /// <summary>The limit of a tree: each of the two settings is the limit of its own kind of playing and says nothing about the other.</summary>
    /// <param name="song">Whether the tree plays a written song.</param>
    /// <returns>The limit in milliseconds.</returns>
    public double LimitMs(bool song) => song ? SongLatencyMs : MaxLatencyMs;

    /// <summary>Gets or sets whether the board shows the LIVE and TAKE badges.</summary>
    public bool ShowBadges { get; set; } = true;

    /// <summary>Gets or sets whether the Fuse runtime log is written to the Build log.</summary>
    public bool WriteLog { get; set; } = true;

    /// <summary>Gets or sets whether a block may run as an approximation where an exact twin is too costly (W11); off: such a block plays from its take.</summary>
    public bool Approximations { get; set; } = true;

    /// <summary>Gets or sets the blocks (by name, in every song) that never run as an approximation: the per-block override of W11 (settings.json only).</summary>
    public List<string> ExactBlocks { get; set; } = [];

    /// <summary>The block names of <see cref="ExactBlocks"/> as the settings window shows them (Z61): separated by a comma and a space.</summary>
    /// <param name="blocks">The names.</param>
    /// <returns>The text.</returns>
    public static string JoinBlocks(IEnumerable<string>? blocks) => string.Join(", ", blocks ?? []);

    /// <summary>The block names of a text (Z61): split at commas, semicolons and spaces, trimmed, each name once, in the order written.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The names.</returns>
    public static List<string> SplitBlocks(string? text) =>
        [.. (text ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];

    /// <summary>Gets the approximation policy of these settings.</summary>
    public Ample.Serendipity.Playback.FusePolicy Policy => new(Approximations, ExactBlocks ?? []) { Takes = SlowTakes.Count > 0 ? [.. SlowTakes] : null };

    /// <summary>Gets the blocks of the song that plays that play their take because the PC was too slow for them live (not saved; empty at each start).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public HashSet<string> SlowTakes { get; } = new(StringComparer.Ordinal);

    /// <summary>Holds the values inside their limits.</summary>
    public void Normalize()
    {
        MaxLatencyMs = double.IsFinite(MaxLatencyMs) ? Math.Clamp(MaxLatencyMs, MinLatencyMs, MaxLatencyMsLimit) : 100;
        SongLatencyMs = double.IsFinite(SongLatencyMs) ? Math.Clamp(SongLatencyMs, MinLatencyMs, MaxLatencyMsLimit) : 2000;
    }

    /// <summary>Says why a chain with this look-ahead has to play from its take, or null when it may run live.</summary>
    /// <param name="latencyFrames">The look-ahead of the chain, in frames.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="maxMs">The limit in milliseconds.</param>
    /// <returns>The reason, or null.</returns>
    public static string? LimitReason(int latencyFrames, int rate, double maxMs)
    {
        if (rate <= 0) return null;
        double ms = latencyFrames * 1000.0 / rate;
        return ms > maxMs ? $"its live chain needs {ms:0} ms of look-ahead, more than the {maxMs:0} ms of the Fuse settings" : null;
    }

    /// <summary>The plan that plays the target from its own take, with the reason.</summary>
    /// <param name="made">The plan that was too slow.</param>
    /// <param name="reason">Why.</param>
    /// <returns>A plan with nothing live.</returns>
    public static FusePlan FromTake(FusePlan made, string reason) => new(made.Target, made.Target, [], reason);

    /// <summary>
    /// The budget of a chain (W8): how many of its live blocks, counted from the bottom, play from the take so the look-ahead of the rest fits the limit; the
    /// cheapest way to fit is to give up the blocks nearest the source first, so what the person is changing (near the target) stays live.
    /// </summary>
    /// <param name="latencies">The look-ahead of each live block, from the source towards the target, in frames.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="maxMs">The limit.</param>
    /// <returns>0 when it fits; otherwise how many blocks from the bottom go to the take.</returns>
    public static int Cut(IReadOnlyList<int> latencies, int rate, double maxMs)
    {
        ArgumentNullException.ThrowIfNull(latencies);
        long limit = (long)(Math.Max(0, maxMs) * rate / 1000), sum = latencies.Sum(l => (long)l);
        int cut = 0;
        while (cut < latencies.Count && sum > limit) sum -= latencies[cut++];
        return cut;
    }

    /// <summary>The plan with its lowest <paramref name="cut"/> live blocks playing from the take of the last of them (W8).</summary>
    /// <param name="made">The plan.</param>
    /// <param name="cut">How many live blocks from the bottom.</param>
    /// <param name="reason">Why.</param>
    /// <returns>The plan that fits.</returns>
    /// <remarks>One rule for a cut: <see cref="FuseBudget.CutAt"/> (Z70: the blocks that stay live keep their approximation and stepped value).</remarks>
    public static FusePlan Cut(FusePlan made, int cut, string reason) => FuseBudget.CutAt(made, cut, reason);
}
