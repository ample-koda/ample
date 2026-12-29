using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Plugins.Package;

/// <summary>What the user chose for an import.</summary>
/// <param name="Package">The package, in the project or at an absolute path.</param>
/// <param name="Mode"><c>anyway</c> (use this environment and keep a record of the differences), <c>convert</c> (apply the deterministic conversions) or <c>new-project</c> (a new project made from the package).</param>
/// <param name="TargetFolder">An existing project folder to import into (default: the open project); not used by <c>new-project</c>.</param>
/// <param name="NewFolder">The folder of the new project (for <c>new-project</c>).</param>
/// <param name="ProjectName">The name of the new project.</param>
/// <param name="SongName">The file name of the imported song (without extension).</param>
/// <param name="PreferEmbedded">Use the files in the package even when an installed pack has the same content.</param>
/// <param name="Overrides">Where the user wants a file extracted instead of the suggestion (package path to project path).</param>
internal sealed record TxImportRequest(string Package, string Mode, string? TargetFolder, string? NewFolder, string? ProjectName, string? SongName,
    bool PreferEmbedded, IReadOnlyDictionary<string, string>? Overrides)
{
    /// <summary>Gets the folder of the project where the sounds of the package go (null: the places they have in the package). A sound the project has already is used where it is.</summary>
    public string? SamplesFolder { get; init; }

    /// <summary>Gets the <c>fingerprint</c> of the plan the person looked at: the import stops when the plan is another one by now (null: nobody looked at a plan).</summary>
    public string? Shown { get; init; }
}

/// <summary>What an import does with one file of the package.</summary>
internal sealed class TxImportItem
{
    public TxEntry Entry { get; init; } = null!;

    /// <summary>
    /// <c>same</c>, <c>relink</c>, <c>pack-installed</c>, <c>extract</c>, <c>relocate</c> (the wanted place is taken by another file) or <c>kept</c> (the project has its own
    /// plugin settings; those of the package are not used).
    /// </summary>
    public string Action { get; set; } = "extract";

    /// <summary>Gets the project-relative place the song will use afterwards.</summary>
    public string Destination { get; set; } = string.Empty;

    /// <summary>Gets the place in the project the file has when nothing is in the way.</summary>
    public string Wanted { get; init; } = string.Empty;

    public string? FoundAt { get; set; }

    public string Note { get; set; } = string.Empty;

    /// <summary>What a reference to this file in the song looked like, and what it must become (empty when nothing changes).</summary>
    public string OldReference { get; set; } = string.Empty;

    /// <summary>Whether the folder of the file moves with it in the song. False for a file that the song names by itself: its neighbours may stay where they are.</summary>
    public bool MapsFolder { get; set; } = true;

    /// <summary>Gets a value indicating whether the person chooses the folder of this file: a sound the song names, so the song can follow it.</summary>
    public bool Sound { get; init; }
}

