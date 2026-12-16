using Ample.Core.Abstractions;

namespace Ample.Plugins.Standard;

/// <summary>
/// What each parameter of a plugin is for a block, one rule for the build and for the controls: the default of the plugin, then the preset, then the voice by name,
/// then the pairs of <c>settings</c>, and last the parameter's own line.
/// </summary>
public static class PluginValues
{
    /// <summary>Resolves the values.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="line">What a line of the block says ("" when it is not written).</param>
    /// <param name="warnings">Receives what was left out.</param>
    /// <param name="written">Receives the ids of the parameters that the preset, settings or a line of the block set (they win over a stored state).</param>
    /// <returns>The value of every parameter by id.</returns>
    /// <exception cref="AmpleException">AMP5351: a preset or a value that the plugin does not have.</exception>
    public static Dictionary<string, double> Resolve(
        InstalledPlugin plugin, Func<string, string> line, ICollection<string>? warnings = null, ISet<string>? written = null)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(line);
        Dictionary<string, double> values = plugin.Params.ToDictionary(p => p.Id, p => p.Default, StringComparer.Ordinal);
        void Set(string id, string text)
        {
            if (plugin.Params.FirstOrDefault(p => p.Id == id) is not { } known)
            {
                warnings?.Add($"{plugin.Name} {plugin.Version} has no parameter '{id}'.");
                return;
            }

            if (!known.TryRead(text, out double value)) throw new AmpleException("AMP5351", $"'{text}' is not a value of {id} of {plugin.Name}.");
            values[id] = value;
            written?.Add(id);
        }

        string preset = line("preset");
        if (preset.Length > 0)
        {
            if (!plugin.Presets.TryGetValue(preset, out IReadOnlyDictionary<string, double>? chosen))
            {
                throw new AmpleException("AMP5351", $"{plugin.Name} has no preset '{preset}'. It has: {string.Join(", ", plugin.Presets.Keys)}.");
            }

            foreach ((string id, double value) in chosen)
            {
                if (plugin.Params.FirstOrDefault(p => p.Id == id) is { } known)
                {
                    values[id] = Math.Clamp(value, known.Min, known.Max);
                    written?.Add(id);
                }
            }
        }

        foreach (string pair in line("settings").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals < 1) throw new AmpleException("AMP5351", $"'{pair}' is not name=value.");
            Set(pair[..equals], pair[(equals + 1)..]);
        }

        foreach (PluginParam p in plugin.Params)
        {
            string said = line(plugin.LineOf(p.Id));
            if (said.Length > 0) Set(p.Id, said);
        }

        return values;
    }

    /// <summary>The values that go to the plugin over its state or its defaults, by the key the plugin knows each by.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="values">What <see cref="Resolve"/> made.</param>
    /// <param name="written">The ids it reported as written.</param>
    /// <param name="hasState">Whether the plugin starts from a stored state: then only what the song writes is sent (a written value wins over the state).</param>
    /// <returns>The values to send.</returns>
    public static Dictionary<string, double> Sent(InstalledPlugin plugin, IReadOnlyDictionary<string, double> values, ISet<string> written, bool hasState)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        Dictionary<string, double> sent = [];
        foreach (PluginParam p in plugin.Params)
        {
            if (hasState ? written.Contains(p.Id) : values[p.Id] != p.Default) sent[p.WireKey] = values[p.Id];
        }

        return sent;
    }
}
