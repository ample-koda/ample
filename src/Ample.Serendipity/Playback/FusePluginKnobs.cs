using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>What an edit of a plugin-instrument block is for the live twin that plays it.</summary>
internal enum PluginChange
{
    /// <summary>Nothing the twin reads changed.</summary>
    None,

    /// <summary>Only values of the plugin's own parameters changed: they go to the running plugin as parameter events (a hot knob).</summary>
    Knobs,

    /// <summary>Something else changed (the plugin, its version, buses, preset, settings, state, the inputs): the twin is made again, as before.</summary>
    Structure,
}

/// <summary>
/// The rule for a plugin-instrument knob in Fuse (B2, "no rebuild"): a change that is only plugin parameters is sent to the plugin that runs, in the same
/// process. <c>state</c> is a warm transaction (the plugin loads a stored state) and is never turned into a parameter event; <c>plugin</c>, <c>version</c>,
/// <c>buses</c>, <c>preset</c>, <c>settings</c>, a section and the inputs are structure.
/// </summary>
internal static class FusePluginKnobs
{
    /// <summary>Tells what the change from one block to the next is, and the values to send.</summary>
    /// <param name="plugin">The plugin the block plays through.</param>
    /// <param name="before">The block as the running twin was made from it.</param>
    /// <param name="after">The block as it is now.</param>
    /// <param name="values">The wire key and the new value of each parameter that changed (only for <see cref="PluginChange.Knobs"/>).</param>
    /// <returns>What kind of change it is.</returns>
    internal static PluginChange Classify(InstalledPlugin plugin, BlockNode before, BlockNode after, out IReadOnlyList<(string Key, double Value)> values)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        values = [];
        if (Structure(before) != Structure(after)) return PluginChange.Structure;
        Dictionary<string, string> was = Lines(before), now = Lines(after);
        List<string> changed = [.. was.Keys.Union(now.Keys, StringComparer.Ordinal).Where(n => !string.Equals(was.GetValueOrDefault(n), now.GetValueOrDefault(n), StringComparison.Ordinal))];
        if (changed.Count == 0) return PluginChange.None;
        if (changed.Any(n => plugin.Params.All(p => plugin.LineOf(p.Id) != n))) return PluginChange.Structure;
        Dictionary<string, double> from, to;
        try
        {
            from = PluginValues.Resolve(plugin, n => StandardHost.Value(before, n), null, new HashSet<string>());
            to = PluginValues.Resolve(plugin, n => StandardHost.Value(after, n), null, new HashSet<string>());
        }
        catch (AmpleException)
        {
            return PluginChange.Structure;   // a value the plugin does not take: the build says so, the twin is made again
        }

        List<(string, double)> send = [];
        foreach (string name in changed)
        {
            PluginParam p = plugin.Params.First(x => plugin.LineOf(x.Id) == name);
            if (from[p.Id] != to[p.Id]) send.Add((p.WireKey, to[p.Id]));
        }

        values = send;
        return PluginChange.Knobs;
    }

    /// <summary>Turns the plugin parameters that changed on the twin that plays, when the change is only that.</summary>
    /// <param name="voice">The tree that plays the block.</param>
    /// <param name="plugin">The plugin.</param>
    /// <param name="before">The block as the twin was made from it.</param>
    /// <param name="after">The block now.</param>
    /// <returns>True when the change was handled (nothing to do, or every value was handed to the running plugin); false: the twin is made again.</returns>
    internal static bool Turn(FuseChainVoice voice, InstalledPlugin plugin, BlockNode before, BlockNode after)
    {
        ArgumentNullException.ThrowIfNull(voice);
        PluginChange kind = Classify(plugin, before, after, out IReadOnlyList<(string Key, double Value)> values);
        return kind switch
        {
            PluginChange.None => true,
            PluginChange.Knobs => values.Count == 0 || voice.TurnPlugin(after.Name, values),
            _ => false,
        };
    }

    // the last value of each line of the block, by name
    private static Dictionary<string, string> Lines(BlockNode node)
    {
        Dictionary<string, string> lines = new(StringComparer.Ordinal);
        foreach (Parameter p in node.Parameters) lines[p.Name] = p.Value;
        return lines;
    }

    // what is not a plugin parameter: the inputs, the parts and the sections (the settings section holds plugin values that Resolve reads too)
    private static string Structure(BlockNode node) =>
        string.Join(';', node.Froms.Select(f => f.Block + "." + f.Output + ">" + f.Input)) + "|" + node.Parts.Count + "|"
        + string.Join(';', node.Sections.Select(s => s.Kind + "{" + string.Join(',', s.Parameters.Select(p => p.Name + "=" + p.Value)) + "}"));
}
