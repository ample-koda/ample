using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Package;
using Ample.Tracker;

namespace Ample.Plugins.Package;

/// <summary>A tracker that uses plugins of the computer it was made on.</summary>
/// <param name="Block">The block.</param>
/// <param name="Needs">The slots that want a plugin.</param>
internal sealed record TxTrackerPlugins(string Block, IReadOnlyList<TrackerPluginNeed> Needs);

/// <summary>
/// What a package must know of tracker blocks. An export says which files are gone and which plugins the music needs. An import keeps a tracker file and its samples together: the
/// samples are found by their place next to the file, so when one of them has to go somewhere else all of them go, and the file itself never changes.
/// </summary>
internal static class TxTrackers
{
    /// <summary>The trackers that use plugins of this computer. A Derived package gives their sound as audio, so it plays where the plugins are not.</summary>
    /// <param name="s">The project.</param>
    /// <param name="doc">The song.</param>
    /// <param name="token">Stops the read.</param>
    /// <returns>The blocks and what they want.</returns>
    public static IReadOnlyList<TxTrackerPlugins> WithPlugins(ITxProject s, AmpleDocument doc, CancellationToken token)
    {
        List<TxTrackerPlugins> found = [];
        foreach (BlockNode block in Blocks(doc))
        {
            if (Load(s, block, token) is not { } loaded || loaded.Module.Plugins.IsEmpty) continue;
            TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, TrackerPreflight.ClockOf(block), 0, TrackerLimits.Default, token);
            if (TrackerPluginHost.Needs(loaded, settings) is { Count: > 0 } needs) found.Add(new TxTrackerPlugins(block.Name, needs));
        }

