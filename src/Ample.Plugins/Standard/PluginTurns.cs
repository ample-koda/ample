using System.Collections.Concurrent;

namespace Ample.Plugins.Standard;

/// <summary>
/// The parameters that were turned in the plugin of a block (its window, a knob of the Studio) since a run of Pulse last asked. A run plays a copy of the plugin, ahead of what is
/// heard, so it gets them with its next piece. Only the last value of each parameter is kept. A preset comes with the text of the song: a state that is loaded in the middle of a
/// note can cut it off.
/// </summary>
internal sealed class PluginTurns : IDisposable
{
    /// <summary>The most parameters that wait; more than that come with the text of the song.</summary>
    public const int MostKeys = 4096;

    private static readonly ConcurrentDictionary<PluginTurns, (string Root, string Block)> Open = new();

    private readonly Lock gate = new();
    private readonly Dictionary<string, double> waiting = new(StringComparer.Ordinal);

    private PluginTurns()
    {
    }

    /// <summary>Starts to follow a block.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The name of the block.</param>
    /// <returns>What the run asks; dispose it when the run ends.</returns>
    public static PluginTurns Start(string projectRoot, string block)
    {
        PluginTurns made = new();
        Open[made] = PluginFollow.At(projectRoot, block);
        return made;
    }

    /// <summary>Whether a run of Pulse plays a copy of the plugin of a block.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The name of the block.</param>
    /// <returns>True when one does.</returns>
    public static bool AnyFor(string projectRoot, string block)
    {
        if (Open.IsEmpty) return false;
        (string, string) at = PluginFollow.At(projectRoot, block);
        return Open.Any(o => o.Value == at);
    }

    /// <summary>A parameter was turned.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The name of the block.</param>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value.</param>
    public static void Turned(string projectRoot, string block, string key, double value)
    {
        if (Open.IsEmpty || !double.IsFinite(value)) return;
        (string, string) at = PluginFollow.At(projectRoot, block);
        foreach ((PluginTurns run, (string, string) of) in Open)
        {
            if (of != at) continue;
            lock (run.gate)
            {
                if (run.waiting.Count < MostKeys || run.waiting.ContainsKey(key)) run.waiting[key] = value;
            }
        }
    }

    /// <summary>Gives what was turned since the last time.</summary>
    /// <returns>The last value of each parameter.</returns>
    public IReadOnlyList<KeyValuePair<string, double>> Take()
    {
        lock (gate)
        {
            if (waiting.Count == 0) return [];
            KeyValuePair<string, double>[] turned = [.. waiting];
            waiting.Clear();
            return turned;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Open.TryRemove(this, out _);
}
