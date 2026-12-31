using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Ample.Audio.Instruments;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>A file that a paste writes in the project.</summary>
/// <param name="Source">The full path of the file in the other project.</param>
/// <param name="Destination">Its place in this project, with forward slashes.</param>
/// <param name="Size">Its size when the paste was worked out.</param>
/// <param name="Sha">Its hash then.</param>
public sealed record BlockFileCopy(string Source, string Destination, long Size, string Sha);

/// <summary>A file (or a folder of samples) of this project that a paste uses as it is: the same content was there already. It is looked at again right before the song is written.</summary>
/// <param name="Destination">Its place in this project, with forward slashes.</param>
/// <param name="Size">Its size when the paste was worked out.</param>
/// <param name="Sha">Its hash then; empty for a folder.</param>
/// <param name="Sounds">For a folder that is played as a whole: the sounds it holds, and no others.</param>
public sealed record BlockFileUse(string Destination, long Size, string Sha, IReadOnlyList<string>? Sounds = null);

/// <summary>The files of a paste from another project.</summary>
/// <param name="Source">The copy, with the names that the files have in this project.</param>
/// <param name="Copies">What is written.</param>
/// <param name="Notes">What is said about them.</param>
/// <param name="Error">Why the paste cannot be made, or null.</param>
public sealed record BlockFilePlan(BlockPasteSource Source, IReadOnlyList<BlockFileCopy> Copies, IReadOnlyList<BlockPasteNote> Notes, string? Error)
{
    /// <summary>Gets the files of this project that are used as they are, for <see cref="BlockFileScan.Check"/>.</summary>
    public IReadOnlyList<BlockFileUse> Uses { get; init; } = [];
}

/// <summary>
/// The files that copied blocks read in another project, compared with the project that gets them by content (plan/block-clipboard/PLAN.md, section 4): the same file is used where it
/// is, a free name is copied to the same place, and a taken name gives the copy a free one, which the text follows. Files of an installed pack are no files of the project.
/// </summary>
public sealed partial class BlockFileScan
{
    private const int MostFiles = 20_000;

    // the most a file may hold that is read as text and parsed (a component file): its text costs many times its size in memory
    private const long MostText = ProjectPath.MaxTextBytes;

    private readonly BlockPasteSource source;
    private readonly SpecData spec;
    private readonly string to;
    private readonly string from;
    private readonly Dictionary<string, Found> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> ofBlock = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> missing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> places = new(StringComparer.OrdinalIgnoreCase);   // a new name stays the same, also after its file was written
    private readonly HashSet<string> written = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<string>> imports = new(StringComparer.OrdinalIgnoreCase);   // a component file and the files it imports
    private long bytes;   // of every file that is read, against the one limit

    private BlockFileScan(BlockPasteSource source, SpecData spec, string from, string to)
    {
        this.source = source;
        this.spec = spec;
        this.from = from;
        this.to = to;
    }

    private enum State
    {
        Free,
        Same,
        Taken,
    }

    private sealed record Found(string Full, long Size, string Sha, State State);

