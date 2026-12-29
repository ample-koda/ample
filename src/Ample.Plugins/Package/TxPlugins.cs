using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Package;
using Ample.Storage.Takes;

namespace Ample.Plugins.Package;

/// <summary>A block of a package that plays a plugin of another maker.</summary>
/// <param name="Block">The block.</param>
/// <param name="Plugin">The id of the plugin.</param>
/// <param name="PrintName">The name its toolprint is stored under.</param>
/// <param name="Print">What its take was made with, or null.</param>
/// <param name="Key">What its sound depends on (<see cref="PluginSounds.KeyOf"/>), or empty.</param>
/// <param name="Sounds">The outputs and the ids of their data; none when the sound cannot go along.</param>
internal sealed record TxPluginBlock(string Block, string Plugin, string PrintName, StoredToolprint? Print, string Key, IReadOnlyList<(string Role, string DataId, long Size)> Sounds);

/// <summary>
/// What a package must know of plugin blocks. The plugin itself never goes along, and neither does an approval: a package carries what the plugin made, so the song sounds the
/// same on a computer without it, until somebody changes the block.
/// </summary>
internal static class TxPlugins
{
    private const string InstrumentType = "plugin-instrument", EffectType = "plugin-effect";

    /// <summary>Whether a block plays a plugin.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for the two plugin blocks.</returns>
    public static bool Is(BlockNode block) => block.Type is InstrumentType or EffectType;

    /// <summary>The plugin blocks that are heard in the package.</summary>
    /// <param name="s">The project.</param>
    /// <param name="p">The export.</param>
    /// <returns>The blocks, in the order of the song.</returns>
    public static IReadOnlyList<TxPluginBlock> Of(ITxProject s, TxPrepared p)
    {
        List<TxPluginBlock> found = [];
        foreach (BlockNode block in p.Graph.All.Where(b => Is(b) && p.Graph.Active.Contains(b.Name) && (p.Derived is null || p.Derived.Live.Contains(b.Name))))
        {
            string id = Line(block, "plugin"), name = Vst3Host.PrintName(id, Vst3Host.IsLegacy(block, AmpleVersions.Of(p.Parsed.Project)));
            StoredToolprint? print = PluginToolprints.ReadAny(s.Root, name, Line(block, "version"));
            (string key, IReadOnlyList<(string, string, long)> sounds) = print is not null && p.Report.Blocks.FirstOrDefault(b => b.Block == block.Name)?.TakeId is { } take
                ? SoundsOf(s.Bank, s.Bank.GetTake(s.Bank.ResolveTakeId(take))) : (string.Empty, []);
            found.Add(new TxPluginBlock(block.Name, id, name, print, key, sounds));
        }

        return found;
    }

    /// <summary>What to say about the plugin blocks of a package.</summary>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The sentences.</returns>
    public static IEnumerable<string> Warnings(IReadOnlyList<TxPluginBlock> blocks)
    {
        string Names(IEnumerable<TxPluginBlock> of) => string.Join(", ", of.Select(b => $"{b.Block} ({b.Plugin})"));
        TxPluginBlock[] with = [.. blocks.Where(b => b.Sounds.Count > 0)], without = [.. blocks.Where(b => b.Sounds.Count == 0)];
        if (with.Length > 0) yield return $"Plugins of this computer play in {Names(with)}. Their sound is in the package; to change these blocks the plugin must be installed.";
        if (without.Length > 0)
        {
            yield return $"Plugins of this computer play in {Names(without)}. Their sound is not in the package: where the plugin is not installed this song does not build. "
                + "A take made before this version of AMPLE, or one with a curve or a bend after the plugin, cannot go along; render the block again, or make its sound an audio input.";
        }
    }

