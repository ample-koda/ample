using System.Text;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>
/// The files of a sample folder (a drum kit of a project or of an installed pack) for the browser, read-only: the names the folder itself lists
/// and the bytes of one of them. A file is found by its name in the list of the folder, never by joining text onto a path.
/// </summary>
public static class SampleFolderFiles
{
    /// <summary>The most files one folder lists and the most bytes of one file the browser is given.</summary>
    public const int MaxFiles = 512, MaxFileBytes = 32 * 1024 * 1024;

    /// <summary>What a folder holds: the text of its <c>set.json</c> (or null) and the names of its WAV files, sorted, without the extension.</summary>
    /// <param name="Folder">The folder as the song writes it.</param>
    /// <param name="Settings">The text of the settings file, or null.</param>
    /// <param name="Names">The names of the WAV files.</param>
    /// <param name="Stamps">For every file its size and the time it was written, so a page can tell that a file changed.</param>
    public sealed record Listing(string Folder, string? Settings, IReadOnlyList<string> Names, IReadOnlyList<string> Stamps);

    /// <summary>Whether a folder value may be asked for: a project folder or a <c>pack:</c> folder, relative, with plain parts only.</summary>
    /// <param name="folder">The value.</param>
    /// <returns>True when its text is acceptable (the folder is still resolved and checked afterwards).</returns>
    public static bool IsAcceptable(string folder)
    {
        if (string.IsNullOrEmpty(folder) || folder.Length > 300 || folder.EndsWith(".sfz", StringComparison.OrdinalIgnoreCase)) return false;
        string path = folder.StartsWith("pack:", StringComparison.Ordinal) ? folder["pack:".Length..] : folder;
        if (path.Length == 0 || path.Contains('\\', StringComparison.Ordinal) || path.Contains(':', StringComparison.Ordinal) || path.Contains('%', StringComparison.Ordinal)) return false;
        if (path.StartsWith('/') || path.EndsWith('/') || path.Any(char.IsControl)) return false;
        return path.Split('/').All(part => part.Length > 0 && part != "." && part != ".." && part.Trim() == part && !part.EndsWith('.'));
    }

    /// <summary>Lists a folder.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="ampleRoot">The AMPLE folder (installed packs are searched there too).</param>
    /// <param name="folder">The folder value.</param>
    /// <returns>The listing.</returns>
    /// <exception cref="AmpleException">AMP5350 when the value or the folder cannot be used.</exception>
    public static Listing List(string projectRoot, string? ampleRoot, string folder)
    {
        string full = FolderFull(projectRoot, ampleRoot, folder);
        string[] files = [.. EngineFiles.FilesIn(full, "*.wav").OrderBy(f => f, StringComparer.Ordinal)];
        if (files.Length == 0 || files.Length > MaxFiles) throw new AmpleException("AMP5350", $"The sample folder '{folder}' holds no WAV files or more than {MaxFiles}.");
        string settings = Path.Combine(full, SampleSet.SettingsFile);
        string? text = File.Exists(settings) && new FileInfo(settings).Length <= 64 * 1024 && ProjectPath.IsPhysicallyInside(full, settings) ? File.ReadAllText(settings, Encoding.UTF8) : null;
        return new Listing(folder, text, [.. files.Select(f => Path.GetFileNameWithoutExtension(f))], [.. files.Select(Stamp)]);
    }

    private static string Stamp(string file)
    {
        FileInfo info = new(file);
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        return info.Length.ToString(invariant) + ":" + info.LastWriteTimeUtc.Ticks.ToString(invariant);
    }

    /// <summary>The path of one file of a folder: the file of the folder's own list with this name.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="ampleRoot">The AMPLE folder.</param>
    /// <param name="folder">The folder value.</param>
    /// <param name="name">The name of the file without its extension, as <see cref="List"/> gives it.</param>
    /// <returns>The full path of the listed file.</returns>
    /// <exception cref="AmpleException">AMP5350 when the folder cannot be used or lists no such file.</exception>
    public static string FileOf(string projectRoot, string? ampleRoot, string folder, string name)
    {
        string full = FolderFull(projectRoot, ampleRoot, folder);
        string? listed = EngineFiles.FilesIn(full, "*.wav").FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.Ordinal));
        if (listed is null || new FileInfo(listed).Length > MaxFileBytes) throw new AmpleException("AMP5350", $"The sample folder '{folder}' lists no file '{name}'.");
        return listed;
    }

    /// <summary>The text of a <c>.ampledrum</c> file of the project (the voices of a kit made of voices), for the browser: found inside the project, no link that leads out, size capped.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="path">The project path as the song writes it.</param>
    /// <returns>The text of the file.</returns>
    /// <exception cref="AmpleException">AMP5350 when the path is not a plain .ampledrum path or the file is not there or too large; AMP5201 and the like when a link leads out.</exception>
    public static string VoiceFile(string projectRoot, string path)
    {
        if (!IsAcceptable(path) || !Ample.Language.DrumVoiceFile.IsPath(path) || ProjectPath.IsPrivate(path)) throw new AmpleException("AMP5350", $"The drum voice file '{path}' cannot be used.");
        FileInfo info = new(EngineFiles.Resolve(projectRoot, path));
        if (!info.Exists || info.Length > Ample.Language.DrumVoiceFile.MaxBytes) throw new AmpleException("AMP5350", $"The drum voice file '{path}' is not there or too large.");
        return File.ReadAllText(info.FullName, Encoding.UTF8);
    }

    private static string FolderFull(string projectRoot, string? ampleRoot, string folder)
    {
        if (!IsAcceptable(folder)) throw new AmpleException("AMP5350", $"The sample folder '{folder}' cannot be used.");
        string full = SampleSet.ResolveFolder(projectRoot, ampleRoot, folder);
        if (!Directory.Exists(full)) throw ProjectFileMessages.NotInProject($"The sample folder '{folder}'", folder, projectRoot, null);
        return full;
    }
}
