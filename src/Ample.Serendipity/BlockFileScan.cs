using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A file that a paste writes in the project.</summary>
/// <param name="Source">The full path of the file in the other project.</param>
/// <param name="Destination">Its place in this project, with forward slashes.</param>
/// <param name="Size">Its size when the paste was worked out.</param>
/// <param name="Sha">Its hash then.</param>
public sealed record BlockFileCopy(string Source, string Destination, long Size, string Sha);

/// <summary>The files of a paste from another project.</summary>
/// <param name="Source">The copy, with the names that the files have in this project.</param>
/// <param name="Copies">What is written.</param>
/// <param name="Notes">What is said about them.</param>
/// <param name="Error">Why the paste cannot be made, or null.</param>
public sealed record BlockFilePlan(BlockPasteSource Source, IReadOnlyList<BlockFileCopy> Copies, IReadOnlyList<BlockPasteNote> Notes, string? Error);

/// <summary>
/// The files that copied blocks read in another project, compared with the project that gets them by content (plan/block-clipboard/PLAN.md, section 4): the same file is used where it
/// is, a free name is copied to the same place, and a taken name gives the copy a free one, which the text follows. Files of an installed pack are no files of the project.
/// </summary>
public sealed class BlockFileScan
{
    private const int MostFiles = 20_000;

    private readonly BlockPasteSource source;
    private readonly SpecData spec;
    private readonly string to;
    private readonly Dictionary<string, Found> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> ofBlock = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> missing = new(StringComparer.Ordinal);

    private BlockFileScan(BlockPasteSource source, SpecData spec, string to)
    {
        this.source = source;
        this.spec = spec;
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
    /// <returns>The files.</returns>
    public static BlockFileScan Of(BlockPasteSource source, SpecData spec, string fromRoot, string toRoot, string? ampleRoot, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        BlockFileScan scan = new(source, spec, toRoot);
        BlockNeeds needs = BlockNeeds.Of(source.Document, spec, source.Blocks);
        HashSet<string> wanted = [.. needs.Chosen, .. needs.Needs.Select(n => n.Block)];
        PhysicalFileSystem fs = new();
        foreach (BlockNode b in source.Document.Blocks.Where(b => wanted.Contains(b.Name)))
        {
            List<string> own = [];
            IEnumerable<string> read = BlockFiles.Of(fromRoot, ampleRoot, source.Document, b, spec: source.Document.Spec ?? spec, token: token)
                .Concat(States(fromRoot, source.Document, b)).Concat(OtherKits(fromRoot, b)).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string full in read)
            {
                token.ThrowIfCancellationRequested();
                if (Inside(fromRoot, full) is not { } relative) continue;   // a pack
                own.Add(relative);
                if (scan.files.ContainsKey(relative)) continue;
                if (scan.files.Count >= MostFiles) throw new IOException($"The blocks read more than {MostFiles} files.");
                scan.files[relative] = Compare(fs, full, relative, toRoot, token);
            }

            scan.ofBlock[b.Name] = own;
            scan.missing[b.Name] = [.. Named(source.Document, spec, b).Where(p => BlockClipboard.StateOf(fromRoot, p, false) != BlockFileState.There)];
        }

        foreach (ComponentImport i in BlockPaste.ImportsOf(source.Document, [.. wanted]))
        {
            string full = EngineFiles.Resolve(fromRoot, i.Target);
            if (File.Exists(full) && Inside(fromRoot, full) is { } relative) scan.files[relative] = Compare(fs, full, relative, toRoot, token);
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
        List<BlockFileCopy> copies = [];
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

            string place = another ? FreePlace(unit.Key, folder) : unit.Key;
            if (another)
            {
                renamed.Add((unit.Key, place));
                notes.Add(new("file", string.Empty, $"{unit.Key} is in this project with other content. The copy goes to {place}."));
            }

            copies.AddRange(unit.Where(r => another || files[r].State == State.Free)
                .Select(r => new BlockFileCopy(files[r].Full, another ? place + r[unit.Key.Length..] : r, files[r].Size, files[r].Sha)));
        }

        foreach (ComponentImport i in BlockPaste.ImportsOf(source.Document, taken))
        {
            string relative = i.Target.Replace('\\', '/');
            if (!files.TryGetValue(relative.StartsWith("./", StringComparison.Ordinal) ? relative[2..] : relative, out Found? file)) return Refuse($"{i.Target} is not in the other project.");
            if (file.State == State.Taken) return Refuse($"{i.Target} is another file in this project. Rename one of the two first.");
            if (file.State == State.Free) copies.Add(new(file.Full, relative, file.Size, file.Sha));
        }

        copies = [.. copies.DistinctBy(c => c.Destination, StringComparer.OrdinalIgnoreCase)];
        if (copies.Count > 0) notes.Add(new("file", string.Empty, $"Copied into this project: {Count(copies)}."));
        return new(renamed.Count == 0 ? source : Renamed(blocks, lines, renamed), copies, notes, null);
    }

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

