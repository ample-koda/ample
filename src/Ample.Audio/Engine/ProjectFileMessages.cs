using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>Where a refused project file was looked for, for the AMP5350 text: whether the build may show folders, and the song's folder when known.</summary>
/// <param name="ShowPaths">The build may name folders (the CLI and the Studio; Lite and a server that others reach leave it off).</param>
/// <param name="SongFolder">The folder of the song file, when the build knows it (the CLI).</param>
public sealed record ProjectFileWhere(bool ShowPaths, string? SongFolder)
{
    /// <summary>The place of a render request.</summary>
    /// <param name="r">The request.</param>
    /// <returns>Its switch and song folder.</returns>
    public static ProjectFileWhere Of(RenderRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.ShowProjectPaths, r.SongFolder);
    }
}

/// <summary>
/// The AMP5350 text for a file or folder a block names that is not found in the folder the build takes as its project (one text for every block).
/// When the build may show folders (the CLI and the Studio) it names the folder it took as the project, and when it knows the song's folder and the file
/// is there but that folder has no .ample/project.json (a copied folder: the build then takes a folder above it, or a scratch project), it says so.
/// Otherwise (Lite, a server others reach) the text names no folder: a server path is not shown to whoever builds.
/// </summary>
public static class ProjectFileMessages
{
    /// <summary>The error for a file or folder that is not in the project folder.</summary>
    /// <param name="subject">What is missing, as the sentence starts: "The audio file 'samples/a.wav'".</param>
    /// <param name="value">The path as the song writes it.</param>
    /// <param name="projectRoot">The folder the build takes as the project.</param>
    /// <param name="where">Whether folders may be shown, and the song's folder; null gives the short text.</param>
    /// <returns>The AMP5350 error.</returns>
    public static AmpleException NotInProject(string subject, string value, string? projectRoot, ProjectFileWhere? where)
    {
        if (where is not { ShowPaths: true } || string.IsNullOrEmpty(projectRoot)) return new AmpleException("AMP5350", $"{subject} is not in the project.");
        string root = Path.GetFullPath(projectRoot);
        string hint = string.IsNullOrEmpty(where.SongFolder) ? string.Empty : Hint(value, root, where.SongFolder);
        return new AmpleException("AMP5350", $"{subject} is not in the project folder {root}.{hint}");
    }

    // the file is next to the song, in a folder that is not a project: say so (only an existence check, inside the song folder, links that lead out refused)
    private static string Hint(string value, string root, string songFolder)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string song = Path.TrimEndingDirectorySeparator(Path.GetFullPath(songFolder));
        if (string.Equals(song, Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase)) return string.Empty;
        if (File.Exists(Path.Combine(song, ".ample", "project.json"))) return string.Empty;
        string full;
        try
        {
            full = EngineFiles.Resolve(song, value.Trim().Trim('"'));
        }
        catch (AmpleException)
        {
            return string.Empty;
        }

        return File.Exists(full) || Directory.Exists(full)
            ? $" It is in the song's folder {song}, which has no .ample/project.json: run \"ample new\" there or add that file."
            : string.Empty;
    }
}
