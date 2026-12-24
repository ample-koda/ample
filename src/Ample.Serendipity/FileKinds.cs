using System.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A kind of file a block can read: the extensions, the block type a drop makes and the parameter that gets the path (none for a kind that makes nothing).</summary>
/// <param name="Id">The id (midi, audio, soundfont, lyrics, sequence, module, song, folder).</param>
/// <param name="Label">A name for a person.</param>
/// <param name="Extensions">Lower-case extensions with the dot.</param>
/// <param name="Block">The preferred block type, or null.</param>
/// <param name="Param">The parameter of that block that takes the path, or null.</param>
public sealed record FileKindInfo(string Id, string Label, IReadOnlyList<string> Extensions, string? Block, string? Param);

/// <summary>
/// What kind of file a path is and which block parameters take it: the native twin of web/lib/file-kinds.mjs (one table for the board drop), plus the safe place in the
/// project where a file from outside is copied first. Pure apart from the file checks of <see cref="CopyTarget"/>.
/// </summary>
public static class FileKinds
{
    /// <summary>Gets the kinds, in the order of the web.</summary>
    public static IReadOnlyList<FileKindInfo> All { get; } =
    [
        new("midi", "MIDI file", [".mid", ".midi"], "midi", "file"),
        new("audio", "Audio file", [".wav", ".flac", ".mp3", ".ogg", ".m4a", ".aif", ".aiff"], "import-audio", "file"),
        new("soundfont", "SoundFont", [".sf2"], "gm", "file"),
        new("lyrics", "Lyrics file", [".lyr", ".lrc", ".amplelrc", ".txt"], "lyrics", "file"),
        new("sequence", "Sequence", [".ampleseq", ".seq"], "sequencer", "file"),
        new("tracker", "Tracker module", [".mod", ".nst", ".m15", ".stk", ".wow", ".s3m", ".xm", ".it", ".mptm", ".ampletracker"], "tracker", "file"),
        new("module", "Module", [".module"], null, null),
        new("song", "Song", [".amplet"], "import-amplet", "file"),
        new("folder", "Folder", [], "drums", "kit"),
    ];

    private static readonly Dictionary<string, string> UploadFolders = new(StringComparer.Ordinal)
    {
        ["midi"] = "assets/midi",
        ["audio"] = "assets/audio",
        ["soundfont"] = "samples",
        ["lyrics"] = "lyrics",
        ["tracker"] = "trackers",
    };

    /// <summary>The kind of a path, or null: a folder is the kind folder, a file goes by its extension.</summary>
    /// <param name="path">The path.</param>
    /// <param name="isFolder">Whether it is a folder.</param>
    /// <returns>The kind.</returns>
    public static FileKindInfo? KindOf(string path, bool isFolder = false)
    {
        if (isFolder) return All.First(k => k.Id == "folder");
        string ext = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
        return ext.Length > 1 ? All.FirstOrDefault(k => k.Extensions.Contains(ext)) : null;
    }

    /// <summary>Whether a parameter takes files of a kind: a file field whose accepted extensions include the kind's, or a sample-set field for a folder.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>True when it takes them.</returns>
    public static bool Accepts(TemplateParameterSpec? parameter, FileKindInfo? kind)
    {
        if (parameter is null || kind is null) return false;
        if (kind.Id == "folder") return parameter.Kind == "sampleset";
        if (parameter.Kind != "file") return false;
        HashSet<string> accept = new((parameter.Accept ?? []).Select(e => e.ToLowerInvariant()), StringComparer.Ordinal);
        return accept.Count > 0 && kind.Extensions.Any(accept.Contains);
    }

    /// <summary>The block types (with the parameter) that take a kind, the preferred one first, then by name.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="templates">The templates of the spec.</param>
    /// <returns>The choices.</returns>
    public static IReadOnlyList<(string Block, string Param)> BlocksFor(FileKindInfo? kind, IEnumerable<TemplateSpec> templates)
    {
        if (kind is null) return [];
        return [.. templates
            .SelectMany(t => t.ParameterSpecs.Values.Where(p => Accepts(p, kind)).Select(p => (Block: t.Id, Param: p.Name)))
            .OrderBy(c => c.Block == kind.Block ? 0 : 1)
            .ThenBy(c => c.Block, StringComparer.Ordinal)];
    }

    /// <summary>The project folder a file of a kind from outside is copied into (forward slashes), as on the web.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The folder.</returns>
    public static string UploadFolder(FileKindInfo kind) => UploadFolders.GetValueOrDefault(kind?.Id ?? string.Empty, "assets");

    /// <summary>
    /// The project path of a file or folder (forward slashes), or null when it is not inside the project. Decided on the resolved full paths, never on the text: "..", another
    /// letter case of the root's neighbour and a link (junction or symlink) on the way out are all outside.
    /// </summary>
    /// <param name="root">The project folder.</param>
    /// <param name="path">The path.</param>
    /// <returns>The project path.</returns>
    public static string? ProjectPath(string root, string path)
    {
        string full, top;
        try
        {
            full = Path.GetFullPath(path);
            top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        string relative = Path.GetRelativePath(top, full);
        if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return null;
        if (LinkOnTheWay(top, full)) return null;
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>
    /// Where a file from outside the project is copied: the upload folder of its kind, under its own file name (letters, digits, '.', '_' and '-'), with -2, -3, ... when the
    /// name is taken, so nothing is ever overwritten. Null when the place would not be inside the project.
    /// </summary>
    /// <param name="root">The project folder.</param>
    /// <param name="kind">The kind of the file.</param>
    /// <param name="fileName">The name of the file outside.</param>
    /// <returns>The full path to copy to.</returns>
    public static string? CopyTarget(string root, FileKindInfo kind, string fileName)
    {
        ArgumentNullException.ThrowIfNull(kind);
        string top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string stem = SafeStem(Path.GetFileNameWithoutExtension(fileName ?? string.Empty));
        string ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        if (!kind.Extensions.Contains(ext)) return null;
        string folder = Path.GetFullPath(Path.Combine(top, UploadFolder(kind).Replace('/', Path.DirectorySeparatorChar)));
        for (int n = 1; n < 1000; n++)
        {
            string candidate = Path.Combine(folder, (n == 1 ? stem : $"{stem}-{n}") + ext);
            if (ProjectPath(top, candidate) is null) return null;
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }

        return null;
    }

    /// <summary>A path as a parameter value: plain when it is a simple word, quoted when it has spaces or other characters.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The value text.</returns>
    public static string FormatValue(string path)
    {
        string v = path ?? string.Empty;
        return v.Length > 0 && v.All(c => char.IsAsciiLetterOrDigit(c) || "_./:@+-".Contains(c)) ? v : SpeechModel.Quote(v);
    }

    /// <summary>A file name stem with only safe characters (others become '-'), never empty and never a dot name.</summary>
    public static string SafeStem(string stem)
    {
        string safe = new([.. stem.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '-')]);
        safe = safe.Trim('-');
        return safe.Length == 0 ? "file" : safe;
    }

    // whether an existing folder between the root and the path is a link (a junction or symlink can lead out of the project)
    private static bool LinkOnTheWay(string top, string full)
    {
        for (string? at = Path.GetDirectoryName(full); at is not null && at.Length > top.Length; at = Path.GetDirectoryName(at))
        {
            if (Directory.Exists(at) && new DirectoryInfo(at).LinkTarget is not null) return true;
        }

        return File.Exists(full) && new FileInfo(full).LinkTarget is not null || Directory.Exists(full) && new DirectoryInfo(full).LinkTarget is not null;
    }
}