    /// <summary>Reads the files of the copied blocks and of everything that can come along. It opens many files: not on the UI thread.</summary>
    /// <param name="source">The copy.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="fromRoot">The folder of the project of the copy.</param>
    /// <param name="toRoot">The folder of the project that gets the blocks.</param>
    /// <param name="ampleRoot">The folder of AMPLE, for its packs.</param>
    /// <param name="token">Cancels the work.</param>
    /// <param name="mostBytes">The most the files may hold together; counted before a file is read.</param>
    /// <returns>The files.</returns>
    public static BlockFileScan Of(
        BlockPasteSource source, SpecData spec, string fromRoot, string toRoot, string? ampleRoot, CancellationToken token, long mostBytes = long.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(source);
        BlockFileScan scan = new(source, spec, fromRoot, toRoot);
        BlockNeeds needs = BlockNeeds.Of(source.Document, spec, source.Blocks);
        HashSet<string> wanted = [.. needs.Chosen, .. needs.Needs.Select(n => n.Block)];
        PhysicalFileSystem fs = new();
        foreach (BlockNode b in source.Document.Blocks.Where(b => wanted.Contains(b.Name)))
        {
            List<string> own = [];
            scan.Ahead(fromRoot, Named(source.Document, spec, b), mostBytes);   // what the block names is counted before anything opens it (a sequence is read whole)
            IEnumerable<string> read = BlockFiles.Of(fromRoot, ampleRoot, source.Document, b, spec: source.Document.Spec ?? spec, token: token)
                .Concat(States(fromRoot, source.Document, b)).Concat(OtherKits(fromRoot, b)).Distinct(StringComparer.Ordinal);   // Take knows two names that differ in capitals only
            foreach (string full in read)
            {
                token.ThrowIfCancellationRequested();
                if (Inside(fromRoot, full) is not { } relative) continue;   // a pack
                own.Add(relative);
                scan.Take(fs, full, relative, mostBytes, token);
            }

            scan.ofBlock[b.Name] = own;
            scan.missing[b.Name] = [.. Named(source.Document, spec, b).Where(p => PastedFiles.StateOf(fromRoot, p, false) != BlockFileState.There)];
        }

        // the component files of the blocks and everything these import, however deep
        Queue<string> ahead = new(BlockPaste.ImportsOf(source.Document, [.. wanted]).Select(i => i.Target));
        while (ahead.TryDequeue(out string? target))
        {
            token.ThrowIfCancellationRequested();
            string name = Plain(target);
            if (name.StartsWith(BuiltInComponents.Prefix, StringComparison.Ordinal) || scan.imports.ContainsKey(name)) continue;
            string full = EngineFiles.Resolve(fromRoot, target);
            if (!File.Exists(full) || Inside(fromRoot, full) is not { } relative) continue;
            scan.Take(fs, full, relative, mostBytes, token);   // counted before it is read
            if (new FileInfo(full).Length > MostText) throw new IOException($"{relative} is a component file of more than {MostText / 1_000_000} MB.");
            ParseOptions file = new() { RequireProjectLine = false, ComponentFile = true, ReadFile = _ => null };
            scan.imports[name] = [.. Parser.Parse(File.ReadAllText(full), spec, file).ComponentImports.Select(i => Plain(i.Target))];
            foreach (string next in scan.imports[name]) ahead.Enqueue(next);
        }

        return scan;
    }

