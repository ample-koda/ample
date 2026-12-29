using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Plugins.Package;

/// <summary>The files a package must hold: what the blocks read, the modules and components the song is made with, and the same of every song it imports.</summary>
internal static class TxFiles
{
    // two files whose names differ only in case are two files where the file system says so
    private static readonly bool OneCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    private static readonly string[] SourceFolders = ["components/", "modules/", "templates/"];

    /// <summary>Gets how this computer compares paths.</summary>
    internal static StringComparison Compare => OneCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static StringComparer Paths => OneCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The SHA-256 of a file, read in pieces.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The hash in small letters.</returns>
    public static string Sha(string file)
    {
        using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>
    /// Collects the files the package must hold: every file a block reads (Full: all blocks; Derived: the blocks that stay), the settings that influence the sound,
    /// and the derived audio.
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="p">The export; its assets are filled.</param>
    /// <param name="ct">Stops it.</param>
    public static void Collect(ITxProject s, TxPrepared p, CancellationToken ct)
    {
        BlockNode[] blocks = [.. p.Graph.All.Where(b => p.Request.Mode != "derived" || p.Derived!.Live.Contains(b.Name))];
        Dictionary<string, TxAsset> found = new(Paths);
        string root = Path.GetFullPath(s.Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        IReadOnlyList<string> packs = AmpleHome.PackFolders(AmpleHome.DefaultPath(), s.AmpleRoot, s.Root);

        // a file of another folder that the song reads under a name (--file, --folder) goes in at that name, or the song would not find it after an import; more than one name: at each
        IEnumerable<TxAsset> Add(string full, string? place = null)
        {
            string path = Path.GetFullPath(full);
            IReadOnlyList<string> names = EngineFiles.VirtualNamesOf(s.Root, path);
            return names.Count == 0 ? [One(path, place)] : [.. names.Select(name => Virtual(path, name))];
        }

        TxAsset Virtual(string path, string name)
        {
            if (found.TryGetValue(path + "|" + name, out TxAsset? asset)) return asset;   // no path of a computer ends in a name like this: | is in no virtual name
            asset = new TxAsset { EntryPath = name, FullPath = path, OriginalPath = name, Kind = "project" };
            found[path + "|" + name] = asset;
            p.Assets.Add(asset);
            return asset;
        }

        TxAsset One(string path, string? place)
        {
            if (found.TryGetValue(path, out TxAsset? asset)) return asset;
            // a module or component of the library gets the place in the project where the song finds it
            asset = place is null || path.StartsWith(root, Compare) ? TxExport.Classify(path, root, packs)
                : new TxAsset { EntryPath = place, FullPath = path, OriginalPath = place, Kind = "library" };
            found[path] = asset;
            p.Assets.Add(asset);
            return asset;
        }

        foreach (BlockNode b in blocks)
        {
            HashSet<string> setFiles = new(Paths);
            foreach (string full in BlockFiles.Of(s.Root, s.AmpleRoot, p.Parsed, b, setFiles, s.Spec, ct))
            {
                foreach (TxAsset asset in Add(full))
                {
                    asset.UsedBy.Add(b.Name);
                    if (setFiles.Contains(full) || setFiles.Contains(asset.FullPath)) asset.IsSetFile = true;
                    else asset.ReadByName = true;
                }
            }
        }

        AddSources(s.Modules(), p.SongText, s.Spec, (file, place) => _ = Add(file, place), p.Warnings);
        foreach ((string full, string? place) in Imported(s, blocks, p.Warnings, ct))
        {
            foreach (TxAsset asset in Add(full, place)) asset.Nested = true;
        }

        TxPluginSettings.Add(s, p, blocks);
        p.Assets.Sort((a, b) => string.CompareOrdinal(a.EntryPath, b.EntryPath));
    }

    /// <summary>Every file the build of a song reads, for a stamp before and after.</summary>
    /// <param name="s">The project.</param>
    /// <param name="doc">The song as it is built.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="ct">Stops it.</param>
    /// <returns>The full paths, in a fixed order.</returns>
    public static IReadOnlyList<string> Reads(ITxProject s, AmpleDocument doc, string text, CancellationToken ct)
    {
        SortedSet<string> files = new(StringComparer.Ordinal);
        BlockNode[] blocks = [.. doc.Blocks.Where(b => !b.Skipped)];
        foreach (BlockNode b in blocks) files.UnionWith(BlockFiles.Of(s.Root, s.AmpleRoot, doc, b, null, s.Spec, ct));
        AddSources(s.Modules(), text, s.Spec, (file, _) => files.Add(file), []);
        files.UnionWith(Imported(s, blocks, [], ct).Select(f => f.Full));
        return [.. files];
    }

    // the module files a text uses (and the modules those use), and the component files it imports (and those they import)
    private static void AddSources(ModuleService modules, string text, SpecData spec, Action<string, string> add, List<string> lacks)
    {
        foreach (ModuleUsage used in modules.Expand(text, spec).Used)
        {
            if (modules.ModuleFile(used.Name) is { } file) Take(file, "modules/" + used.Name + ModuleService.Extension, "module " + used.Name);
        }

        foreach (ComponentSource source in modules.Components(text, spec).Sources)
        {
            if (source.Origin == "song" || source.Origin.StartsWith(BuiltInComponents.Prefix, StringComparison.Ordinal)) continue;   // written in the song, or ships with AMPLE
            string name = source.Origin.EndsWith(ModuleService.ComponentExtension, StringComparison.OrdinalIgnoreCase) ? source.Origin : source.Origin + ModuleService.ComponentExtension;
            bool inFolder = SourceFolders.Any(f => name.StartsWith(f, StringComparison.Ordinal));
            if (modules.ComponentFile(source.Origin) is { } file) Take(file, inFolder ? name : "components/" + name, "component file " + source.Origin);
        }

        void Take(string file, string place, string what)
        {
            if (ProjectPath.IsPrivate(place) || Path.IsPathRooted(place) || place.Split('/', '\\').Any(part => part is ".." or "." or ""))
            {
                lacks.Add($"The {what} has no place in a package under that name, so it is not in it: copy the file into the project and use it from there.");
                return;
            }

            add(file, place);
        }
    }

    // the songs a song imports, on every level, with the files their blocks, modules and components read
    private static List<(string Full, string? Place)> Imported(ITxProject s, BlockNode[] blocks, List<string> lacks, CancellationToken ct)
    {
        List<(string Full, string? Place)> files = [];
        if (!blocks.Any(b => b.Type == "import-amplet")) return files;
        using ModuleService modules = new(s.Root, (Ample.Storage.Library.Library?)null);   // an imported song has the modules of the project only (ImportAmplet)
        foreach ((string path, string text) in ImportAmpletRecipes.ImportedSongs(s.Root, s.Spec, blocks))
        {
            ct.ThrowIfCancellationRequested();
            string song = EngineFiles.Resolve(s.Root, path);
            files.Add((song, null));
            AmpleDocument doc = Parser.Parse(text, s.Spec);
            foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped)) files.AddRange(BlockFiles.Of(s.Root, s.AmpleRoot, doc, b, null, s.Spec, ct).Select(f => (f, (string?)null)));
            if (ProjectPath.ReadImportText(song) is { } written) AddSources(modules, written, s.Spec, (file, place) => files.Add((file, place)), lacks);
        }

        return files;
    }
}