    /// <summary>The files of the package with the sounds.</summary>
    /// <param name="s">The project.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="temp">A folder for copies.</param>
    /// <param name="ct">Stops the copy.</param>
    /// <returns>The entries.</returns>
    public static async Task<IReadOnlyList<TxSource>> SourcesAsync(ITxProject s, IReadOnlyList<TxPluginBlock> blocks, string temp, CancellationToken ct)
    {
        List<TxSource> sources = [];
        foreach (TxPluginBlock block in blocks.Where(b => b.Sounds.Count > 0).DistinctBy(b => b.Key))
        {
            foreach ((string role, string dataId, _) in block.Sounds)
            {
                string name = $"{block.Key}.{role}.wav", file = Path.Combine(temp, name);
                Directory.CreateDirectory(temp);
                await using (Stream data = s.Bank.OpenData(dataId))
                await using (FileStream copy = new(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    await data.CopyToAsync(copy, ct).ConfigureAwait(false);
                }

                sources.Add(new TxSource("plugin-sounds/" + name, AmpleTx.Roles.PluginSound, "audio/wav", name, block.Block, File: file, Info: new JsonObject
                {
                    ["block"] = block.Block,
                    ["key"] = block.Key,
                    ["output"] = role,
                    ["print"] = JsonSerializer.SerializeToNode(block.Print),
                    ["printName"] = block.PrintName,
                }));
            }
        }

        return sources;
    }

    /// <summary>The blocks as the manifest names them.</summary>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The list.</returns>
    public static JsonArray Manifest(IReadOnlyList<TxPluginBlock> blocks) => new([.. blocks.Select(b => (JsonNode)new JsonObject
    {
        ["block"] = b.Block,
        ["plugin"] = b.Plugin,
        ["name"] = b.Print?.Name,
        ["version"] = b.Print?.VersionText,
        ["sound"] = b.Sounds.Count > 0,
    })]);

    /// <summary>Whether an entry is the sound of a plugin block. It is never a file of the song.</summary>
    /// <param name="entry">The entry.</param>
    /// <returns>True when it is.</returns>
    public static bool IsSound(TxEntry entry) => entry.Role == AmpleTx.Roles.PluginSound;

    /// <summary>
    /// Puts the sounds of a package in the private folder of the project. Everything here comes from the package, so every name is made again from its checked parts, and what
    /// the project has stays.
    /// </summary>
    /// <param name="p">The package.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="stage">Gives the file to write for a place in the project.</param>
    /// <returns>The places that are written.</returns>
    /// <exception cref="AmpleException">AMP5421: an entry is not a plugin sound as AMPLE writes one.</exception>
    public static IReadOnlyList<string> Import(TxPackage p, string root, Func<string, string> stage)
    {
        List<string> written = [];
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        // security-ok: the place is made by PluginSounds from a checked key, a checked output or a checked plugin id
        bool New(string place) => taken.Add(place) && !File.Exists(Path.Combine(root, place.Replace('/', Path.DirectorySeparatorChar)));
        foreach (TxEntry entry in p.Entries.Where(IsSound))
        {
            if (PluginSounds.Entry(entry.Info) is not { } said)
            {
                throw new AmpleException("AMP5421", $"The entry {entry.Path} is not a plugin sound as AMPLE writes one: the package is damaged.");
            }

            string sound = TxImport.SafeDestination(root, PluginSounds.PathOf(said.Key, said.Role), allowPrivate: true);
            string about = TxImport.SafeDestination(root, PluginSounds.PrintPathOf(said.PrintName), allowPrivate: true);
            if (New(sound))
            {
                using (FileStream file = new(stage(sound), FileMode.CreateNew, FileAccess.Write, FileShare.None)) p.CopyTo(entry, file);
                written.Add(sound);
            }

            if (New(about))
            {
                File.WriteAllText(stage(about), JsonSerializer.Serialize(said.Print));
                written.Add(about);
            }
        }

        return written;
    }

    // the key and the sounds of a take, when it still is what the plugin gave: a curve or a bend after the plugin is done again by the build, so a take with one is not its sound
    private static (string Key, IReadOnlyList<(string Role, string DataId, long Size)> Sounds) SoundsOf(Takebank bank, TakeRecord take)
    {
        try
        {
            using JsonDocument meta = JsonDocument.Parse(take.MetaJson);
            if (meta.RootElement.ValueKind != JsonValueKind.Object || !meta.RootElement.TryGetProperty("audio", out JsonElement audio)
                || audio.ValueKind != JsonValueKind.Object || !audio.TryGetProperty("pluginSound", out JsonElement noted))
            {
                return (string.Empty, []);
            }

            string key = noted.GetProperty("key").GetString() ?? string.Empty;
            List<(string, string, long)> sounds = [];
            foreach (JsonProperty sound in noted.GetProperty("sounds").EnumerateObject())
            {
                string? id = sound.Value.GetString();
                if (!PluginSounds.IsRole(sound.Name) || take.Data.FirstOrDefault(d => d.Role == sound.Name)?.DataId != id || id is null || !bank.DataExists(id)) return (string.Empty, []);
                sounds.Add((sound.Name, id, bank.SizeOfData(id)));
            }

            return PluginSounds.IsKey(key) ? (key, sounds) : (string.Empty, []);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (string.Empty, []);
        }
    }

    private static string Line(BlockNode block, string name) =>
        Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();
}