    /// <summary>What is written for some of the blocks, and the copy as it reads then.</summary>
    /// <param name="taken">The blocks that are pasted.</param>
    /// <returns>The files.</returns>
    public BlockFilePlan For(IReadOnlyList<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        List<BlockPasteNote> notes = [];
        BlockFilePlan Refuse(string error) => new(source, [], notes, error);
        HashSet<string> wanted = [.. taken];
        List<BlockNode> blocks = [.. source.Document.Blocks.Where(b => wanted.Contains(b.Name) && b is { CloseLine: >= 0, Skipped: false })];
        string[] lines = SongLineEnds.Plain(source.Document.Text).Split('\n');
        string text = string.Join('\n', blocks.SelectMany(b => lines[b.Line..(b.CloseLine + 1)]).Where(l => !l.TrimStart().StartsWith('#')));
        foreach (BlockNode b in blocks)
        {
            foreach (string path in missing.GetValueOrDefault(b.Name, [])) notes.Add(new("file", b.Name, $"{b.Name}: {path} is not in the other project."));
        }

        // a file or folder that the text names can get another name; what is only named inside another file cannot
        IEnumerable<string> read = blocks.SelectMany(b => ofBlock.GetValueOrDefault(b.Name, [])).Distinct(StringComparer.OrdinalIgnoreCase);
        ILookup<string, string> units = read.ToLookup(r => Unit(text, r), StringComparer.OrdinalIgnoreCase);
        List<BlockFileCopy> copies = [], all = [];   // all: every file the blocks read, at its place in this project
        List<BlockFileUse> folders = [];
        List<(string Old, string New)> renamed = [];
        foreach (IGrouping<string, string> unit in units)
        {
            bool folder = unit.Key.Length > 0 && !files.ContainsKey(unit.Key);
            bool another = unit.Any(r => files[r].State == State.Taken) || (folder && OtherSounds(unit.Key, unit));
            if (another && unit.Key.Length == 0)
            {
                string first = unit.First(r => files[r].State == State.Taken);
                return Refuse($"{first} is another file in this project, and a file of the copy names it. Rename one of the two first.");
            }

            string place = unit.Key;
            if (another && !places.TryGetValue(unit.Key, out place!)) places[unit.Key] = place = FreePlace(unit.Key, folder, [.. unit]);
            if (another)
            {
                renamed.Add((unit.Key, place));
                notes.Add(new("file", string.Empty, $"{unit.Key} is in this project with other content. The copy goes to {place}."));
            }

            BlockFileCopy At(string r) => new(files[r].Full, another ? place + r[unit.Key.Length..] : r, files[r].Size, files[r].Sha);
            copies.AddRange(unit.Where(r => another || files[r].State == State.Free).Select(At));
            all.AddRange(unit.Select(At));
            if (folder) folders.Add(new(place, 0, string.Empty, [.. unit.Select(r => Path.GetFileName(r))]));
        }

        Queue<string> ahead = new(BlockPaste.ImportsOf(source.Document, taken).Select(i => Plain(i.Target)));
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        while (ahead.TryDequeue(out string? relative))
        {
            if (relative.StartsWith(BuiltInComponents.Prefix, StringComparison.Ordinal) || !seen.Add(relative)) continue;
            if (!files.TryGetValue(relative, out Found? file)) return Refuse($"{relative} is not in the other project.");
            if (file.State == State.Taken) return Refuse($"{relative} is another file in this project. Rename one of the two first.");
            if (file.State == State.Free) copies.Add(new(file.Full, relative, file.Size, file.Sha));
            all.Add(new(file.Full, relative, file.Size, file.Sha));
            foreach (string next in imports.GetValueOrDefault(relative, [])) ahead.Enqueue(next);
        }

        PhysicalFileSystem fs = new();
        copies = [.. copies.DistinctBy(c => c.Destination, StringComparer.OrdinalIgnoreCase).Where(c => !written.Contains(c.Destination) || !File.Exists(Place(fs, to, c.Destination)))];
        if (copies.Count > 0) notes.Add(new("file", string.Empty, $"Copied into this project: {Count(copies)}."));
        HashSet<string> coming = new(copies.Select(c => c.Destination), StringComparer.OrdinalIgnoreCase);
        IEnumerable<BlockFileUse> uses = all.Where(c => !coming.Contains(c.Destination)).Select(c => new BlockFileUse(c.Destination, c.Size, c.Sha));
        return new(renamed.Count == 0 ? source : Renamed(blocks, lines, renamed), copies, notes, null)
        {
            Uses = [.. uses.Concat(folders).DistinctBy(u => u.Destination, StringComparer.OrdinalIgnoreCase)],
        };
    }

    /// <summary>Files of this plan that were written: they are not copied again.</summary>
    /// <param name="copies">The files.</param>
    public void Wrote(IReadOnlyList<BlockFileCopy> copies) => written.UnionWith(copies.Select(c => c.Destination));

    /// <summary>How many files, and how much.</summary>
    /// <param name="copies">The files.</param>
    /// <returns><c>4 files (12.4 MB)</c>.</returns>
    public static string Count(IReadOnlyList<BlockFileCopy> copies)
    {
        ArgumentNullException.ThrowIfNull(copies);
        double bytes = copies.Sum(c => (double)c.Size);
        string size = bytes >= 1_000_000 ? (bytes / 1_000_000).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : Math.Ceiling(bytes / 1000).ToString("0", CultureInfo.InvariantCulture) + " KB";
        return $"{copies.Count.ToString(CultureInfo.InvariantCulture)} {(copies.Count == 1 ? "file" : "files")} ({size})";
    }

