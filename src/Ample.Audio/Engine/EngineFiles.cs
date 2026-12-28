using System.Collections.Concurrent;
using Ample.Audio.IO;

namespace Ample.Audio.Engine;

/// <summary>
/// The one way the engine turns a path that a block names (a recording, a sample folder, a sequence, a MIDI or lyrics file, a SoundFont) into a file of
/// the project (security finding 64, CLAUDE.md security rule 1): the form of <see cref="ProjectPath"/> that takes the file system, on the disk,
/// so a link (a junction or a symbolic link) inside the project that leads out of it is refused (AMP5203),
/// as are <c>..</c>, absolute paths, reserved names and the private folder .ample (AMP5201, AMP5202).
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
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Virtuals = new(PathComparer);
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> VirtualFolders = new(PathComparer);
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> UsedFiles = new(PathComparer);
    private static readonly ConcurrentDictionary<string, string> ReadRoots = new(PathComparer);

    /// <summary>
    /// Gives a build folder a folder it reads from (the VLC player: the folder of the song or its project, read in place, never copied, never
    /// written): every name a block reads is resolved in <paramref name="folder"/> with the checks of <see cref="ProjectPath"/> (no "..", no absolute
    /// part, no link that leads out, nothing of .ample), while the build writes only into its own folder (its .ample: takes, checkpoints).
    /// </summary>
    /// <param name="buildRoot">The folder the build runs in and writes to.</param>
    /// <param name="folder">The folder it reads its files from.</param>
    public static void RegisterReadRoot(string buildRoot, string folder) => ReadRoots[Key(buildRoot)] = Path.GetFullPath(folder);

    /// <summary>The folder a build reads its files from: the registered read folder, else the build folder itself.</summary>
    /// <param name="buildRoot">The build folder.</param>
    /// <returns>The folder.</returns>
    public static string ReadRootOf(string buildRoot) => ReadRoots.TryGetValue(Key(buildRoot), out string? folder) ? folder : buildRoot;

    /// <summary>
    /// Gives a build folder files that are not in it (the CLI's <c>--file name=path</c>): a block that names <paramref name="files"/> key reads that file. The keys are plain
    /// relative names that the caller checked; nothing is written to the folder.
    /// </summary>
    /// <param name="buildRoot">The folder the build reads its files from.</param>
    /// <param name="files">Name (with /) to the full path of the file to read.</param>
    public static void RegisterVirtual(string buildRoot, IReadOnlyDictionary<string, string> files) => Virtuals[Key(buildRoot)] = files;

    /// <summary>
    /// Gives a build folder whole folders that are not in it (the CLI's <c>--folder name=path</c>): a path below <paramref name="folders"/> key reads the file of that folder.
    /// The part below the name goes through <see cref="ProjectPath"/> with the folder as the root, so ".." , an absolute part and a link that leads out are refused, at every open.
    /// </summary>
    /// <param name="buildRoot">The folder the build reads its files from.</param>
    /// <param name="folders">Name (with /) to the full path of the folder to read.</param>
    public static void RegisterVirtualFolders(string buildRoot, IReadOnlyDictionary<string, string> folders) => VirtualFolders[Key(buildRoot)] = folders;

    /// <summary>Forgets the virtual files and folders of a build folder.</summary>
    public static void UnregisterVirtual(string buildRoot)
    {
        Virtuals.TryRemove(Key(buildRoot), out _);
        VirtualFolders.TryRemove(Key(buildRoot), out _);
        ReadRoots.TryRemove(Key(buildRoot), out _);
    }

    /// <summary>
    /// The names under which a song built in a folder reads a file that is not in it (<see cref="RegisterVirtual"/>, <see cref="RegisterVirtualFolders"/>): a package puts the
    /// file at those names, so the song finds it there again. A name that stands for another file by now is not given.
    /// </summary>
    /// <param name="buildRoot">The folder the build reads its files from.</param>
    /// <param name="file">The full path of the file.</param>
    /// <returns>The names (with /), in a fixed order; empty for a file that is no virtual file.</returns>
    public static IReadOnlyList<string> VirtualNamesOf(string buildRoot, string file)
    {
        ArgumentNullException.ThrowIfNull(buildRoot);
        ArgumentNullException.ThrowIfNull(file);
        string full = Path.GetFullPath(file), key = Key(buildRoot);
        SortedSet<string> names = new(StringComparer.Ordinal);
        IReadOnlyDictionary<string, string>? files = Virtuals.GetValueOrDefault(key);
        foreach (KeyValuePair<string, string> one in files ?? new Dictionary<string, string>())
        {
            if (PathComparer.Equals(Path.GetFullPath(one.Value), full)) names.Add(one.Key);
        }

        foreach (KeyValuePair<string, string> folder in VirtualFolders.GetValueOrDefault(key) ?? new Dictionary<string, string>())
        {
            string below = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder.Value)) + Path.DirectorySeparatorChar;
            if (full.Length <= below.Length || !PathComparer.Equals(full[..below.Length], below)) continue;
            string name = folder.Key + "/" + full[below.Length..].Replace(Path.DirectorySeparatorChar, '/');
            if (files?.ContainsKey(name) != true) names.Add(name);   // a --file at this name stands before the folder
        }

        return [.. names];
    }

    private static string? InVirtualFolder(string projectRoot, string relative)
    {
        if (!VirtualFolders.TryGetValue(Key(projectRoot), out IReadOnlyDictionary<string, string>? folders)) return null;
        string name = VirtualName(relative);
        foreach (KeyValuePair<string, string> folder in folders)
        {
            if (string.Equals(name, folder.Key, StringComparison.Ordinal) || string.Equals(name, folder.Key + "/", StringComparison.Ordinal)) return folder.Value;
            if (name.StartsWith(folder.Key + "/", StringComparison.Ordinal))
            {
                return ProjectPath.Resolve(Disk, folder.Value, name[(folder.Key.Length + 1)..], null);
            }
        }

        return null;
    }

    /// <summary>Starts recording the files a build resolves in a folder (name as the song wrote it, full path); <see cref="StopRecording"/> returns them.</summary>
    public static void StartRecording(string buildRoot) => UsedFiles[Key(buildRoot)] = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Stops recording and returns what was resolved.</summary>
    public static IReadOnlyDictionary<string, string> StopRecording(string buildRoot) =>
        UsedFiles.TryRemove(Key(buildRoot), out ConcurrentDictionary<string, string>? used) ? used : new Dictionary<string, string>();

    private static string VirtualName(string relative)
    {
        string name = relative.Replace('\\', '/');
        return name.StartsWith("./", StringComparison.Ordinal) ? name[2..] : name;
    }

    private static string Recorded(string projectRoot, string relative, string full)
    {
        if (UsedFiles.TryGetValue(Key(projectRoot), out ConcurrentDictionary<string, string>? used)) used[relative] = full;
        return full;
    }

    /// <summary>Resolves a path a block names inside the project folder it is built in.</summary>
    /// <param name="projectRoot">The folder the block is built in.</param>
    /// <param name="relative">The path as the song writes it.</param>
    /// <returns>The full path inside the project.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5201, AMP5202 or AMP5203 when the path or a link on it leads out; AMP5202 when
    /// it names the private folder of the project (.ample), however it is written (<see cref="ProjectPath.IsPrivate(string)"/>).</exception>
    public static string Resolve(string projectRoot, string relative)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        string full = ResolveWithPrivate(projectRoot, relative);

        // the one rule for the private folder; checked on the path as written, after Resolve refused an empty one
        if (ProjectPath.IsPrivate(relative))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5202", "A block cannot read the private folder of the project (.ample).");
        }

        // a link inside the project that leads into .ample: the text above does not show it
        if (ProjectPath.LeadsIntoPrivate(ReadRootOf(projectRoot), full))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5202", "A block cannot read the private folder of the project (.ample) through a link.");
        }

        return full;
    }

    /// <summary>
    /// <see cref="Resolve"/> with the same checks except the private folder: only for putting back a backup, which holds files of .ample.
    /// A block, a command or a shared file never uses it.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="relative">The path as the backup lists it.</param>
    /// <returns>The full path inside the project.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5201, AMP5202 or AMP5203 when the path or a link on it leads out.</exception>
    public static string ResolveWithPrivate(string projectRoot, string relative)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        // every path goes through the one check first; a virtual file only changes which file a checked name stands for
        string checkedPath = ProjectPath.Resolve(Disk, ReadRootOf(projectRoot), relative, LinkRoots.TryGetValue(Key(projectRoot), out string[]? roots) ? roots : null);
        if (Virtuals.TryGetValue(Key(projectRoot), out IReadOnlyDictionary<string, string>? virtuals) && virtuals.TryGetValue(VirtualName(relative), out string? virtualFile))
        {
            return Recorded(projectRoot, relative, virtualFile);
        }

        return InVirtualFolder(projectRoot, relative) is { } inFolder ? Recorded(projectRoot, relative, inFolder) : Recorded(projectRoot, relative, checkedPath);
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
