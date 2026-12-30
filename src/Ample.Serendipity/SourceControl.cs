using Ample.Core.Abstractions;
using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>What a source control system can do besides the general acts (a checkpoint, a branch, a switch). The views show an act only when the system has it.</summary>
[Flags]
public enum SourceControlFeatures
{
    /// <summary>Only the general acts.</summary>
    None = 0,

    /// <summary>One branch can be made the main one after a preview (<see cref="ISourceControlPromote"/>).</summary>
    Promote = 1,

    /// <summary>A branch can be dropped and brought back (<see cref="ISourceControlKeeping"/>).</summary>
    DropAndBringBack = 2,

    /// <summary>The content nothing can reach any more can be cleaned up (<see cref="ISourceControlKeeping"/>).</summary>
    CleanUp = 4,

    /// <summary>The project can be shown as it was in an older revision.</summary>
    LookOnly = 8,

    /// <summary>A revision can get a tag (<see cref="ISourceControlTags"/>).</summary>
    Tags = 16,

    /// <summary>A tag can be moved or removed (<see cref="ISourceControlKeeping"/>).</summary>
    MoveTags = 32,

    /// <summary>A revision knows its step in AMPLE Redux.</summary>
    ReduxLinks = 64,

    /// <summary>A checkpoint can hold some of the changed files (<see cref="ISourceControlPartial"/>).</summary>
    PartialCommit = 128,

    /// <summary>The history can be sent to and taken from another place.</summary>
    Remotes = 256,

    /// <summary>All files can be put back as in an older revision, as a new checkpoint (<see cref="ISourceControlRestore"/>).</summary>
    RestoreRevision = 512,

    /// <summary>A branch can get another name (<see cref="ISourceControlRename"/>).</summary>
    RenameBranch = 1024,

    /// <summary>A checkpoint knows the samples it was made with (<see cref="ISourceControlSamples"/>).</summary>
    Samples = 2048,

    /// <summary>The changes of a branch can be merged into the open one (<see cref="ISourceControlMerge"/>).</summary>
    Merge = 4096,
}

/// <summary>How a file on the disk differs from the newest revision of the current branch.</summary>
public enum WorkingChangeKind
{
    /// <summary>It is on the disk only.</summary>
    Added,

    /// <summary>Its text differs.</summary>
    Modified,

    /// <summary>It is in the revision only.</summary>
    Deleted,
}

/// <summary>A file that differs from the newest revision of the current branch.</summary>
/// <param name="Path">The project path.</param>
/// <param name="Kind">How it differs.</param>
public sealed record WorkingChange(string Path, WorkingChangeKind Kind);

/// <summary>Whether source control is on for the open project, and what it can do.</summary>
/// <param name="Provider">The system, or null when it is off.</param>
/// <param name="CheckpointOnSaveAll">Whether Save all makes a checkpoint.</param>
/// <param name="Reason">Why it is off, when there is more to say than that nobody turned it on.</param>
/// <param name="CanTurnOn">Whether it can be turned on here.</param>
public sealed record SourceControlState(ISourceControlProvider? Provider, bool CheckpointOnSaveAll, string? Reason, bool CanTurnOn)
{
    /// <summary>Gets whether source control is on.</summary>
    public bool IsOn => Provider is not null;

    /// <summary>Gets what the system can do; nothing when it is off.</summary>
    public SourceControlFeatures Features => Provider?.Features ?? SourceControlFeatures.None;

    /// <summary>Says whether it is on and can do this.</summary>
    /// <param name="feature">The feature.</param>
    /// <returns>True when it can.</returns>
    public bool Has(SourceControlFeatures feature) => IsOn && (Features & feature) == feature;

    /// <summary>Makes the state of a project where it is off.</summary>
    /// <param name="reason">Why, or null when nobody turned it on.</param>
    /// <param name="canTurnOn">Whether it can be turned on here.</param>
    /// <returns>The state.</returns>
    public static SourceControlState Off(string? reason = null, bool canTurnOn = true) => new(null, false, reason, canTurnOn);
}

/// <summary>The project a source control system works on.</summary>
/// <param name="Fs">The file system.</param>
/// <param name="Clock">The clock.</param>
/// <param name="Root">The project folder.</param>
/// <param name="LockProject">Takes the project slot of the session.</param>
/// <param name="BackupFolder">Gives the backup folder the person chose, or null.</param>
/// <param name="OnServer">Whether this is a copy of a project of a server.</param>
public sealed record SourceControlProject(
    IFileSystem Fs, IClock Clock, string Root, Func<CancellationToken, Task<IDisposable>> LockProject, Func<string?> BackupFolder, bool OnServer);

/// <summary>What turning source control on would do. Making it changes nothing.</summary>
/// <param name="Files">The files that are kept, by project path.</param>
/// <param name="NotKept">What is not kept, one line each, in plain words.</param>
/// <param name="Branch">The branch the work goes on in.</param>
/// <param name="Branches">The branches that exist already; empty when there is no history yet.</param>
/// <param name="Revisions">How many revisions exist already.</param>
public sealed record SourceControlPlan(IReadOnlyList<string> Files, IReadOnlyList<string> NotKept, string Branch, IReadOnlyList<string> Branches, int Revisions)
{
    /// <summary>Gets whether the project has a history already, which is then used as it is.</summary>
    public bool HasHistory => Revisions > 0;
}

