using System.Collections.Concurrent;
using Ample.Audio.IO;

namespace Ample.Audio.Engine;

/// <summary>
/// The one way the engine turns a path that a block names (a recording, a sample folder, a sequence, a MIDI or lyrics file, a SoundFont) into a file of
/// the project (security finding 64, CLAUDE.md security rule 1): the form of <see cref="ProjectPath"/> that takes the file system, on the disk,
/// so a link (a junction or a symbolic link) inside the project that leads out of it is refused (AMP5203),
/// as are <c>..</c>, absolute paths and reserved names (AMP5201, AMP5202).
/// </summary>
/// <remarks>
/// A link may lead out of a build folder only into a folder its maker registered for exactly that build folder (<see cref="AllowLinks"/>): the
/// assistant's stages link the folders of the project they copy (AiService.StageProject). The registration is per build folder, never a setting of
/// the process, so a project that is not a stage gets no allowed link roots at all.
/// </remarks>
public static class EngineFiles
{
    private static readonly PhysicalFileSystem Disk = new();
    // paths compare as the file system does: without case on Windows, with case elsewhere
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly ConcurrentDictionary<string, string[]> LinkRoots = new(PathComparer);

    /// <summary>Resolves a path a block names inside the project folder it is built in.</summary>
    /// <param name="projectRoot">The folder the block is built in.</param>
    /// <param name="relative">The path as the song writes it.</param>
    /// <returns>The full path inside the project.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5201, AMP5202 or AMP5203 when the path or a link on it leads out.</exception>
    public static string Resolve(string projectRoot, string relative)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        return ProjectPath.Resolve(Disk, projectRoot, relative, LinkRoots.TryGetValue(Key(projectRoot), out string[]? roots) ? roots : null);
    }

    /// <summary>Lets the links of one build folder lead into another folder (an assistant's stage that links the folders of its project).</summary>
    /// <param name="buildRoot">The build folder (the stage).</param>
    /// <param name="target">The folder its links may lead into (the project the stage copies).</param>
    public static void AllowLinks(string buildRoot, string target)
    {
        ArgumentNullException.ThrowIfNull(buildRoot);
        ArgumentNullException.ThrowIfNull(target);
        string full = Path.GetFullPath(target);
        LinkRoots.AddOrUpdate(Key(buildRoot), [full], (_, was) => was.Contains(full, PathComparer) ? was : [.. was, full]);
    }

    /// <summary>Forgets what <see cref="AllowLinks"/> allowed for a build folder (the stage is deleted).</summary>
    /// <param name="buildRoot">The build folder.</param>
    public static void ForgetLinks(string buildRoot)
    {
        ArgumentNullException.ThrowIfNull(buildRoot);
        LinkRoots.TryRemove(Key(buildRoot), out _);
    }

    /// <summary>
    /// The files of a folder that was resolved inside the project (a sample folder), without a file that is a link leading out of that folder
    /// (security finding 68: the folder itself is checked by <see cref="Resolve"/>, but a symbolic link to a file inside it was read as it was).
    /// </summary>
    /// <param name="folderFull">The resolved folder.</param>
    /// <param name="pattern">The search pattern, for example <c>*.wav</c>.</param>
    /// <returns>The files, a link that leads out of the folder left out.</returns>
    public static IEnumerable<string> FilesIn(string folderFull, string pattern)
    {
        ArgumentNullException.ThrowIfNull(folderFull);
        string root = Path.GetFullPath(folderFull);
        string rootReal = ProjectPath.Physical(root);
        foreach (string file in Directory.EnumerateFiles(root, pattern))
        {
            // where the link really ends, a link on the way included (ProjectPath.Physical)
            if (new FileInfo(file).LinkTarget is not null && !ProjectPath.IsInside(rootReal, ProjectPath.Physical(file))) continue;
            yield return file;
        }
    }

    private static string Key(string root) => Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