/// <summary>The import side of <c>.ampletx</c>: opening a package read-only, comparing it with this environment, matching its files by SHA-256 and making an editable project of it.</summary>
internal static partial class TxImport
{
    /// <summary>Opens a package (a plain <c>.ampletx</c> or one in a zip) without changing it. Dispose it: a zip leaves a temporary file until then.</summary>
    public static TxPackage Open(ITxTarget s, string path)
    {
        string full = Path.IsPathRooted(path) ? Path.GetFullPath(path) : ProjectPath.Resolve(s.Fs, s.Root, path);
        if (!File.Exists(full))
        {
            throw new AmpleException("AMP5441", $"There is no package at {path}.");
        }

        string folder = Path.Combine(s.Root, ProjectLayout.AmpleFolder, "tmp", "tx-open-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..10]);
        return TxPackage.OpenAny(full, folder);
    }

    /// <summary>The read-only view of a package: what it is, what is in it, whether it has a master.</summary>
    public static JsonObject Inspect(TxPackage p)
    {
        JsonObject m = p.Manifest;
        TxEntry? song = p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Song);
        TxEntry? master = p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Master);
        return new JsonObject
        {
            ["readOnly"] = true,
            ["file"] = Path.GetFileName(p.FilePath),
            ["packageSha256"] = p.FileSha256(),
            ["packageSize"] = new FileInfo(p.FilePath).Length,
            ["format"] = p.Version,
            ["kind"] = p.Kind,
            ["created"] = m["created"]?.DeepClone(),
            ["application"] = m["application"]?.DeepClone(),
            ["project"] = m["project"]?.DeepClone(),
            ["settings"] = m["settings"]?.DeepClone(),
            ["settingsFingerprint"] = m["settingsFingerprint"]?.DeepClone(),
            ["dependencies"] = m["dependencies"]?.DeepClone(),
            ["derived"] = m["derived"]?.DeepClone(),
            ["warnings"] = m["warnings"]?.DeepClone(),
            ["master"] = m["master"]?.DeepClone(),
            ["masterAvailable"] = master is not null,
            ["song"] = song?.Path,
            ["songText"] = song is null ? null : p.ReadText(song),
            ["entries"] = new JsonArray([.. p.Entries.Select(e => (JsonNode)new JsonObject { ["path"] = e.Path, ["role"] = e.Role, ["size"] = e.Size, ["sha256"] = e.Sha256, ["mediaType"] = e.MediaType, ["originalName"] = e.OriginalName, ["originalPath"] = e.OriginalPath, ["encoding"] = e.Encoding, ["info"] = e.Info?.DeepClone() })]),
        };
    }

    /// <summary>Takes the embedded master out of the package into a temporary file, so it can be played without building anything.</summary>
    public static string MasterFile(ITxTarget s, TxPackage p)
    {
        TxEntry master = p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Master) ?? throw new AmpleException("AMP5442", "This package has no master preview.");
        string folder = Path.Combine(s.Root, ProjectLayout.AmpleFolder, "tmp", "tx-master");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, master.Sha256 + ".wav");
        foreach (string old in Directory.EnumerateFiles(folder).Where(f => f != file)) AtomicFile.TryDelete(old);   // masters of packages that were looked at before
        if (!File.Exists(file) || TxFiles.Sha(file) != master.Sha256)
        {
            string part;
            using (FileStream target = AtomicFile.CreateTemp(file, out part))   // a random name made exclusively (issue #2546)
            {
                try
                {
                    p.CopyTo(master, target);
                }
                catch
                {
                    target.Dispose();
                    AtomicFile.TryDelete(part);
                    throw;
                }
            }

            AtomicFile.MoveOrDelete(part, file, overwrite: true);
        }

        return file;
    }

    // ---- the comparison with this environment ----

    private static JsonObject Diff(string code, string severity, string category, string message, string impact) => new() { ["code"] = code, ["severity"] = severity, ["category"] = category, ["message"] = message, ["impact"] = impact };

    /// <summary>What differs between the package and this environment, in plain words, with what it can mean for the result.</summary>
    public static JsonArray Compare(ITxTarget s, TxPackage p, string targetRoot)
    {
        JsonArray list = [];
        JsonObject m = p.Manifest;
        if (p.Version > AmpleTx.FormatVersion)
        {
            list.Add(Diff("format-newer", "error", "format", $"The package uses .ampletx format {p.Version}; this AMPLE reads format {AmpleTx.FormatVersion}.", "It cannot be read reliably. Open it with a newer AMPLE."));
        }
        else if (p.Version < AmpleTx.FormatVersion)
        {
            list.Add(Diff("format-older", "info", "format", $"The package uses the older .ampletx format {p.Version}.", "It is read as it is."));
        }

        long amplet = m.Field("format").Number("amplet") ?? 0;
        if (amplet != ProjectLayout.CurrentFormatVersion)
        {
            list.Add(Diff("amplet-format", amplet > ProjectLayout.CurrentFormatVersion ? "error" : "warning", "format", $"The song format of the package is {amplet}, this AMPLE uses {ProjectLayout.CurrentFormatVersion}.", "The song text may use things this version does not understand."));
        }

        string spec = m.Field("format").Text("spec") ?? string.Empty;
        if (spec.Length > 0 && spec != s.Spec.Version)
        {
            list.Add(Diff("spec-version", "warning", "language", $"The language data of the package is version {spec}, this AMPLE has {s.Spec.Version}.", "Block parameters or ports may have been added or changed."));
        }

        JsonNode? needs = m.Field("dependencies");
        foreach (IGrouping<string, JsonNode?> group in needs.List("blocks").GroupBy(b => b.Need("type"), StringComparer.Ordinal))
        {
            string recorded = group.First().Text("templateVersion") ?? string.Empty;
            if (!s.Spec.Templates.TryGetValue(group.Key, out TemplateSpec? current))
            {
                list.Add(Diff("block-missing", "error", "blocks",
                    $"The block type {group.Key} (used by {string.Join(", ", group.Select(b => b.Need("name")))}) does not exist in this AMPLE.",
                    "Those blocks cannot be built."));
            }
            else if (recorded.Length > 0 && recorded != current.Class + "@" + current.Version)
            {
                list.Add(Diff("template-version", "warning", "blocks",
                    $"The block type {group.Key} was {recorded} in the package and is {current.Class}@{current.Version} here.",
                    "Its parameters or behaviour may have changed."));
            }
        }

        foreach (JsonNode? r in needs.List("renderers"))
        {
            string id = r.Need("id"), version = r.Text("version") ?? string.Empty;
            IBlockRenderer? current = BuiltInRenderers.All.FirstOrDefault(x => x.Id == id);
            if (current is null && !id.StartsWith("builtin.", StringComparison.Ordinal))
            {
                continue;
            }

            if (current is null)
            {
                list.Add(Diff("renderer-missing", "warning", "renderer", $"The renderer {id} {version} of the package is not part of this AMPLE.", "Blocks that used it will not render the same."));
            }
            else if (current.Version != version)
            {
                list.Add(Diff("renderer-version", "warning", "renderer",
                    $"The renderer {id} was version {version} in the package and is version {current.Version} here.",
                    "The audio of the blocks that use it can differ from the package."));
            }
        }

        if (needs.List("plugins") is { Count: > 0 } plugins)
        {
            (IReadOnlyList<Ample.Plugins.DiscoveredPlugin> found, _) = Ample.Plugins.PluginHost.Discover(Ample.Plugins.Analysis.AudioTranscriptionJob.InstalledPluginFolders(s.AmpleRoot));
            foreach (JsonNode? pl in plugins)
            {
                string id = pl.Need("id"), version = pl.Text("version") ?? string.Empty;
                Ample.Plugins.DiscoveredPlugin? have = found.FirstOrDefault(x => x.Manifest.Id == id);
                if (have is null)
                {
                    list.Add(Diff("plugin-missing", "error", "plugins", $"The plugin {id} {version} is not installed.", "The blocks that use it cannot be built until it is installed."));
                }
                else if (have.Manifest.Version != version)
                {
                    list.Add(Diff("plugin-version", "warning", "plugins", $"The plugin {id} was {version} in the package and is {have.Manifest.Version} here.", "Its output can differ."));
                }
            }
        }

        long rate = m.Field("settings").Field("render").Number("sampleRate") ?? 44100;
        if (rate != 44100)
        {
            list.Add(Diff("sample-rate", "warning", "settings", $"The package was rendered at {rate} Hz; this AMPLE renders at 44100 Hz.", "Timing and pitch of resampled material can differ slightly."));
        }

        // security-ok: the destination was checked by SafeDestination (planning) before it comes here
        string targetSettings = Path.Combine(targetRoot, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        if (File.Exists(targetSettings))
        {
            ProjectManifest pm = ProjectFile.Load(targetSettings);
            string packageSeed = m.Field("settings").Field("project").Text("masterSeed") ?? string.Empty;
            if (packageSeed.Length > 0 && packageSeed != pm.MasterSeed.ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                list.Add(Diff("project-seed", "info", "settings", "The master seed of the target project is not the one of the project the package came from.", "Blocks without a seed of their own follow the master seed written in the song itself, which the package keeps."));
            }
        }

        foreach (JsonNode? model in needs.List("models"))
        {
            string reference = model.Text("reference") ?? string.Empty;
            string sha = model.Text("subsetOf") ?? model.Need("sha256");
            string? installed = reference.StartsWith("pack:", StringComparison.Ordinal) ? FindPack(s, targetRoot, reference["pack:".Length..], model.Need("file")) : null;
            if (installed is not null && Sha(installed) != sha)
            {
                list.Add(Diff("model-differs", "warning", "models",
                    $"The installed {reference} is not the same file as the one in the package (the SHA-256 differs).",
                    "Sounds made with it will not be identical. The package has its own copy, which can be extracted."));
            }
        }

        foreach (string lacks in TxTrackers.Lacking(p, s.Spec))
        {
            list.Add(Diff("AMP5817", "warning", "package", lacks, "The tracker cannot play until the file is in the project."));
        }

        foreach (IGrouping<string, JsonNode?> tracker in needs.List("trackerPlugins").GroupBy(x => x.Field("block")?.ToString() ?? string.Empty, StringComparer.Ordinal))
        {
            string wanted = string.Join(", ", tracker.Select(x => $"{x.Field("name")} (slot {x.Field("slot")}, {x.Field("library")})"));
            list.Add(Diff(
                "tracker-plugins", "info", "plugins", $"The tracker {tracker.Key} plays plugins of the computer it was made on: {wanted}.",
                "A slot without its plugin stops the build, unless the block says missing silent or names another plugin for the slot."));
        }

        foreach (JsonNode? block in needs.List("blockPlugins"))
        {
            bool sound = block.Field("sound")?.ToString() == "true";
            list.Add(Diff(
                "block-plugin", sound ? "info" : "warning", "plugins", $"The block {block.Field("block")} plays the plugin {block.Field("plugin")} {block.Field("version")}.",
                sound ? "Its sound is in the package; to change the block the plugin must be installed." : "Its sound is not in the package: without the plugin the song does not build."));
        }

        if (p.Kind == "derived")
        {
            list.Add(Diff("derived", "info", "package", "This is a Derived package: parts of the original graph are baked into audio inputs.", "The editable project starts at those audio inputs; the original blocks before them are not in the package and are not made up."));
        }

        return list;
    }

    private static string? FindPack(ITxTarget s, string targetRoot, string reference, string entryPath)
    {
        string rel = entryPath.StartsWith("packs/", StringComparison.Ordinal) ? entryPath["packs/".Length..] : reference;
        PackLookup lookup = AmpleHome.LookupPackFile(AmpleHome.DefaultPath(), s.AmpleRoot, targetRoot, rel);
        return lookup.Path;
    }

    private static string Sha(string file) => TxFiles.Sha(file);

    // ---- matching the files ----

    /// <summary>Works out what to do with every file of the package: nothing (identical file in the same place), relink (identical file elsewhere or in an installed pack), or extract (to a place that is free).</summary>
    public static List<TxImportItem> PlanItems(ITxTarget s, TxPackage p, string targetRoot, bool targetExists, TxImportRequest r)
    {
        Dictionary<long, List<string>> bySize = [];
        if (targetExists)
        {
            foreach (string file in Ample.Audio.IO.LinkWalk.Files(targetRoot))
            {
                string relative = Path.GetRelativePath(targetRoot, file).Replace('\\', '/');
                // security-ok: a relative path that comes from listing a folder or a package, already canonical (no text from a caller)
                if (relative.StartsWith(ProjectLayout.AmpleFolder + "/", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("out/", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("exports/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                long size = new FileInfo(file).Length;
                if (!bySize.TryGetValue(size, out List<string>? list))
                {
                    bySize[size] = list = [];
                }

                list.Add(file);
            }
        }

        Dictionary<string, string> shaCache = new(StringComparer.OrdinalIgnoreCase);
        string HashOf(string file) => shaCache.TryGetValue(file, out string? v) ? v : shaCache[file] = Sha(file);
        TxEntry[] files = [.. p.Entries.Where(x => x.Role is not (AmpleTx.Roles.Song or AmpleTx.Roles.Master) && !TxPlugins.IsSound(x))];
        string baseName = BaseName(p);
        string? chosenFolder = SamplesFolder(targetRoot, r.SamplesFolder);
        (HashSet<TxEntry> sounds, string shared) = Sounds(p, files, s.Spec);
        // security-ok: the places are those of SafeDestination, or below the folder of the import
        string At(string place) => Path.Combine(targetRoot, place.Replace('/', Path.DirectorySeparatorChar));
        bool Same(string place, string sha) => targetExists && File.Exists(At(place)) && HashOf(At(place)) == sha;
        bool Busy(string place, string sha) => targetExists && (File.Exists(At(place)) || Directory.Exists(At(place))) && !Same(place, sha);

        // the folder for what cannot have its own place: one where every file is free, or there already because this package was imported before
        string Aside(string above)
        {
            string free = $"{above}/{baseName}";
            for (int n = 2; files.Any(e => Busy($"{free}/{TxTrackers.Logical(e)}", TxTrackers.Sha(e))); n++) free = $"{above}/{baseName}-{n}";
            return free;
        }

        string aside = Aside("imported"), asideOfSounds = chosenFolder is null ? aside : Aside(chosenFolder);

        List<TxImportItem> items = [];
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase) { SongPlace(targetRoot, targetExists, p, r) };
        foreach (TxEntry e in files)
        {
            string logical = TxTrackers.Logical(e);   // a FLAC entry becomes the WAV the song refers to
            string logicalSha = TxTrackers.Sha(e);
            long logicalSize = e.Info.Number("wavSize") ?? e.Size;
            string kind = e.Info.Text("kind") ?? (e.Path.StartsWith("packs/", StringComparison.Ordinal) ? "pack" : e.Path.StartsWith("external/", StringComparison.Ordinal) ? "external" : "project");
            bool pack = kind == "pack", settings = e.Role == AmpleTx.Roles.Settings;
            string wanted = settings ? ProjectLayout.AmpleFolder + "/plugin-settings.json" : pack ? PackDestination(e) : logical;
            if (chosenFolder is not null && sounds.Contains(e)) wanted = $"{chosenFolder}/{(pack || !wanted.StartsWith(shared, StringComparison.Ordinal) ? wanted : wanted[shared.Length..])}";
            if (r.Overrides is not null && r.Overrides.TryGetValue(e.Path, out string? chosen))
            {
                wanted = chosen;
            }

            // the path comes from the package (anyone can make one), or from an override: it must stay inside the project and out of its private folder
            wanted = SafeDestination(targetRoot, wanted, settings && wanted == ProjectLayout.AmpleFolder + "/plugin-settings.json");
            string says = settings ? string.Empty : pack ? e.OriginalPath : logical;   // how the song names it; it never names the settings of plugins
            TxImportItem item = new() { Entry = e, Wanted = wanted, Destination = wanted, OldReference = says, Sound = sounds.Contains(e) };
            string? installed = pack && !r.PreferEmbedded ? FindPack(s, targetRoot, e.OriginalPath.StartsWith("pack:", StringComparison.Ordinal) ? e.OriginalPath["pack:".Length..] : e.OriginalPath, logical) : null;
            string? subsetOf = e.Info.Text("subsetOf");
            bool free = !taken.Contains(wanted) && !Busy(wanted, logicalSha);
            if (installed is not null && HashOf(installed) == (subsetOf ?? logicalSha))
            {
                item.Action = "pack-installed";
                item.Destination = e.OriginalPath;
                item.FoundAt = "an installed pack";
                item.Note = subsetOf is not null ? "The SoundFont this subset was made from is installed as a pack; the song keeps using the "
                    + "pack, nothing is written." : "The same file is installed as a pack; the song keeps using the pack, nothing is written.";
                item.OldReference = string.Empty;
            }
            else if (free && Same(wanted, logicalSha))
            {
                item.Action = "same";
                item.FoundAt = wanted;
                item.Note = "The identical file is already in the project at this path.";
            }
            else if (settings && !free)
            {
                item.Action = "kept";
                item.FoundAt = wanted;
                item.Note = "The project keeps its own settings of plugins; those of the package are not used.";
            }
            else if (!free)
            {
                string beside = item.Sound ? asideOfSounds : aside, place = $"{beside}/{logical}";
                for (int n = 2; taken.Contains(place); n++) place = $"{beside}/{n}/{logical}";
                bool there = Same(place, logicalSha);
                item.Action = there ? "same" : "relocate";
                item.Destination = place;
                item.FoundAt = there ? place : null;
                item.Note = there ? $"There is another file at {wanted}; the identical file is already at {place} and the song is changed to use it."
                    : $"There is another file at {wanted}; the file of the package goes to {place} and the song is changed to use it. Nothing is overwritten.";
            }
            else if (!settings && targetExists && bySize.TryGetValue(logicalSize, out List<string>? same)
                && same.OrderBy(f => f == At(logical) ? 0 : 1).FirstOrDefault(f => HashOf(f) == logicalSha) is { } match)   // where the song looks for it already, when it is there
            {
                item.Action = "relink";
                item.FoundAt = Path.GetRelativePath(targetRoot, match).Replace('\\', '/');
                item.Destination = item.FoundAt;
                item.Note = $"The identical file exists at {item.FoundAt}; the song is changed to use it instead of writing a copy.";
            }
            else
            {
                item.Action = "extract";
                item.Note = pack ? $"Not installed as a pack: extracted to {wanted} and the song is changed to use it." : "Extracted from the package.";
            }

            if (item.OldReference == item.Destination) item.OldReference = string.Empty;
            if (item.Action is "extract" or "relocate" or "same") taken.Add(item.Destination);
            items.Add(item);
        }

        TxTrackers.KeepTogether(p, items, s.Spec, asideOfSounds, Same);
        KeepFolders(p, items, asideOfSounds, Same);
        MoveTexts(p, items, aside, Same);
        return items;
    }

    private static string BaseName(TxPackage p)
    {
        string name = NotInName().Replace(Path.GetFileNameWithoutExtension(p.FilePath).Replace(".ampletx", string.Empty, StringComparison.Ordinal), "-").Trim('.', '-');
        return name.Length > 0 ? name : "package";
    }

    /// <summary>The folder a person chose for the sounds, as a clean path in the project, or null when none was chosen.</summary>
    /// <param name="targetRoot">The project.</param>
    /// <param name="folder">The folder as written.</param>
    /// <returns>The path with '/'.</returns>
    /// <exception cref="AmpleException">AMP5285 for a name the song cannot write or a folder AMPLE itself fills; AMP5201 for a place outside the project.</exception>
    private static string? SamplesFolder(string targetRoot, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        string clean = folder.Trim().Replace('\\', '/');
        if (!Path.IsPathRooted(clean) && !FolderName().IsMatch(clean))
        {
            throw new AmpleException("AMP5285", $"The folder for the samples '{folder}': use letters, digits, - _ . and / only, because the song writes this name without quotes.");
        }

        if (ProjectPath.IsPrivate(clean) || SteeringFiles.Steers(clean + "/x"))
        {
            throw new AmpleException("AMP5201", $"The samples cannot go to '{folder}': AMPLE, git, an assistant or an editor keeps its own files there. Choose another folder.");
        }

        string place = SafeDestination(targetRoot, clean, false).TrimEnd('/');
        if (place is "" or ".") throw new AmpleException("AMP5285", "Give a folder in the project for the samples, for example samples/song.");
        if (place.Split('/')[0].ToLowerInvariant() is "out" or "exports")
        {
            throw new AmpleException("AMP5285", $"The folder for the samples cannot be in {place.Split('/')[0]}: AMPLE writes its own files there.");
        }

        return place;
    }

    // the sounds that can go to another folder: what a text of the package names, by itself or through its folder, and what a tracker or an .sfz among them finds next to it. The
    // second value is the folder they share, that does not have to come along; a folder the song names keeps its files under it.
    private static (HashSet<TxEntry> Sounds, string Shared) Sounds(TxPackage p, TxEntry[] files, SpecData spec)
    {
        static string Said(TxEntry e) => e.OriginalPath.StartsWith("pack:", StringComparison.Ordinal) ? e.OriginalPath : TxTrackers.Logical(e);
        static IEnumerable<string> Above(string path)
        {
            for (int at = path.LastIndexOf('/'); at > 0; at = path.LastIndexOf('/', at - 1)) yield return path[..at];
        }

        IReadOnlyList<string> own = TxTrackers.OwnFolders(p, spec);
        TxEntry[] can = [.. files.Where(e => e.Role != AmpleTx.Roles.Settings && !FileReferences.NamesFiles(e.Path) && !own.Any(f => Said(e).StartsWith(f + "/", StringComparison.Ordinal)))];
        HashSet<string> paths = [.. can.Select(Said)], named = new(StringComparer.Ordinal);
        paths.UnionWith(can.SelectMany(e => Above(Said(e))));
        foreach (string text in Texts(p)) named.UnionWith(FileReferences.Named(text, paths));
        HashSet<TxEntry> sounds = [.. can.Where(e => named.Contains(Said(e)) || Above(Said(e)).Any(named.Contains))];
        if (sounds.Any(e => TxTrackers.FindsOthers(e.Path))) sounds.UnionWith(can);
        string[] places = [.. sounds.Select(Said).Where(x => !x.StartsWith("pack:", StringComparison.Ordinal))];
        if (places.Length == 0) return (sounds, string.Empty);
        string? shared = Above(places[0]).FirstOrDefault(f => places.All(x => x.StartsWith(f + "/", StringComparison.Ordinal)));
        if (shared is not null) shared = Above(shared + "/x").LastOrDefault(named.Contains) ?? shared;
        return (sounds, shared is null ? string.Empty : shared + "/");
    }

    // every folder above a file of the package, as the song names it, with the folder it has after the import
    private static IEnumerable<(string Old, string New)> Folders(TxImportItem item)
    {
        string old = Says(item), now = item.OldReference.Length > 0 ? item.Destination : old;
        while (old.LastIndexOf('/') is > 0 and var a && now.LastIndexOf('/') is > 0 and var b && old[(a + 1)..] == now[(b + 1)..])
        {
            (old, now) = (old[..a], now[..b]);
            yield return (old, now);
        }

        // the names differ here: whatever is above has no one place any more
        while (old.LastIndexOf('/') is > 0 and var up)
        {
            old = old[..up];
            yield return (old, string.Empty);
        }
    }

    private static string Says(TxImportItem item) => item.Entry.OriginalPath.StartsWith("pack:", StringComparison.Ordinal) ? item.Entry.OriginalPath : TxTrackers.Logical(item.Entry);

    private static IEnumerable<string> Texts(TxPackage p) => p.Entries
        .Where(e => e.Role == AmpleTx.Roles.Song || (e.MediaType == "text/plain" && e.Encoding == "text" && FileReferences.NamesFiles(e.Path))).Select(p.ReadText);

    // a folder of sounds the song names (a kit, a set) has all its files in one place: when one cannot be where the others are, all go to the folder of the import
    private static void KeepFolders(TxPackage p, List<TxImportItem> items, string aside, Func<string, string, bool> same)
    {
        TxImportItem[] files = [.. items.Where(i => i.MapsFolder && i.Entry.Role != AmpleTx.Roles.Settings)];
        string[] split = [.. files.SelectMany(Folders).Distinct().GroupBy(f => f.Old, StringComparer.Ordinal).Where(g => g.Count() > 1 || g.First().New.Length == 0).Select(g => g.Key)];
        if (split.Length == 0) return;
        HashSet<string> named = new(StringComparer.Ordinal);
        string[] folders = [.. files.SelectMany(Folders).Select(f => f.Old).Distinct()];   // all of them: samples/kit names that folder, not the one above it
        foreach (string text in Texts(p)) named.UnionWith(FileReferences.Named(text, folders));
        named.IntersectWith(split);
        foreach (string folder in named.OrderBy(f => f.Length).ThenBy(f => f, StringComparer.Ordinal))
        {
            TxImportItem[] all = [.. files.Where(i => Says(i).StartsWith(folder + "/", StringComparison.Ordinal))];
            bool own = all.All(i => i.Action is not "relocate" && (i.Destination == i.Wanted || i.Action is "relink"))
                && all.All(i => i.Wanted.EndsWith(Says(i)[folder.Length..], StringComparison.Ordinal));
            foreach (TxImportItem item in all)
            {
                string place = own ? item.Wanted : $"{aside}/{TxTrackers.Logical(item.Entry)}";
                if (item.Destination == place && item.Action != "relink") continue;
                item.Destination = place;
                item.Action = same(place, TxTrackers.Sha(item.Entry)) ? "same" : own ? "extract" : "relocate";
                item.FoundAt = item.Action == "same" ? place : null;
                item.OldReference = Says(item) == place ? string.Empty : Says(item);
                item.Note = $"Goes to {place} with the other sounds of its folder. Nothing is overwritten.";
            }
        }
    }

    // a module, a sequence or an imported song that is in the project already names the files of the project: when a file it names has another place now, it needs a copy of its own
    private static void MoveTexts(TxPackage p, List<TxImportItem> items, string aside, Func<string, string, bool> same)
    {
        TxImportItem[] texts = [.. items.Where(i => i.Entry.MediaType == "text/plain" && i.Entry.Encoding == "text" && FileReferences.NamesFiles(i.Entry.Path))];
        for (bool moved = true; moved;)
        {
            moved = false;
            List<(string Old, string New)> references = References(items);
            if (references.Count == 0) return;
            foreach (TxImportItem item in texts.Where(i => i.Action is "same" or "relink"))
            {
                if (FileReferences.Named(p.ReadText(item.Entry), references.Select(c => c.Old)).Count == 0) continue;
                string logical = TxTrackers.Logical(item.Entry), place = $"{aside}/{logical}";
                for (int n = 2; same(place, item.Entry.Sha256) || items.Any(i => i != item && string.Equals(i.Destination, place,
                    StringComparison.OrdinalIgnoreCase)); n++) place = $"{aside}/{n}/{logical}";
                item.Action = "relocate";
                item.Destination = place;
                item.OldReference = logical;
                item.FoundAt = null;
                item.Note = $"It names a file that has another place now, so the song uses a changed copy at {place}. The file of the project stays as it is.";
                moved = true;
            }
        }
    }

    [GeneratedRegex(@"^[\w.-]+(?:/[\w.-]+)*/?\z", RegexOptions.CultureInvariant)]
    private static partial Regex FolderName();

    [GeneratedRegex(@"[^\w.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex NotInName();

    private static string PackDestination(TxEntry e) => (e.Path.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase) || e.Path.EndsWith(".sf3",
        StringComparison.OrdinalIgnoreCase)) ? "soundfonts/" + Path.GetFileName(e.Path) : e.Path;

    /// <summary>The changes to the song text that follow from relinking and relocating files: what the song said, and what it must say now.</summary>
    public static List<(string Old, string New)> References(IEnumerable<TxImportItem> items)
    {
        TxImportItem[] all = [.. items];
        IEnumerable<(string Old, string New)> files = all
            .Where(x => x.OldReference.Length > 0 && x.OldReference != x.Destination && x.Action is not ("pack-installed" or "kept")).Select(i => (i.OldReference, i.Destination));
        // a folder has another place only when all its files went there together
        IEnumerable<(string Old, string New)> folders = all.Where(i => i.MapsFolder && i.Entry.Role != AmpleTx.Roles.Settings).SelectMany(Folders).Distinct()
            .GroupBy(f => f.Old, StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.First()).Where(f => f.New.Length > 0 && f.New != f.Old);
        return [.. files.Concat(folders).Distinct().OrderByDescending(x => x.Old.Length)];
    }

    /// <summary>The most characters <see cref="Rewrite"/> adds to a text: as much as the largest text file of a project that is read whole.</summary>
    internal const long MaxGrowth = ProjectPath.MaxTextBytes;

    /// <summary>
    /// Applies the reference changes to a text, in one pass: a reference that was changed is not changed again. Only what names a file is changed
    /// (<see cref="FileReferences"/>): a comment, a text and a connection are not references. The new reference comes from the package and
    /// is taken as it is written: in a replacement pattern <c>$_</c> stands for the whole
    /// line, and four files named with it made a song of 32 MB (security finding 219).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="changes">What the text says and what it must say, the longest first.</param>
    /// <param name="maxGrowth">The most characters that are added in all.</param>
    /// <returns>The text with the changes.</returns>
    /// <exception cref="AmpleException">AMP5421 when the text would grow by more than <paramref name="maxGrowth"/>.</exception>
    public static string Rewrite(string text, IReadOnlyList<(string Old, string New)> changes, long maxGrowth = MaxGrowth)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(changes);
        return FileReferences.Rewrite(text, changes, maxGrowth);
    }

    // ---- the plan ----

    /// <summary>The impact of an import, before anything is written.</summary>
    public static JsonObject Plan(ITxTarget s, TxPackage p, TxImportRequest r) => Look(s, p, r).Plan;

    private static (JsonObject Plan, List<TxImportItem> Items, List<(string Old, string New)> References) Look(ITxTarget s, TxPackage p, TxImportRequest r)
    {
        (string targetRoot, bool exists) = Target(s, r);
        JsonArray differences = exists ? Compare(s, p, targetRoot) : Compare(s, p, s.Root);
        List<TxImportItem> items = PlanItems(s, p, targetRoot, exists, r);
        List<(string Old, string New)> references = References(items);
        bool blocked = differences.Any(d => d!["severity"]!.GetValue<string>() == "error");
        JsonArray conversions = new([.. references.Select(c => (JsonNode)new JsonObject { ["kind"] = "reference", ["description"] = $"{c.Old} becomes {c.New} in the song" })]);
        TxEntry song = SongOf(p);
        string songName = SongPlace(targetRoot, exists, p, r);
        JsonObject o = new()
        {
            ["package"] = Path.GetFileName(p.FilePath),
            ["kind"] = p.Kind,
            ["target"] = exists ? targetRoot : r.NewFolder,
            ["song"] = new JsonObject { ["from"] = song.Path, ["to"] = songName },
            ["differences"] = differences,
            ["compatible"] = !blocked,
            ["assets"] = new JsonArray([.. items.Select(i => (JsonNode)new JsonObject
            {
                ["path"] = i.Entry.Path,
                ["role"] = i.Entry.Role,
                ["size"] = i.Entry.Size,
                ["sha256"] = i.Entry.Sha256,
                ["originalName"] = i.Entry.OriginalName,
                ["originalPath"] = i.Entry.OriginalPath,
                ["action"] = i.Action,
                ["destination"] = i.Destination,
                ["foundAt"] = i.FoundAt,
                ["note"] = i.Note,
            })]),
            ["conversions"] = conversions,
            ["changes"] = ChangedLines(p, items, references, songName),
            ["samples"] = new JsonObject
            {
                ["count"] = items.Count(i => i.Sound),
                ["bytes"] = items.Where(i => i.Sound).Sum(i => i.Entry.Size),
                ["reused"] = items.Count(i => i.Sound && i.Action is "same" or "relink" or "pack-installed"),
                ["folder"] = SamplesFolder(targetRoot, r.SamplesFolder),
                ["suggested"] = "samples/" + BaseName(p),
            },
            ["options"] = new JsonObject
            {
                ["anyway"] = !blocked && references.Count == 0,   // it changes no text, so every file must be where the text looks for it
                ["convert"] = !blocked && references.Count > 0,
                ["newProject"] = !blocked,   // a new project is of this AMPLE too, so what is missing here is missing there
                ["doNotImport"] = true,
            },
            ["summary"] = new JsonObject
            {
                ["same"] = items.Count(i => i.Action == "same"),
                ["kept"] = items.Count(i => i.Action == "kept"),
                ["relink"] = items.Count(i => i.Action is "relink" or "pack-installed"),
                ["extract"] = items.Count(i => i.Action is "extract" or "relocate"),
                ["extractBytes"] = items.Where(i => i.Action is "extract" or "relocate").Sum(i => i.Entry.Size),
            },
        };
        o["fingerprint"] = Fingerprint(p, o);
        return (o, items, references);
    }

    // of everything the plan says and everything in the package. The way of importing is not in it (anyway and convert have one plan); a new project has another target and so another plan
    private static string Fingerprint(TxPackage p, JsonObject plan)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string text) => hash.AppendData(Encoding.UTF8.GetBytes(text + "\n"));
        Add(plan.ToJsonString());
        Add(p.Manifest.ToJsonString());
        foreach (TxEntry e in p.Entries) Add($"{e.Path}\t{e.Role}\t{e.Encoding}\t{e.Sha256}\t{e.OriginalPath}\t{e.Info?.ToJsonString()}");
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>The most changed lines of one file a plan shows; it says how many there are.</summary>
    internal const int MaxShownLines = 200;

    // every text the import changes, line by line: what the package says and what will be written
    private static JsonArray ChangedLines(TxPackage p, List<TxImportItem> items, List<(string Old, string New)> references, string songName)
    {
        JsonArray files = [];
        if (references.Count == 0) return files;
        Add(SongOf(p), songName);
        foreach (TxImportItem item in items.Where(i => IsRewritten(i, references))) Add(item.Entry, item.Destination);
        return files;

        void Add(TxEntry entry, string to)
        {
            string text = p.ReadText(entry);
            string[] before = text.Split('\n'), after = Rewrite(text, references).Split('\n');   // a change stays on its line
            int[] at = [.. Enumerable.Range(0, before.Length).Where(i => before[i] != after[i])];
            if (at.Length == 0) return;
            files.Add(new JsonObject
            {
                ["file"] = entry.Path,
                ["to"] = to,
                ["count"] = at.Length,
                ["lines"] = new JsonArray([.. at.Take(MaxShownLines).Select(i => (JsonNode)new JsonObject
                {
                    ["line"] = i + 1,
                    ["before"] = Shown(before[i], after[i]),
                    ["after"] = Shown(after[i], before[i]),
                })]),
            });
        }

        // a long line from the place where the two begin to differ
        static string Shown(string line, string other)
        {
            const int Most = 240;
            line = line.TrimEnd('\r');
            if (line.Length <= Most) return line.Trim();
            int from = 0;
            while (from < line.Length && from < other.Length && line[from] == other[from]) from++;
            from = Math.Max(0, from - 40);
            return $"{(from > 0 ? "…" : string.Empty)}{line.AsSpan(from, Math.Min(Most, line.Length - from))}{(from + Most < line.Length ? "…" : string.Empty)}";
        }
    }

    private static TxEntry SongOf(TxPackage p) =>
        p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Song) ?? throw new AmpleException("AMP5421", "The package has no song: it is damaged.");

    private static string SongPlace(string targetRoot, bool exists, TxPackage p, TxImportRequest r) =>
        SafeDestination(targetRoot, r.SongName ?? SongTarget(targetRoot, exists, SongOf(p).Path, r.Mode == "new-project"), false);

    /// <summary>
    /// A project-relative place for a file of a package, as a clean path with '/', or an exception. A package is made by anyone: its paths may be absolute, climb out with "..", name a
    /// drive or a stream, or point into the private folder (.ample) of the project; none of that is written. <paramref name="allowPrivate"/> is only for the files the import makes in
    /// the private folder itself (the plugin settings, the sounds of plugins).
    /// </summary>
    internal static string SafeDestination(string targetRoot, string path, bool allowPrivate)
    {
        string normalized = path.Replace('\\', '/');
        if (!allowPrivate && ProjectPath.IsPrivate(normalized))
        {
            throw new AmpleException("AMP5201", $"The package has a file for the private folder of the project ('{path}'); it is not imported.");
        }

        if (SteeringFiles.Steers(normalized))
        {
            throw new AmpleException("AMP5201", $"The package has a file that would steer git, an assistant or an editor that opens the project folder ('{path}'); it is not imported.");
        }

        string full = ProjectPath.Resolve(new PhysicalFileSystem(), targetRoot, normalized);
        return Path.GetRelativePath(Path.GetFullPath(targetRoot), full).Replace('\\', '/');
    }

    // a tracker file is written as it is: its samples keep their place next to it (TxTrackers.KeepTogether)
    private static bool IsRewritten(TxImportItem item, List<(string Old, string New)> references) => references.Count > 0 && item.Action is "extract" or "relocate"
        && FileReferences.NamesFiles(item.Entry.Path) && item.Entry.MediaType == "text/plain" && item.Entry.Encoding == "text";

    /// <summary>
    /// Writes one file of the package to <paramref name="target"/> through a temporary file next to it, made exclusively under a random name
    /// (<see cref="AtomicFile.CreateTemp"/>: a file or link already there is never opened), then moved in without replacing anything. Whatever fails (a write, ffmpeg,
    /// a cancellation, the move), the temporary files are removed (issue #1841).
    /// </summary>
    private static async Task WriteItemAsync(TxPackage p, TxImportItem item, string target, bool rewrite, List<(string Old, string New)> references, List<string> differing, CancellationToken ct)
    {
        FileStream stream = AtomicFile.CreateTemp(target, out string part);
        string? flacTemp = null;
        try
        {
            bool text = rewrite && IsRewritten(item, references);
            if (text)
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(Rewrite(p.ReadText(item.Entry), references));
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                stream.Dispose();
            }
            else if (item.Entry.Info.Text("codec") == "flac")
            {
                // FLAC audio input: decoded back to the WAV the song refers to; whether it equals the original is checked, not assumed. ffmpeg writes the temporary
                // file that was made exclusively above, and reads a second one made the same way.
                stream.Dispose();
                using (FileStream flac = AtomicFile.CreateTemp(target, out string flacPath))
                {
                    flacTemp = flacPath;
                    p.CopyTo(item.Entry, flac);
                }

                await TxFlac.DecodeFromPackageAsync(flacTemp, part, (int)(item.Entry.Info.Number("bitDepth") ?? 16), item.Destination, ct).ConfigureAwait(false);
                if (Sha(part) != item.Entry.Info.Text("wavSha256"))
                {
                    differing.Add(item.Destination + (TxFlac.DataSha(part) == item.Entry.Info.Text("samplesSha256") ? " (only the file header differs)" : string.Empty));
                }
            }
            else
            {
                p.CopyTo(item.Entry, stream);
                stream.Dispose();
            }

            AtomicFile.MoveOrDelete(part, target, overwrite: false);
        }
        catch
        {
            stream.Dispose();
            AtomicFile.TryDelete(part);
            throw;
        }
        finally
        {
            stream.Dispose();
            if (flacTemp is not null) AtomicFile.TryDelete(flacTemp);
        }
    }

    private static (string Root, bool Exists) Target(ITxTarget s, TxImportRequest r)
    {
        if (r.Mode == "new-project")
        {
            string folder = Path.GetFullPath(r.NewFolder ?? throw new AmpleException("AMP5285", "A new project needs a folder."));
            return (folder, false);
        }

        string root = r.TargetFolder is { Length: > 0 } ? Path.GetFullPath(r.TargetFolder) : s.Root;
        if (!File.Exists(Path.Combine(root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile)))
        {
            throw new AmpleException("AMP5443", $"{root} is not an AMPLE project folder.");
        }

        return (root, true);
    }

    private static string SongTarget(string root, bool exists, string songPath, bool fresh)
    {
        if (fresh || !exists)
        {
            return songPath;
        }

        string folder = songPath.Contains('/', StringComparison.Ordinal) ? songPath[..(songPath.LastIndexOf('/') + 1)] : string.Empty;
        string name = Path.GetFileNameWithoutExtension(songPath), ext = Path.GetExtension(songPath);
        string candidate = songPath;
        for (int i = 1; File.Exists(Path.Combine(root, candidate.Replace('/', Path.DirectorySeparatorChar))); i++)
        {
            candidate = folder + name + (i == 1 ? "-imported" : $"-imported-{i}") + ext;
        }

        return candidate;
    }

    // ---- the import ----

    /// <summary>Does the import. The package is only read.</summary>
    public static async Task<JsonObject> ApplyAsync(ITxTarget s, TxPackage p, TxImportRequest r, CancellationToken ct)
    {
        if (r.Mode is not ("anyway" or "convert" or "new-project"))
        {
            throw new AmpleException("AMP5285", "The import mode must be anyway, convert or new-project.");
        }

        if (p.Entries.Any(e => e.Info.Text("codec") == "flac"))
        {
            await TxFlac.EnsureAvailableAsync(ct).ConfigureAwait(false);   // before anything is written
        }

        (JsonObject plan, List<TxImportItem> items, List<(string Old, string New)> references) = Look(s, p, r);
        string print = plan["fingerprint"]!.GetValue<string>();
        if (r.Shown is not null && r.Shown != print) throw Changed();

        if (!plan["compatible"]!.GetValue<bool>())
        {
            throw new AmpleException("AMP5444", "The package cannot be imported into this environment: " + string.Join("; ", plan["differences"]!.AsArray().Where(d => d!["severity"]!.GetValue<string>() == "error").Select(d => d!["message"]!.GetValue<string>())));
        }

        (string targetRoot, bool exists) = Target(s, r);
        if (r.Mode == "anyway" && references.Count > 0)
        {
            throw new AmpleException(
                "AMP5445", $"Import anyway changes nothing in the song, but {references[0].Old} is at {references[0].New} after the import. Use "
                    + $"Try to convert (the song is changed) or Create a new project.");
        }

        string songText = p.ReadText(SongOf(p)), songTarget = plan["song"]!["to"]!.GetValue<string>();
        if (references.Count > 0)
        {
            string changed = Rewrite(songText, references);
            Unhurt(s, songText, changed);
            songText = changed;
        }

        string id = s.Clock.UtcNow.UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
        // a new project gets its name when it is whole: until then it is a folder next to it, that goes when something fails
        string root = exists ? targetRoot : targetRoot + ".importing-" + id;
        if (!exists && Directory.Exists(targetRoot) && Directory.EnumerateFileSystemEntries(targetRoot).Any())
        {
            throw new AmpleException("AMP5445", $"{targetRoot} is not empty. Choose a new folder for the new project; nothing was written.");
        }

        List<string> written = [], differing = [];
        string[] relinked = [.. items.Where(i => i.Action is "pack-installed" or "relink").Select(i => $"{i.Entry.Path} -> {i.FoundAt}")];
        string[] same = [.. items.Where(i => i.Action == "same").Select(i => i.Destination)], kept = [.. items.Where(i => i.Action == "kept").Select(i => i.Destination)];
        string recordFile = $"{ProjectLayout.AmpleFolder}/imports/{id}-{Path.GetFileNameWithoutExtension(songTarget)}.json";
        try
        {
            if (!exists)
            {
                string name = r.ProjectName ?? ((p.Manifest.Field("project").Text("name") ?? "Imported") + " (imported)");
                ulong? seed = ulong.TryParse(p.Manifest.Field("settings").Field("project").Text("masterSeed"), out ulong of) ? of : null;
                using OpenProject created = await ProjectStore.CreateAsync(s.Fs, s.Clock, new GuidV7Generator(), root, name, seed, ct).ConfigureAwait(false);
            }

            TxImportJournal journal = new(root, id);
            try
            {
                foreach (TxImportItem item in items.Where(i => i.Action is "extract" or "relocate"))
                {
                    ct.ThrowIfCancellationRequested();
                    bool settingsFile = item.Entry.Role == AmpleTx.Roles.Settings && item.Destination == ProjectLayout.AmpleFolder + "/plugin-settings.json";
                    string place = SafeDestination(root, item.Destination, settingsFile);
                    await WriteItemAsync(p, item, journal.Stage(place), references.Count > 0, references, differing, ct).ConfigureAwait(false);
                    written.Add(place);
                }

                written.AddRange(TxPlugins.Import(p, root, journal.Stage));
                string song = SafeDestination(root, songTarget, false);
                await File.WriteAllBytesAsync(journal.Stage(song), new UTF8Encoding(false).GetBytes(songText), ct).ConfigureAwait(false);
                written.Add(song);
                JsonObject record = new()
                {
                    ["importedFrom"] = new JsonObject
                    {
                        ["file"] = Path.GetFileName(p.FilePath),
                        ["sha256"] = p.FileSha256(),
                        ["kind"] = p.Kind,
                        ["created"] = p.Manifest["created"]?.DeepClone(),
                        ["application"] = p.Manifest.Field("application").Field("version")?.DeepClone()
                    },
                    ["importedAt"] = s.Clock.UtcNow.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    ["mode"] = r.Mode,
                    ["song"] = songTarget,
                    ["differences"] = plan["differences"]!.DeepClone(),
                    ["written"] = Strings(written),
                    ["relinked"] = Strings(relinked),
                    ["identicalAlreadyThere"] = Strings(same),
                    ["kept"] = Strings(kept),
                    ["flacDifferingFromOriginal"] = Strings(differing),
                    ["referenceChanges"] = Changes(references),
                    ["derivedNote"] = p.Kind == "derived" ? "The graph before the audio inputs was baked when the package was made; it is not in this project." : null,
                };
                TxImportJournal.Staged.Value?.Invoke();
                // the journal looks after the new files; a file of the project or of a pack that is used again can be another one by now, or gone
                if (Look(s, p, r).Plan["fingerprint"]!.GetValue<string>() != print) throw Changed();
                journal.Commit(recordFile, record, ct);
            }
            finally
            {
                journal.Dispose();
            }

            if (!exists)
            {
                if (Directory.Exists(targetRoot)) Directory.Delete(targetRoot);   // it is empty, and only an empty folder goes this way
                Directory.Move(root, targetRoot);
                try
                {
                    if (Path.GetDirectoryName(Path.GetFullPath(targetRoot)) is { } above) TxDisk.FlushFolder(above);   // its new name too is on the disk
                }
                catch (IOException)
                {
                    Directory.Move(targetRoot, root);   // the project is not said to be there: it goes, as after any other failure
                    throw;
                }
            }
        }
        catch when (!exists)
        {
            // security-ok: the folder this import made itself, under a new name
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            throw;
        }

        return new JsonObject
        {
            ["state"] = "completed",
            ["project"] = targetRoot,
            ["newProject"] = !exists,
            ["song"] = songTarget,
            ["mode"] = r.Mode,
            ["written"] = Strings(written),
            ["writtenCount"] = written.Count,
            ["relinked"] = Strings(relinked),
            ["identicalAlreadyThere"] = same.Length,
            ["kept"] = Strings(kept),
            ["flacDifferingFromOriginal"] = Strings(differing),
            ["referenceChanges"] = Changes(references),
            ["differences"] = plan["differences"]!.DeepClone(),
            ["record"] = recordFile,
        };
    }

    private static AmpleException Changed() => new(
        "AMP5447",
        "The package or the project changed after the check, so the import would do something else than what was shown. "
        + "Nothing was imported: look at the plan again.");

    private static JsonArray Strings(IEnumerable<string> of) => new([.. of.Select(x => (JsonNode)x)]);

    private static JsonArray Changes(List<(string Old, string New)> references) =>
        new([.. references.Select(c => (JsonNode)new JsonObject { ["from"] = c.Old, ["to"] = c.New })]);

    // the song reads as well after the change as before it: a change that breaks it is not written
    private static void Unhurt(ITxTarget s, string before, string after)
    {
        static Diagnostic[] Errors(ITxTarget s, string text) => [.. Parser.Parse(text, s.Spec).Diagnostics.Where(d => d.Severity == Severity.Error)];
        HashSet<string> had = [.. Errors(s, before).Select(d => d.Code + d.Message)];
        Diagnostic[] now = [.. Errors(s, after).Where(d => !had.Contains(d.Code + d.Message))];
        if (now.Length == 0) return;
        throw new AmpleException("AMP5444", $"The song cannot be changed to use the new places of its files (line {now[0].Line + 1}: {now[0].Message}). Nothing was written.");
    }
}