/// <summary>
/// A source control system the person can choose. It is part of this program: a project can name one, and never brings one. What another system must supply is in
/// docs/history-management.md.
/// </summary>
public interface ISourceControlProvider
{
    /// <summary>
    /// Gets the name in the state file of a project: small letters, digits and dashes, at most 32. The file goes along with the folder and can come from someone else,
    /// so only AMPLE's own history is on because a project says so. Every other system must also have been turned on for that project on this computer
    /// (<see cref="SourceControlProviders.StateOf"/> asks for it), before anything of it runs.
    /// </summary>
    string Id { get; }

    /// <summary>Gets the name the person sees.</summary>
    string Name { get; }

    /// <summary>Gets what it is, in one or two sentences.</summary>
    string Description { get; }

    /// <summary>Gets what it can do besides the general acts.</summary>
    SourceControlFeatures Features { get; }

    /// <summary>Says why it cannot be used for a project, or null when it can.</summary>
    /// <param name="project">The project.</param>
    /// <returns>The reason, or null.</returns>
    string? Unavailable(SourceControlProject project);

    /// <summary>Works out what turning it on would do; changes nothing.</summary>
    /// <param name="project">The project.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The plan.</returns>
    Task<SourceControlPlan> PlanSetupAsync(SourceControlProject project, CancellationToken cancellationToken = default);

    /// <summary>Makes the project ready: the first revision when there is none. A history that exists stays as it is.</summary>
    /// <param name="project">The project.</param>
    /// <param name="firstCheckpoint">The name of the first revision.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is ready.</returns>
    Task SetUpAsync(SourceControlProject project, string firstCheckpoint, CancellationToken cancellationToken = default);

    /// <summary>Opens the history of a project for the session.</summary>
    /// <param name="project">The project.</param>
    /// <returns>The history.</returns>
    ISourceControl Open(SourceControlProject project);
}

/// <summary>The acts every source control system has.</summary>
public interface ISourceControlActs
{
    /// <summary>Reads the branches, the tags and the revisions.</summary>
    Task<HistorySnapshot> ReadHistoryAsync(CancellationToken cancellationToken = default);

    /// <summary>Makes a checkpoint of the files on the disk; false when nothing changed.</summary>
    Task<bool> CheckpointAsync(string message, CancellationToken cancellationToken = default);

    /// <summary>Makes a branch.</summary>
    Task<LineInfo> ForkAsync(string name, string? from, CancellationToken cancellationToken = default);

    /// <summary>Goes to a branch; true when work that was in no checkpoint got an automatic one first.</summary>
    Task<bool> GoAsync(string line, CancellationToken cancellationToken = default);
}

/// <summary>The history of one project in a source control system: the general acts and the reads of the views.</summary>
public interface ISourceControl : ISourceControlActs
{
    /// <summary>Raised after an act changed the history, on any thread.</summary>
    event Action? Changed;

    /// <summary>Reads the files of a branch, tag or revision; nothing changes.</summary>
    Task<IReadOnlyDictionary<string, string>> PeekAsync(string reference, CancellationToken cancellationToken = default);

    /// <summary>Lists the files that differ between two states.</summary>
    Task<IReadOnlyList<FileChange>> DiffAsync(string before, string after, CancellationToken cancellationToken = default);

    /// <summary>Lists the files on the disk that differ from the newest revision of the current branch.</summary>
    Task<IReadOnlyList<WorkingChange>> WorkingChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads a file as it is in the newest revision of the current branch, or null when it is not in it.</summary>
    Task<string?> SavedTextAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>Tags (<see cref="SourceControlFeatures.Tags"/>).</summary>
public interface ISourceControlTags
{
    /// <summary>Tags a revision.</summary>
    Task TagAsync(string name, string reference, string reason, CancellationToken cancellationToken = default);
}

/// <summary>Making a branch the main one (<see cref="SourceControlFeatures.Promote"/>).</summary>
public interface ISourceControlPromote
{
    /// <summary>Shows what making a branch the main one would change.</summary>
    Task<PromotePreview> PreviewPromoteAsync(string line, CancellationToken cancellationToken = default);

    /// <summary>Makes the previewed revision of a branch the main branch.</summary>
    Task<NodeInfo> PromoteAsync(string line, string expectedHead, CancellationToken cancellationToken = default);
}

/// <summary>Going back to an older revision without leaving the branch (<see cref="SourceControlFeatures.RestoreRevision"/>).</summary>
public interface ISourceControlRestore
{
    /// <summary>Puts all files back as in a revision, as a new checkpoint on the current branch; false when they are the same already.</summary>
    Task<bool> RestoreRevisionAsync(string reference, CancellationToken cancellationToken = default);
}

/// <summary>Another name for a branch (<see cref="SourceControlFeatures.RenameBranch"/>).</summary>
public interface ISourceControlRename
{
    /// <summary>Renames a branch.</summary>
    Task RenameLineAsync(string line, string name, CancellationToken cancellationToken = default);
}

/// <summary>Merging a branch into the open one (<see cref="SourceControlFeatures.Merge"/>).</summary>
public interface ISourceControlMerge
{
    /// <summary>Reads the files where the two parted, those on the disk and those of the branch; nothing changes.</summary>
    Task<MergeSides> ReadMergeAsync(string line, CancellationToken cancellationToken = default);