    /// <summary>Writes the files and then looks once more at the ones that are used as they are (<see cref="Check"/>); when one of those changed, what was written goes again.</summary>
    /// <param name="copies">What is written.</param>
    /// <param name="uses">What is used as it is.</param>
    /// <param name="toRoot">The folder of the project.</param>
    /// <param name="token">Cancels the work.</param>
    /// <returns>What was made, for <see cref="TakeBack"/>.</returns>
    public static IReadOnlyList<string> WriteAndCheck(IReadOnlyList<BlockFileCopy> copies, IReadOnlyList<BlockFileUse> uses, string toRoot, CancellationToken token)
    {
        IReadOnlyList<string> made = Write(copies, toRoot, token);
        try
        {
            Check(uses, toRoot, token);
            return made;
        }
        catch
        {
            TakeBack(made);
            throw;
        }
    }

    /// <summary>
    /// Looks once more at the files of this project that a paste uses as they are: the plan can be minutes old, and another file under the same name would give the song another sound without a word.
    /// It reads every one of them: not on the UI thread, and after the copies were written.
    /// </summary>
    /// <param name="uses">The files.</param>
    /// <param name="toRoot">The folder of the project.</param>
    /// <param name="token">Cancels the work.</param>
    /// <exception cref="IOException">One of them is gone or has other content now.</exception>
    public static void Check(IReadOnlyList<BlockFileUse> uses, string toRoot, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(uses);
        PhysicalFileSystem fs = new();
        foreach (BlockFileUse use in uses)
        {
            token.ThrowIfCancellationRequested();
            string full = Place(fs, toRoot, use.Destination);
            bool same = use.Sounds is { } sounds ? !HasOthers(full, sounds) : File.Exists(full) && new FileInfo(full).Length == use.Size && Hash(full) == use.Sha;
            if (!same) throw new IOException($"{use.Destination} changed in this project since it was compared with the copy.");
        }
    }

