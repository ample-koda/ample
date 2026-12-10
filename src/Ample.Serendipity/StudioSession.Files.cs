using System.IO;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>What a move or rename changes: the paths, and the lines of songs and modules that follow it (the preview).</summary>
/// <param name="Source">The project path that moves.</param>
/// <param name="Destination">Where it goes.</param>
/// <param name="IsFolder">True for a folder.</param>
/// <param name="Plan">The edits of the references (empty without a refactor).</param>
public sealed record ProjectMove(string Source, string Destination, bool IsFolder, RefactorPlan Plan);

/// <summary>
/// The file actions of the Solution Explorer (plan/native-studio-gaps.md, "Project tree"): new folder, new file of a kind, duplicate, rename and move (with the
/// references in songs and modules following, as the server's <c>/api/project/rename</c>), delete. Every change goes through the command path of the project
/// (the black box journal keeps a pre-image, so a delete can be brought back), the same commands the server uses, and every path goes through
/// <see cref="ProjectPathRules"/>. The person is asked first by the window; this class only checks and does.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>The most files a duplicate or a delete of a folder handles.</summary>
    public const int MaxTreeFiles = 5000;

    /// <summary>The most bytes a duplicate copies.</summary>
    public const long MaxCopyBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Makes a folder in a folder of the project.</summary>
    /// <param name="parent">The project path of the folder it goes in (empty for the root).</param>
    /// <param name="name">The name the person typed.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The project path of the new folder.</returns>
    public async Task<string> CreateFolderAsync(string parent, string name, CancellationToken cancellationToken = default)
    {
        RefuseRemote();
        if (ProjectPathRules.NameProblem(name) is { } problem) throw new AmpleException("AMP5285", problem);
        string relative = ProjectPathRules.Child(parent, name);
        string full = ProjectPathRules.Resolve(ProjectRoot, relative);
        if (!Directory.Exists(Path.GetDirectoryName(full)) || Taken(full)) throw new AmpleException("AMP5243", $"There is already something called {relative}.");
        await RunCommandsAsync(bus => bus.ExecuteAsync(new CreateFolderCommand(relative), cancellationToken).AsTask(), cancellationToken).ConfigureAwait(false);
        RecordProject("Made the folder " + relative);
        return relative;
    }

    /// <summary>Makes a file of a kind (lyrics, chords, MIDI clip, module, component, note, sequence, sample folder) in a folder, with a valid start, as the server does.</summary>
    /// <param name="kindId">The kind (<see cref="NewFileKinds.All"/>; a song has its own dialog).</param>
    /// <param name="name">The name the person typed (without the extension).</param>
    /// <param name="folder">The project path of the folder, or null for the default folder of the kind.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The project path of the new file or folder.</returns>
    public async Task<string> NewFileAsync(string kindId, string name, string? folder, CancellationToken cancellationToken = default)
    {
        RefuseRemote();
        if (kindId == "song") throw new AmpleException("AMP5285", "A new song is made with New song….");
        string made = string.Empty;
        await RunCommandsAsync(
            async (bus, manifest) =>
            {
                NewFile item = NewFileKinds.Build(kindId, name, folder, 100, manifest.MasterSeed);
                string full = ProjectPathRules.Resolve(ProjectRoot, item.Path);
                if (Taken(full)) throw new AmpleException("AMP5243", $"There is already something called {item.Path}.");
                // the default folders (lyrics, assets/midi ...) are made when they are not there yet
                string[] parts = item.Path.Split('/');
                string built = string.Empty;
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    built = ProjectPathRules.Child(built, parts[i]);
                    if (!Directory.Exists(ProjectPathRules.Resolve(ProjectRoot, built))) await bus.ExecuteAsync(new CreateFolderCommand(built), cancellationToken).ConfigureAwait(false);
                }

                if (item.IsFolder) await bus.ExecuteAsync(new CreateFolderCommand(item.Path), cancellationToken).ConfigureAwait(false);
                else await bus.ExecuteAsync(new ImportFileCommand(item.Path, item.Bytes!), cancellationToken).ConfigureAwait(false);
                made = item.Path;
            },
            cancellationToken).ConfigureAwait(false);
        RecordProject("Made " + made);
        return made;
    }

    /// <summary>Copies a file or a folder (with what is in it, links left out) next to itself under a free name ("beat copy.wav").</summary>
    /// <param name="relative">The project path.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The project path of the copy.</returns>
    public async Task<string> DuplicateAsync(string relative, CancellationToken cancellationToken = default)
    {
        RefuseRemote();
        string from = ProjectPathRules.Resolve(ProjectRoot, relative);
        bool folder = Directory.Exists(from);
        if (!folder && !File.Exists(from)) throw new AmpleException("AMP5243", $"{relative} does not exist.");
        string parent = ProjectPathRules.FolderOf(relative);
        string parentFull = Path.GetDirectoryName(from)!;
        string name = ProjectPathRules.CopyName(Path.GetFileName(from), candidate => Taken(Path.Combine(parentFull, candidate)));
        string destination = ProjectPathRules.Child(parent, name);
        _ = ProjectPathRules.Resolve(ProjectRoot, destination);
        List<(string Relative, string? Full)> plan = [];   // folders first (Full null), then files, in order
        long bytes = 0;
        Collect(from, destination, plan, ref bytes);
        await RunCommandsAsync(
            async bus =>
            {
                foreach ((string target, string? source) in plan)
                {
                    if (source is null) await bus.ExecuteAsync(new CreateFolderCommand(target), cancellationToken).ConfigureAwait(false);
                    else await bus.ExecuteAsync(new ImportFileCommand(target, await File.ReadAllBytesAsync(source, cancellationToken).ConfigureAwait(false)), cancellationToken).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);
        RecordProject("Duplicated " + relative + " as " + destination);
        return destination;
    }

    /// <summary>
    /// Works out a move or rename without doing it: where it goes, and every line of the songs and modules that names it (with <paramref name="refactor"/>).
    /// A destination that is taken, a folder into itself, the private folder or a link is refused.
    /// </summary>
    /// <param name="source">The project path that moves.</param>
    /// <param name="destination">The new project path.</param>
    /// <param name="refactor">True: the references follow (the default of the web); false: only the file moves.</param>
    /// <returns>The move with its edits.</returns>
    public ProjectMove PlanMove(string source, string destination, bool refactor = true)
    {
        string from = ProjectPathRules.Resolve(ProjectRoot, source);
        string to = ProjectPathRules.Resolve(ProjectRoot, destination);
        string sourcePath = ProjectPathRules.RelativeOf(ProjectRoot, from) ?? throw new AmpleException("AMP5243", "That cannot be moved.");
        string destinationPath = ProjectPathRules.RelativeOf(ProjectRoot, to) ?? Path.GetRelativePath(ProjectRoot, to).Replace('\\', '/');
        if (ProjectPathRules.NameProblem(Path.GetFileName(to)) is { } problem) throw new AmpleException("AMP5285", problem);
        bool folder = Directory.Exists(from);
        if (!folder && !File.Exists(from)) throw new AmpleException("AMP5243", $"{sourcePath} does not exist.");
        string parent = Path.GetDirectoryName(to)!;
        bool sameName = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);   // only the letter case changes
        if (!Directory.Exists(parent) || (!sameName && Taken(to))) throw new AmpleException("AMP5243", $"There is already something called {destinationPath}.");
        if (folder && Ample.Audio.IO.ProjectPath.IsInside(from, to) && !sameName) throw new AmpleException("AMP5243", "A folder cannot be moved into itself.");
        RefactorPlan plan = new([], new Dictionary<string, string>());
        if (refactor) plan = ProjectRefactor.Plan(SourceTexts(), sourcePath, destinationPath, folder);
        return new ProjectMove(sourcePath, destinationPath, folder, plan);
    }

    /// <summary>Does a move that <see cref="PlanMove"/> worked out: the file or folder moves, then every song and module that named it gets its new text.</summary>
    /// <param name="move">The move.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The project paths of the files whose text changed, where they are after the move.</returns>
    public async Task<IReadOnlyList<string>> MoveAsync(ProjectMove move, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(move);
        RefuseRemote();
        List<string> rewritten = [];
        await RunCommandsAsync(
            async bus =>
            {
                bool caseOnly = string.Equals(move.Source, move.Destination, StringComparison.OrdinalIgnoreCase);
                if (caseOnly)
                {
                    // a rename that only changes the letter case goes through a free name in between (the file system sees one name)
                    string between = ProjectPathRules.Child(ProjectPathRules.FolderOf(move.Source), "." + Guid.NewGuid().ToString("N")[..8] + ".moving");
                    await bus.ExecuteAsync(new MoveProjectPathCommand(move.Source, between, move.IsFolder), cancellationToken).ConfigureAwait(false);
                    await bus.ExecuteAsync(new MoveProjectPathCommand(between, move.Destination, move.IsFolder), cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await bus.ExecuteAsync(new MoveProjectPathCommand(move.Source, move.Destination, move.IsFolder), cancellationToken).ConfigureAwait(false);
                }

                foreach ((string path, string text) in move.Plan.Texts)
                {
                    string target = ProjectRefactor.PathAfterMove(path, move.Source, move.Destination, move.IsFolder);
                    _ = ProjectPathRules.Resolve(ProjectRoot, target);
                    await bus.ExecuteAsync(new WriteFileCommand(target, text), cancellationToken).ConfigureAwait(false);
                    rewritten.Add(target);
                }
            },
            cancellationToken).ConfigureAwait(false);
        RecordProject($"Moved {move.Source} to {move.Destination}" + (rewritten.Count > 0 ? $" ({rewritten.Count} files followed)" : string.Empty));
        return rewritten;
    }

    /// <summary>
    /// Deletes files and folders (a folder with what is in it) through the journal: every file keeps a pre-image there, so it can be brought back. A selection
    /// that holds a folder and something inside it deletes the folder once. A link inside a folder, the private folder or a path outside the project is refused
    /// before anything is deleted.
    /// </summary>
    /// <param name="relatives">The project paths.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many files were deleted.</returns>
    public async Task<int> DeleteAsync(IReadOnlyList<string> relatives, CancellationToken cancellationToken = default)
    {
        RefuseRemote();
        List<(string Relative, bool Folder)> steps = [];   // files before the folder that holds them
        foreach (string relative in ProjectPathRules.Outermost(relatives))
        {
            string full = ProjectPathRules.Resolve(ProjectRoot, relative);
            if (File.Exists(full))
            {
                steps.Add((relative, false));
            }
            else if (Directory.Exists(full))
            {
                AddTree(full, relative, steps);
            }
            else
            {
                throw new AmpleException("AMP5243", $"{relative} does not exist.");
            }

            if (steps.Count > MaxTreeFiles) throw new AmpleException("AMP5285", $"More than {MaxTreeFiles} files: delete them in parts.");
        }

        int files = steps.Count(s => !s.Folder);
        await RunCommandsAsync(
            async bus =>
            {
                foreach ((string relative, bool folder) in steps)
                {
                    if (folder) await bus.ExecuteAsync(new DeleteFolderCommand(relative), cancellationToken).ConfigureAwait(false);
                    else await bus.ExecuteAsync(new DeleteFileCommand(relative), cancellationToken).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);
        RecordProject($"Deleted {string.Join(", ", ProjectPathRules.Outermost(relatives))}");
        return files;
    }

    /// <summary>The songs and modules of the project that name a path (a file, or anything under a folder): the "Show where used" of a file.</summary>
    /// <param name="relative">The project path.</param>
    /// <returns>The files and lines that name it.</returns>
    public IReadOnlyList<PathEdit> WhereUsed(string relative)
    {
        string full = ProjectPathRules.Resolve(ProjectRoot, relative);
        string path = ProjectPathRules.RelativeOf(ProjectRoot, full) ?? relative;
        // the references a move would change are the places that name it: a move to a name nobody writes shows each of them
        return ProjectRefactor.Plan(SourceTexts(), path, path + ".where-used-probe", Directory.Exists(full)).Edits;
    }

    // a mirror of a server's project changes its files on the server (W41): the tree's actions are for a local project
    private void RefuseRemote()
    {
        if (Upstream is not null) throw new AmpleException("AMP5285", "The files of a server's project are changed on the server.");
    }

    private static bool Taken(string full)
    {
        if (File.Exists(full) || Directory.Exists(full)) return true;
        string? parent = Path.GetDirectoryName(full);
        string name = Path.GetFileName(full);
        return parent is not null && Directory.Exists(parent)
            && Directory.EnumerateFileSystemEntries(parent).Any(e => string.Equals(Path.GetFileName(e), name, StringComparison.OrdinalIgnoreCase));
    }

    // a junction or symlink (of a file or a folder); one that cannot be read counts as a link, so it is never walked or changed
    private static bool IsLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // the songs and modules of the project (links and the private folder left out), as the server's refactor reads them
    private List<(string Path, string Text)> SourceTexts()
    {
        List<(string Path, string Text)> sources = [];
        Stack<string> folders = new();
        folders.Push(ProjectRoot);
        int seen = 0;
        while (folders.Count > 0 && seen < MaxTreeFiles * 4)
        {
            string folder = folders.Pop();
            foreach (string directory in Directory.EnumerateDirectories(folder))
            {
                if (Path.GetFileName(directory).Equals(".ample", StringComparison.OrdinalIgnoreCase) || IsLink(directory)) continue;
                folders.Push(directory);
            }

            foreach (string file in Directory.EnumerateFiles(folder))
            {
                seen++;
                string extension = Path.GetExtension(file);
                if (!extension.Equals(".amplet", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".module", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsLink(file)) continue;
                sources.Add((Path.GetRelativePath(ProjectRoot, file).Replace('\\', '/'), File.ReadAllText(file)));
            }
        }

        return sources;
    }

    // what a copy of a file or folder writes, in order (folders first); counted and capped before anything is written
    private void Collect(string from, string target, List<(string Relative, string? Full)> plan, ref long bytes)
    {
        if (plan.Count > MaxTreeFiles) throw new AmpleException("AMP5285", $"More than {MaxTreeFiles} files: copy them in parts.");
        if (Directory.Exists(from))
        {
            plan.Add((target, null));
            foreach (string entry in Directory.EnumerateFileSystemEntries(from).Order(StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(entry);
                if (name.Equals(".ample", StringComparison.OrdinalIgnoreCase) || IsLink(entry)) continue;   // links are not copied
                Collect(entry, ProjectPathRules.Child(target, name), plan, ref bytes);
            }

            return;
        }

        bytes += new FileInfo(from).Length;
        if (bytes > MaxCopyBytes) throw new AmpleException("AMP5285", "The copy would be bigger than 2 GB.");
        plan.Add((target, from));
    }

    // a folder's files and folders for a delete: the deepest first, the folder itself last; a link inside refuses the whole delete
    private void AddTree(string full, string relative, List<(string Relative, bool Folder)> steps)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(full).Order(StringComparer.OrdinalIgnoreCase))
        {
            string child = ProjectPathRules.Child(relative, Path.GetFileName(entry));
            if (IsLink(entry)) throw new AmpleException("AMP5285", $"{child} is a link: delete it on its own first.");
            if (Directory.Exists(entry)) AddTree(entry, child, steps);
            else steps.Add((child, false));
            if (steps.Count > MaxTreeFiles) throw new AmpleException("AMP5285", $"More than {MaxTreeFiles} files: delete them in parts.");
        }

        steps.Add((relative, true));
    }

    /// <summary>
    /// Makes a checkpoint of the project's sources in its history (todo N2: Save all), the same <c>history.db</c> and the same <see cref="HistoryService"/> the server
    /// and the web use; nothing happens when nothing changed since the last checkpoint. A mirror of a server's project makes none (the server keeps its history).
    /// </summary>
    /// <param name="message">The name of the checkpoint.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>True when a checkpoint was made.</returns>
    public async Task<bool> CheckpointAsync(string message, CancellationToken cancellationToken = default)
    {
        if (Upstream is not null) return false;
        bool made = false;
        await RunCommandsAsync(
            async bus =>
            {
                Ample.Storage.History.HistoryService history = await Ample.Storage.History.HistoryService.OpenAsync(
                    Fs, Clock, ProjectRoot, Ample.Storage.Takes.Takebank.Open(Fs, Clock, ProjectRoot), bus, cancellationToken).ConfigureAwait(false);
                made = await history.CheckpointAsync(message, cancellationToken).ConfigureAwait(false) is not null;
            },
            cancellationToken).ConfigureAwait(false);
        return made;
    }

    // runs commands through the journal of this project, one after the other, while the project slot is held (a build waits)
    private Task RunCommandsAsync(Func<CommandBus, Task> work, CancellationToken cancellationToken) =>
        RunCommandsAsync((bus, _) => work(bus), cancellationToken);

    /// <summary>Reads the settings of the project (M2).</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The settings.</returns>
    public async Task<ProjectSettings> ReadProjectSettingsAsync(CancellationToken cancellationToken = default)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false);
        return open.Manifest.Settings;
    }

    /// <summary>Saves the settings of the project through the command path (M2); the settings it was made from are given, so a change made meanwhile is not lost.</summary>
    /// <param name="settings">The new settings.</param>
    /// <param name="basis">The settings they were made from.</param>
    /// <param name="cancellationToken">Stops the save.</param>
    /// <returns>When it is done.</returns>
    public async Task SaveProjectSettingsAsync(ProjectSettings settings, ProjectSettings basis, CancellationToken cancellationToken = default)
    {
        RefuseRemote();
        await RunCommandsAsync(bus => bus.ExecuteAsync(new SetSettingsCommand(settings, basis), cancellationToken).AsTask(), cancellationToken).ConfigureAwait(false);
        RecordProject("Changed the project settings");
    }

    private async Task RunCommandsAsync(Func<CommandBus, ProjectManifest, Task> work, CancellationToken cancellationToken)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
        using Journal journal = await Journal.OpenAsync(Fs, Clock, ProjectRoot, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        await work(new CommandBus(journal, new CommandContext(Fs, ProjectRoot, Clock), "ui"), open.Manifest).ConfigureAwait(false);
    }
}