        return found;
    }

    /// <summary>Refuses a package that would lack a file of a tracker that plays in it.</summary>
    /// <param name="s">The project.</param>
    /// <param name="doc">The song.</param>
    /// <param name="active">The blocks of the final result.</param>
    /// <param name="token">Stops the read.</param>
    /// <returns>What to say about files that are gone and may be: of a block that is not heard, or one that says <c>missing silent</c>.</returns>
    /// <exception cref="AmpleException">AMP5817: a sample is gone.</exception>
    public static IReadOnlyList<string> CheckFiles(ITxProject s, AmpleDocument doc, IReadOnlySet<string> active, CancellationToken token)
    {
        List<string> said = [], refused = [];
        foreach (BlockNode block in Blocks(doc))
        {
            if (Load(s, block, token) is not { Missing.Count: > 0 } loaded) continue;   // a file that cannot be read at all is said by the build
            string names = string.Join(", ", loaded.Missing.Select(m => "\"" + m.Name + "\"").Distinct(StringComparer.Ordinal));
            if (!active.Contains(block.Name)) said.Add($"{block.Name}: the package has no {names}: the file is not in the project.");
            else if (TrackerFiles.Value(block, "missing") == "silent") said.Add($"{block.Name}: the package has no {names}: the file is not in the project, and the song says that it stays silent.");
            else refused.Add($"{block.Name} (line {block.Line + 1}) names {names}");
        }

        if (refused.Count == 0) return said;
        throw new AmpleException(
            "AMP5817", "The package would lack a file of a tracker: " + string.Join("; ", refused) + ". Put the file back in the project, or write missing silent in the block.");
    }

    /// <summary>What a package lacks of its trackers, a sentence per block.</summary>
    /// <param name="p">The package.</param>
    /// <param name="spec">The language.</param>
    /// <returns>The sentences.</returns>
    public static IReadOnlyList<string> Lacking(TxPackage p, SpecData spec)
    {
        HashSet<string> entries = [.. p.Entries.Select(Logical)];
        List<string> said = [];
        foreach (BlockNode block in Blocks(Song(p, spec)))
        {
            string file = TrackerFiles.Value(block, "file"), folder = string.Empty;
            string? text = TrackerFiles.Value(block, "source", raw: true) is { } source && source.Trim().Length > 0 ? source : null;
            List<string> gone = [];
            if (text is null && file.Length > 0)
            {
                if (TrackerPaths.Beside(string.Empty, file) is not { } path || !entries.Contains(path)) gone.Add(file);
                else if (IsText(path))
                {
                    folder = TrackerPaths.Folder(path);
                    text = p.ReadText(p.Entries.First(e => Logical(e) == path));
                }
            }

            if (text is not null) gone.AddRange(SamplePaths(text).Where(w => Find(entries, folder, w) is null));
            if (gone.Count > 0) said.Add($"{block.Name}: the package has no {string.Join(", ", gone.Select(g => "\"" + g + "\""))}.");
        }

        return said;
    }

    /// <summary>
    /// Keeps every tracker file of a package and its samples together. A sample that is already in the project under another name is still written next to its tracker, and when
    /// the place of one of the files is taken, the tracker goes to the folder of the import with all its samples.
    /// </summary>
    /// <param name="p">The package.</param>
    /// <param name="items">What the import does with every file; changed in place.</param>
    /// <param name="spec">The language.</param>
    /// <param name="folder">The folder of the import.</param>
    /// <param name="same">Whether a place in the project already holds the file with this hash.</param>
    public static void KeepTogether(TxPackage p, List<TxImportItem> items, SpecData spec, string folder, Func<string, string, bool> same)
    {
        Dictionary<string, TxImportItem> byPath = new(StringComparer.Ordinal);
        foreach (TxImportItem item in items.Where(i => i.Entry.Role != AmpleTx.Roles.Settings)) byPath.TryAdd(Logical(item.Entry), item);
        HashSet<TxImportItem> placed = [];
        foreach (BlockNode block in Blocks(Song(p, spec)))
        {
            if (TrackerFiles.Value(block, "samples") is { Length: > 0 } chosen) Whole(Below(byPath, chosen), folder);
            if (TrackerFiles.Value(block, "source", raw: true) is { } source && source.Trim().Length > 0) Inline(block, source, byPath, folder);
        }

        foreach ((string path, TxImportItem main) in byPath.Where(x => IsText(x.Key) || IsModule(x.Key)).ToArray())
        {
            List<(TxImportItem Item, string? Written)> members = [.. Below(byPath, TrackerPaths.SamplesOf(path)).Select(i => (i, (string?)null))];
            if (IsText(path))
            {
                foreach (string written in SamplePaths(p.ReadText(main.Entry)))
                {
                    if (Find(byPath.Keys, TrackerPaths.Folder(path), written) is { } at) members.Add((byPath[at], written));
                }
            }

            main.MapsFolder = false;
            foreach ((TxImportItem item, string? written) in members) if (written is not null) item.MapsFolder = false;
            // the same file elsewhere in the project has no samples next to it
            if (main.Action == "relink" && members.Count > 0) Here(main, path);
            bool moves = main.Action == "relocate" || main.Destination != path || members.Any(m => m.Item.Action == "relocate" && !placed.Contains(m.Item));
            if (!moves)
            {
                foreach ((TxImportItem item, _) in members.Where(m => m.Item.Action == "relink")) Here(item, Logical(item.Entry));
                continue;
            }

            string to = main.Destination != path ? main.Destination : folder + "/" + path;
            if (main.Destination == path) Move(main, to, path, "A sample of this tracker cannot go to its own place, so the tracker goes along with it. Nothing is overwritten.");
            foreach ((TxImportItem item, string? written) in members)
            {
                string from = Logical(item.Entry);
                string? place = written is null ? TrackerPaths.SamplesOf(to) + from[TrackerPaths.SamplesOf(path).Length..] : TrackerPaths.Beside(TrackerPaths.Folder(to), written);
                if (place is null || items.Any(i => i.Entry == item.Entry && i.Destination == place && i.Action is "extract" or "relocate")) continue;
                bool only = !placed.Contains(item) && item.Entry.Info?["usedBy"] is not JsonArray { Count: > 1 };
                TxImportItem use = only ? item : new TxImportItem { Entry = item.Entry };
                if (!only) items.Add(use);
                placed.Add(use);
                Move(use, place, only ? from : string.Empty, $"Goes with the tracker {to}.");
                use.MapsFolder = false;
                if (!same(place, Sha(item.Entry))) continue;
                use.Action = "same";
                use.FoundAt = place;
            }
        }
    }

    /// <summary>The path the song knows a file of a package by: a FLAC entry stands for the WAV it was.</summary>
    /// <param name="e">The entry.</param>
    /// <returns>The path.</returns>
    public static string Logical(TxEntry e) => e.Info?["decodedPath"]?.GetValue<string>() ?? e.Path;

    /// <summary>The plugins of the trackers as a manifest names them, so a person knows what the music wants before it is imported.</summary>
    /// <param name="trackers">The trackers.</param>
    /// <returns>The list.</returns>
    public static JsonArray Manifest(IEnumerable<TxTrackerPlugins> trackers) => new([.. trackers.SelectMany(t => t.Needs.Select(n => (JsonNode)new JsonObject
    {
        ["block"] = t.Block, ["slot"] = n.Slot, ["name"] = n.Name, ["library"] = n.Library, ["format"] = n.Format,
        ["uniqueId"] = n.UniqueId.ToString("x8", System.Globalization.CultureInfo.InvariantCulture),
    }))]);

    private static string Sha(TxEntry e) => e.Info?["wavSha256"]?.GetValue<string>() ?? e.Sha256;

    /// <summary>Whether a file is a tracker text.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for <c>.ampletracker</c>.</returns>
    public static bool IsText(string path) => path.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase);

    private static bool IsModule(string path) => TrackerFormats.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<BlockNode> Blocks(AmpleDocument doc) => doc.Blocks.Where(b => b.Type == "tracker" && !b.Skipped);

    private static AmpleDocument Song(TxPackage p, SpecData spec) =>
        Parser.Parse(p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Song) is { } song ? p.ReadText(song) : string.Empty, spec);

    private static TrackerLoaded? Load(ITxProject s, BlockNode block, CancellationToken token) =>
        TrackerFiles.TryLoad(BuildFiles.Of(s.Root, s.AmpleRoot), block, TrackerLimits.Default, token).Loaded;

    // the paths a text writes, in their order; what a fill line plays has no part in it
    private static List<string> SamplePaths(string text)
    {
        List<string> paths = [];
        _ = TrackerText.Parse(
            text,
            path =>
            {
                if (!paths.Contains(path, StringComparer.Ordinal)) paths.Add(path);
                return null;
            },
            TrackerLimits.Default,
            CancellationToken.None);
        return paths;
    }

    // as the player finds a sample: next to the text first, then from the project
    private static string? Find(IReadOnlyCollection<string> entries, string folder, string written) =>
        new[] { TrackerPaths.Beside(folder, written), TrackerPaths.Beside(string.Empty, written) }.OfType<string>().FirstOrDefault(entries.Contains);

    private static List<TxImportItem> Below(Dictionary<string, TxImportItem> byPath, string folder)
    {
        string prefix = folder.Replace('\\', '/').Trim('/') + "/";
        return [.. byPath.Where(x => x.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(x => x.Value)];
    }

    // a folder the song names: its files stay in one folder, or go to one other
    private static void Whole(List<TxImportItem> files, string folder)
    {
        bool moves = files.Any(i => i.Action == "relocate");
        foreach (TxImportItem item in files)
        {
            string path = Logical(item.Entry);
            if (moves && item.Action != "relocate") Move(item, folder + "/" + path, path, "Goes with the other samples of its folder.");
            else if (item.Action == "relink") Here(item, path);
        }
    }

    // a text in the song: its paths are in the song, so a file that moves is changed there, each on its own
    private static void Inline(BlockNode block, string source, Dictionary<string, TxImportItem> byPath, string folder)
    {
        foreach (string written in SamplePaths(source))
        {
            if (Find(byPath.Keys, string.Empty, written) is { } at) byPath[at].MapsFolder = false;
        }

        if (TrackerFiles.Value(block, "samples").Length > 0) return;
        List<TxImportItem> own = Below(byPath, TrackerPaths.SamplesOf(block.Name));
        Whole(own, folder);
        foreach (TxImportItem item in own.Where(i => i.Action == "relocate"))
        {
            item.Note += $" Write samples \"{TrackerPaths.Folder(item.Destination)}\" in the block {block.Name}: its own folder is taken by other files.";
        }
    }

    private static void Here(TxImportItem item, string path)
    {
        item.Action = "extract";
        item.Destination = path;
        item.OldReference = string.Empty;
        item.FoundAt = null;
        item.Note = "Extracted from the package: a tracker finds its samples by their place.";
    }

    private static void Move(TxImportItem item, string to, string from, string note)
    {
        item.Action = "relocate";
        item.Destination = to;
        item.OldReference = from;
        item.FoundAt = null;
        item.Note = note;
    }
}