    /// <summary>Writes the files after the merge, as a new checkpoint of the open branch. Refuses when something changed since the read.</summary>
    Task<NodeInfo> MergeAsync(MergeSides sides, IReadOnlyDictionary<string, string> files, CancellationToken cancellationToken = default);
}

/// <summary>The samples a checkpoint was made with (<see cref="SourceControlFeatures.Samples"/>).</summary>
public interface ISourceControlSamples
{
    /// <summary>Lists the samples of a state that are gone ("removed") or are another file now ("changed"); empty when nothing is known of them.</summary>
    Task<IReadOnlyList<FileChange>> SampleChangesAsync(string reference, CancellationToken cancellationToken = default);
}

/// <summary>
/// The dangerous acts and the way back (<see cref="SourceControlFeatures.DropAndBringBack"/>, <see cref="SourceControlFeatures.MoveTags"/>,
/// <see cref="SourceControlFeatures.CleanUp"/>).
/// </summary>
public interface ISourceControlKeeping
{
    /// <summary>Puts a branch away; <see cref="RestoreLineAsync"/> undoes it.</summary>
    Task DropLineAsync(string line, string reason, CancellationToken cancellationToken = default);

    /// <summary>Brings a dropped branch back.</summary>
    Task RestoreLineAsync(string line, string reason, CancellationToken cancellationToken = default);

    /// <summary>The dry run of a dangerous act.</summary>
    Task<DangerPlan> PlanDangerAsync(DangerRequest request, CancellationToken cancellationToken = default);

    /// <summary>Runs a dangerous act that was shown.</summary>
    Task RunDangerAsync(DangerRequest request, DangerPlan shown, string typed, string reason, CancellationToken cancellationToken = default);
}

/// <summary>A checkpoint of some files (<see cref="SourceControlFeatures.PartialCommit"/>).</summary>
public interface ISourceControlPartial
{
    /// <summary>Makes a checkpoint of the named files only; false when none of them changed.</summary>
    Task<bool> CheckpointAsync(string message, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);
}

/// <summary>The history of a project as the flows of the window use it: the session, which refuses what the chosen system cannot do.</summary>
public interface IHistoryStore
    : ISourceControlActs, ISourceControlTags, ISourceControlPromote, ISourceControlKeeping, ISourceControlPartial, ISourceControlRestore, ISourceControlSamples, ISourceControlRename,
      ISourceControlMerge
{
}

/// <summary>The source control systems of this program, in the order the wizard lists them.</summary>
/// <param name="all">The systems.</param>
public sealed class SourceControlProviders(IReadOnlyList<ISourceControlProvider> all)
{
    /// <summary>Gets the systems that ship with AMPLE.</summary>
    public static SourceControlProviders Shipped { get; } = new([new AmpleSourceControl()]);

    /// <summary>Gets the systems.</summary>
    public IReadOnlyList<ISourceControlProvider> All { get; } = all;

    /// <summary>Finds a system by its name.</summary>
    /// <param name="id">The name.</param>
    /// <returns>The system, or null when this program has none by that name.</returns>
    public ISourceControlProvider? Find(string id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));

    /// <summary>
    /// The one rule for on and off. Off is the answer whenever something is not sure: no choice, a file that cannot be used, a system this program does not have, one
    /// that cannot be used for this project, or another system than AMPLE's own that nobody turned on for this project on this computer.
    /// </summary>
    /// <param name="choice">What the project and this computer say.</param>
    /// <param name="project">The project.</param>
    /// <returns>The state.</returns>
    public SourceControlState StateOf(SourceControlChoice choice, SourceControlProject project)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(project);
        // a copy of a server's project has its history on the server: a history made here would be another one
        if (project.OnServer) return SourceControlState.Off(OnServerText, canTurnOn: false);
        if (choice.Problem is { } problem) return SourceControlState.Off(problem, choice.CanTurnOn);
        if (choice.Provider == SourceControlChoices.OffWord) return SourceControlState.Off();
        if (Find(choice.Provider) is not { } provider)
        {
            return SourceControlState.Off($"This project uses a source control system this AMPLE does not have: \"{choice.Provider}\". Turn source control on again to choose one.");
        }

        if (provider.Id != AmpleSourceControl.ProviderId && choice.Confirmed != provider.Id)
        {
            return SourceControlState.Off($"This project uses {provider.Name}. Turn source control on to use it on this computer too.");
        }

        return provider.Unavailable(project) is { } why ? SourceControlState.Off(why) : new SourceControlState(provider, choice.CheckpointOnSaveAll, null, false);
    }

    /// <summary>The sentence for a copy of a server's project.</summary>
    public const string OnServerText = "This project is on a server, and so is its history. Open History in the web Studio of that server.";
}