    /// <summary>Takes away what a paste wrote, when the paste is not made after all.</summary>
    /// <param name="made">What <see cref="Write"/> gave.</param>
    public static void TakeBack(IReadOnlyList<string> made)
    {
        ArgumentNullException.ThrowIfNull(made);
        foreach (string path in made)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path);   // only when it is empty: something else may have been put there
                else File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // it stays
            }
        }
    }

    // the files a block names, before a reader of the engine opens them: plain files only, and their size against the limit (counted for themselves: Take counts
    // each of them again when it comes to it, and one file never counts twice there)
    private void Ahead(string fromRoot, IEnumerable<string> named, long mostBytes)
    {
        long ahead = bytes;
        HashSet<string> seen = new(StringComparer.Ordinal);   // one file written two ways counts once
        foreach (string path in named)
        {
            string full;
            try { full = EngineFiles.Resolve(fromRoot, path); }
            catch (AmpleException) { continue; }   // not a path of the project: its reader says so
            if (!seen.Add(Path.GetFullPath(full))) continue;
            if (!File.Exists(full) || files.ContainsKey(Inside(fromRoot, full) ?? string.Empty)) continue;
            PlainOrRefuse(full, path, fromRoot);
            if ((ahead += new FileInfo(full).Length) > mostBytes) throw new IOException($"The blocks read more than {mostBytes / 1_000_000} MB of files.");
        }
    }

    // a file of the other project is opened only when it is a plain file, and a link only when what it leads to is a file of that project that it may give:
    // not outside it, and not in its private folder (security findings 284 and 288)
    private static void PlainOrRefuse(string full, string relative, string fromRoot)
    {
        if (!PlainFile.Is(full)) throw new IOException($"{relative} is not a plain file (a pipe, a device or a folder): it is not read.");
        if (new FileInfo(full).LinkTarget is null) return;
        // both where they really are: the project itself can be opened through a link
        string root = ProjectPath.Physical(fromRoot), target = ProjectPath.Physical(full);
        if (Inside(root, target) is null) throw new IOException($"{relative} is a link to something outside the project or in its private folder: it is not read.");
    }

    private void Take(PhysicalFileSystem fs, string full, string relative, long mostBytes, CancellationToken token)
    {
        if (files.TryGetValue(relative, out Found? known))
        {
            // the list goes by names without their case, as the project it is written into may; two files that differ in nothing else cannot both go there
            if (!string.Equals(Path.GetFullPath(known.Full), Path.GetFullPath(full), StringComparison.Ordinal) && ProjectPath.AreTwoOnDisk(known.Full, full))
                throw new IOException($"{Path.GetFileName(known.Full)} and {Path.GetFileName(full)} differ only in capitals: a project on Windows cannot hold both. Rename one.");
            return;
        }

        if (files.Count >= MostFiles) throw new IOException($"The blocks read more than {MostFiles} files.");
        PlainOrRefuse(full, relative, from);
        if ((bytes += new FileInfo(full).Length) > mostBytes) throw new IOException($"The blocks read more than {mostBytes / 1_000_000} MB of files.");
        files[relative] = Compare(fs, full, relative, to, token);
    }

    // an import target as the key of its file
    private static string Plain(string target)
    {
        string path = target.Replace('\\', '/');
        return path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
    }

    private static string Place(PhysicalFileSystem fs, string root, string relative)
    {
        if (ProjectPath.IsPrivate(relative, anyDepth: true)) throw new IOException($"{relative} is in the private folder of the project.");
        // a pasted block is text of somebody else: a file it names never becomes the settings of git, an assistant or an editor (security finding 204)
        if (SteeringFiles.Steers(relative)) throw new IOException($"{relative} would steer git, an assistant or an editor that opens the project folder.");
        return ProjectPath.Resolve(fs, root, relative);
    }

    private static Found Compare(PhysicalFileSystem fs, string full, string relative, string toRoot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string sha = Hash(full);
        string there = Place(fs, toRoot, relative);
        long size = new FileInfo(full).Length;
        State state = Directory.Exists(there) ? State.Taken
            : !File.Exists(there) ? State.Free
            : new FileInfo(there).Length == size && Hash(there) == sha ? State.Same : State.Taken;
        return new(full, size, sha, state);
    }

    private static string Hash(string file)
    {
        using FileStream read = File.OpenRead(file);
        return Hash(read);
    }

    private static string Hash(Stream read) => Convert.ToHexStringLower(SHA256.HashData(read));

    // the path from the project folder, or null for a file that is not in it, or in its private folder
    private static string? Inside(string root, string full)
    {
        // security-ok: a path that the engine resolved already; here it is only compared, and it is resolved again where it is written
        string relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(full)).Replace('\\', '/');
        return Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || ProjectPath.IsPrivate(relative, anyDepth: true) ? null : relative;
    }

    // a plugin state that is kept in the project and not in the song
    private static IEnumerable<string> States(string root, AmpleDocument doc, BlockNode b)
    {
        foreach (string? hex in b.Parameters.Select(p => PluginBlobs.HexOf(p.Value)).Where(h => h is not null))
        {
            string full = EngineFiles.Resolve(root, AmpleBin.PathOf(hex!));
            if (!PluginBlobs.Ranges(doc.Text).Any(r => r.Id == hex) && File.Exists(full)) yield return full;
        }
    }

    // the folders of the voice map and the fallback of a drums block, also when its own kit is a built-in one
    private static IEnumerable<string> OtherKits(string root, BlockNode b)
    {
        if (b.Type != "drums") yield break;
        string Value(string name) => b.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        IEnumerable<string> folders = Value("map").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(rule => rule[(rule.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim().Trim('"')).Where(t => t.LastIndexOf('/') > 0).Select(t => t[..t.LastIndexOf('/')])
            .Append(Value("fallback")).Where(f => f.Contains('/', StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in folders)
        {
            if (PastedFiles.StateOf(root, folder, set: false) != BlockFileState.There) continue;   // a pack, or not there
            foreach (string wav in EngineFiles.FilesIn(EngineFiles.Resolve(root, folder), "*.wav")) yield return wav;
        }
    }

    private static IEnumerable<string> Named(AmpleDocument doc, SpecData spec, BlockNode b) =>
        b.Parameters.Where(p => (doc.Spec ?? spec).Templates.GetValueOrDefault(b.Type)?.ParameterSpecs.GetValueOrDefault(p.Name)?.Kind == "file")
            .Select(p => p.Value.Trim().Trim('"')).Where(v => v.Contains('/', StringComparison.Ordinal) && !v.Contains(':', StringComparison.Ordinal) && Path.HasExtension(v)
                && v != SoundFontAsset.TemplateDefault);   // stands for the installed pack

    // the longest part of a path that the text names: the file itself or a folder it is in; empty when only another file names it
    private static string Unit(string text, string relative)
    {
        for (string part = relative; ;)
        {
            if (Regex.IsMatch(text, Reference(part), RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1))) return part;
            int slash = part.LastIndexOf('/');
            if (slash < 0) return string.Empty;
            part = part[..slash];
        }
    }

    // the path as a whole; a folder can have the name of a sample behind it (map clap:samples/extra/clap), not a file with its extension or a folder in it
    private static string Reference(string path) => "(?<![A-Za-z0-9_./-])" + Regex.Escape(path) + "(?![A-Za-z0-9_-]|[.][A-Za-z0-9_]|/[A-Za-z0-9_-]*[./][A-Za-z0-9_])";

    // a folder of samples is played as a whole: one that has other sounds beside the same ones is another folder
    private bool OtherSounds(string folder, IEnumerable<string> own)
    {
        return HasOthers(Place(new PhysicalFileSystem(), to, folder), own.Select(r => Path.GetFileName(r)));
    }

    private static bool HasOthers(string full, IEnumerable<string> sounds)
    {
        if (!Directory.Exists(full)) return false;
        HashSet<string> mine = new(sounds, StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(full, "*.wav").Any(f => !mine.Contains(Path.GetFileName(f)));
    }

    // a name that nothing has, or that has the same files already: a copy of an earlier paste is used again
    private string FreePlace(string path, bool folder, IReadOnlyList<string> own)
    {
        PhysicalFileSystem fs = new();
        string extension = folder ? string.Empty : Path.GetExtension(path), stem = path[..^extension.Length];
        for (int n = 2; ; n++)
        {
            string free = string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}{extension}"), full = Place(fs, to, free);
            if (!File.Exists(full) && !Directory.Exists(full)) return free;
            List<(string Copy, Found File)> copies = [.. own.Select(r => (free + r[path.Length..], files[r]))];
            if (!copies.All(c => IsCopy(Place(fs, to, c.Copy), c.File)) || (folder && OtherSounds(free, own))) continue;
            written.UnionWith(copies.Select(c => c.Copy));
            return free;
        }
    }

    private static bool IsCopy(string full, Found file) => File.Exists(full) && new FileInfo(full).Length == file.Size && Hash(full) == file.Sha;

    private BlockPasteSource Renamed(List<BlockNode> blocks, string[] lines, List<(string Old, string New)> renamed)
    {
        string[] next = [.. lines];
        foreach (int i in blocks.SelectMany(b => Enumerable.Range(b.Line, b.CloseLine - b.Line + 1)))
        {
            if (next[i].TrimStart().StartsWith('#')) continue;
            // one pass over the line: a new name is never changed again
            string any = string.Join('|', renamed.OrderByDescending(r => r.Old.Length).Select(r => Reference(r.Old)));
            next[i] = Regex.Replace(
                next[i], any, m => renamed.First(r => string.Equals(r.Old, m.Value, StringComparison.OrdinalIgnoreCase)).New, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        }

        AmpleDocument read = Parser.Parse(string.Join('\n', next), spec, new ParseOptions { RequireProjectLine = false, Components = source.Document.ImportedComponents });
        return source with { Document = read };
    }
}
