namespace Ample.Plugins.Standard;

/// <summary>What went wrong while a plugin block played live, counted since its twin was made.</summary>
/// <param name="Block">The block.</param>
/// <param name="Underruns">How often the output found nothing from the plugin.</param>
/// <param name="Restarts">How often the plugin was started again after it stopped.</param>
/// <param name="Missed">The frames of an extra output that were not there for a reader: silence.</param>
/// <param name="Dropped">The changes of parameters that found no room.</param>
public sealed record PluginLiveCount(string Block, long Underruns, long Restarts, long Missed, long Dropped);

/// <summary>A live twin that counts.</summary>
internal interface IPluginCounts
{
    /// <summary>Gets a value indicating whether the twin has ended: it is not shown any more.</summary>
    bool Ended { get; }

    /// <summary>The counts now.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The counts.</returns>
    PluginLiveCount CountsOf(string block);
}

/// <summary>The plugin blocks that play live in this program, with what went wrong in each. It keeps no twin alive.</summary>
public static class PluginLiveCounts
{
    private static readonly object Gate = new();
    private static readonly List<(string Block, WeakReference<IPluginCounts> Twin)> Twins = [];

    /// <summary>Gets the blocks that play now, by name.</summary>
    public static IReadOnlyList<PluginLiveCount> Now
    {
        get
        {
            lock (Gate)
            {
                List<PluginLiveCount> rows = [];
                Twins.RemoveAll(t =>
                {
                    if (!t.Twin.TryGetTarget(out IPluginCounts? twin) || twin.Ended) return true;
                    rows.Add(twin.CountsOf(t.Block));
                    return false;
                });
                return [.. rows.OrderBy(r => r.Block, StringComparer.Ordinal)];
            }
        }
    }

    /// <summary>Shows a twin until it ends.</summary>
    /// <param name="block">The block.</param>
    /// <param name="twin">The twin.</param>
    internal static void Add(string block, IPluginCounts twin)
    {
        lock (Gate)
        {
            Twins.RemoveAll(t => !t.Twin.TryGetTarget(out IPluginCounts? old) || old.Ended);
            Twins.Add((block, new WeakReference<IPluginCounts>(twin)));
        }
    }
}