    /// <summary>Writes the files, all of them or none: when one cannot be written the ones before it go again. Nothing in the project is replaced.</summary>
    /// <param name="copies">The files.</param>
    /// <param name="toRoot">The folder of the project.</param>
    /// <param name="token">Cancels the work.</param>
    /// <returns>What was made, files before the folders they are in: for <see cref="TakeBack"/>.</returns>
    /// <exception cref="IOException">A file changed since the paste was worked out, its place was taken, or it could not be written.</exception>
    public static IReadOnlyList<string> Write(IReadOnlyList<BlockFileCopy> copies, string toRoot, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(copies);
        PhysicalFileSystem fs = new();
        List<string> made = [], folders = [];
        try
        {
            foreach (BlockFileCopy c in copies)
            {
                token.ThrowIfCancellationRequested();
                string full = Place(fs, toRoot, c.Destination);
                for (string? up = Path.GetDirectoryName(full); up is not null && !Directory.Exists(up); up = Path.GetDirectoryName(up)) folders.Add(up);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if (Place(fs, toRoot, c.Destination) != full) throw new IOException($"{c.Destination} is not a place in the project.");   // again, after the folder was made
                string part;
                using (FileStream target = AtomicFile.CreateTemp(full, out part))
                {
                    try
                    {
                        if (CopyAndHash(c.Source, target, token) != c.Sha) throw new IOException($"{Path.GetFileName(c.Source)} changed while it was copied.");
                    }
                    catch
                    {
                        target.Dispose();
                        AtomicFile.TryDelete(part);
                        throw;
                    }
                }

                AtomicFile.MoveOrDelete(part, full, overwrite: false);
                made.Add(full);
            }

            return Made();
        }
        catch
        {
            TakeBack(Made());
            throw;
        }

        List<string> Made() => [.. made, .. folders.Distinct().OrderByDescending(f => f.Length)];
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

    private static string Place(PhysicalFileSystem fs, string root, string relative)
    {
        if (ProjectPath.IsPrivate(relative, anyDepth: true)) throw new IOException($"{relative} is in the private folder of the project.");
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

    private static string CopyAndHash(string source, FileStream target, CancellationToken token)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using FileStream read = File.OpenRead(source);
        byte[] part = new byte[1 << 20];
        for (int n = read.Read(part); n > 0; n = read.Read(part))
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(part, 0, n);
            target.Write(part, 0, n);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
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
            if (BlockClipboard.StateOf(root, folder, set: false) != BlockFileState.There) continue;   // a pack, or not there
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
        string full = Place(new PhysicalFileSystem(), to, folder);
        if (!Directory.Exists(full)) return false;
        HashSet<string> mine = new(own.Select(r => Path.GetFileName(r)), StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(full, "*.wav").Any(f => !mine.Contains(Path.GetFileName(f)));
    }

    private string FreePlace(string path, bool folder)
    {
        PhysicalFileSystem fs = new();
        string extension = folder ? string.Empty : Path.GetExtension(path), stem = path[..^extension.Length];
        for (int n = 2; ; n++)
        {
            string free = string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}{extension}"), full = Place(fs, to, free);
            if (!File.Exists(full) && !Directory.Exists(full)) return free;
        }
    }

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
