using System.Text.Json;
using Ample.Audio.IO;

namespace Ample.Plugins.Standard;

/// <summary>
/// The names that plugins of other makers got on this computer, in <c>ids.json</c> of the scan folder. Two plugins with one maker and name, or two parameters with one title,
/// get a number behind their name; without this file the number depends on the order of the folders or on what a new version adds, and a song then plays another plugin
/// or turns another knob.
/// </summary>
internal sealed class PluginIds
{
    private static readonly object Gate = new();
    private const long MaxBytes = 16 * 1024 * 1024;

    private readonly string file;
    private readonly Kept kept;
    private bool changed;

    private PluginIds(string file, Kept kept)
    {
        this.file = file;
        this.kept = kept;
    }

    // the name by plugin (format and uid), and by plugin the name of a parameter by its key; only of plugins that have two parameters with one title
    private sealed record Kept(Dictionary<string, string> Plugins, Dictionary<string, Dictionary<string, string>> Params);

    /// <summary>Works with the kept names, one at a time in this program, and writes them when there are new ones.</summary>
    /// <typeparam name="T">What the work gives.</typeparam>
    /// <param name="folder">The scan folder.</param>
    /// <param name="work">The work.</param>
    /// <returns>What it gives.</returns>
    public static T With<T>(string folder, Func<PluginIds, T> work)
    {
        lock (Gate)
        {
            string file = Path.Combine(folder, "ids.json");
            PluginIds ids = new(file, Read(file));
            T made = work(ids);
            ids.Write();
            return made;
        }
    }

    /// <summary>The name of a plugin: the one it has, else its own name when no other plugin has that, else with a number.</summary>
    /// <param name="plugin">Its format and uid.</param>
    /// <param name="name">The name made of its maker and title.</param>
    /// <returns>The name.</returns>
    public string IdOf(string plugin, string name)
    {
        // a new title is another name, as it always was: the old one does not stay with it
        if (kept.Plugins.TryGetValue(plugin, out string? known) && (known == name || Numbered(known, name))) return known;
        string id = Free(name, [.. kept.Plugins.Where(p => p.Key != plugin).Select(p => p.Value)]);
        kept.Plugins[plugin] = id;
        changed = true;
        return id;
    }

    /// <summary>The names of the parameters of a plugin, in their order.</summary>
    /// <param name="plugin">Its format and uid.</param>
    /// <param name="named">The key and the plain name of every parameter.</param>
    /// <returns>The names, each once.</returns>
    public IReadOnlyList<string> ParamsOf(string plugin, IReadOnlyList<(string Key, string Name)> named)
    {
        kept.Params.TryGetValue(plugin, out Dictionary<string, string>? known);
        string[] ids = new string[named.Count];
        HashSet<string> taken = new(StringComparer.Ordinal);
        for (int i = 0; known is not null && i < ids.Length; i++)
        {
            if (known.TryGetValue(named[i].Key, out string? id) && (id == named[i].Name || Numbered(id, named[i].Name)) && taken.Add(id)) ids[i] = id;
        }

        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i] is not null) continue;
            ids[i] = Free(named[i].Name, taken);
            taken.Add(ids[i]);
        }

        if (!ids.Where((id, i) => id != named[i].Name).Any()) return ids;   // no two with one title: the names say it all
        Dictionary<string, string> all = known is null ? new(StringComparer.Ordinal) : new(known, StringComparer.Ordinal);
        for (int i = 0; i < ids.Length; i++) all[named[i].Key] = ids[i];
        if (known is not null && all.Count == known.Count && all.All(a => known.TryGetValue(a.Key, out string? id) && id == a.Value)) return ids;
        kept.Params[plugin] = all;
        changed = true;
        return ids;
    }

    private static string Free(string name, HashSet<string> taken)
    {
        string id = name;
        for (int n = 2; taken.Contains(id); n++) id = name + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return id;
    }

    private static bool Numbered(string id, string name) =>
        id.Length > name.Length + 1 && id.StartsWith(name + "-", StringComparison.Ordinal) && id.AsSpan(name.Length + 1).IndexOfAnyExceptInRange('0', '9') < 0;

    private static Kept Read(string file)
    {
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length <= MaxBytes
                && JsonSerializer.Deserialize<Kept>(File.ReadAllText(file)) is { Plugins: not null, Params: not null } read)
            {
                return read;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // made again from the order of the folders, as before there was a file
        }

        return new Kept([], []);
    }

    private void Write()
    {
        if (!changed) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.ReplaceText(file, JsonSerializer.Serialize(kept));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the names of this run hold; the next run makes them again
        }
    }
}
