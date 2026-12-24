using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// Source control is a choice per project, kept in the project (<see cref="SourceControlFile"/>), and starts off. While it is off this session makes and reads no history: every act and every read
/// goes through <see cref="Control"/>, which refuses. AMPLE Redux and the backups are not source control and go on as always.
/// </summary>
public sealed partial class StudioSession
{
    private readonly Lock sourceControlLock = new();
    private SourceControlState? sourceControl;
    private (ISourceControlProvider Provider, ISourceControl Control)? opened;

    /// <summary>Raised when source control was turned on or off, or a preference of it changed; on any thread.</summary>
    public event Action? SourceControlChanged;

    /// <summary>Gets or sets the choices of this computer; a test gives its own folder.</summary>
    internal SourceControlChoices SourceControlChoices { get; set; } = new(AmpleHome.DefaultPath());

    /// <summary>Gets or sets the systems there are; a test adds one.</summary>
    internal SourceControlProviders SourceControlSystems { get; set; } = SourceControlProviders.Shipped;

    /// <summary>Gets the project as a source control system sees it.</summary>
    internal SourceControlProject SourceControlProject => new(Fs, Clock, ProjectRoot, LockProjectAsync, () => BackupFolder, Upstream is not null);

    /// <summary>Gets whether source control is on for this project, and what it can do.</summary>
    public SourceControlState SourceControl
    {
        get
        {
            // whether this is a copy of a server's project can change while it is open, so that is asked every time
            if (Upstream is not null) return SourceControlState.Off(SourceControlProviders.OnServerText, canTurnOn: false);
            lock (sourceControlLock) return sourceControl ??= SourceControlSystems.StateOf(SourceControlChoices.Read(ProjectRoot), SourceControlProject);
        }
    }

    /// <summary>Reads the choices again (another AMPLE, or the settings window, can have changed them).</summary>
    public void RefreshSourceControl()
    {
        SourceControlState before = SourceControl;
        lock (sourceControlLock) sourceControl = null;
        if (SourceControl != before) SourceControlChanged?.Invoke();
    }

    /// <summary>Lists the files on the disk that differ from the newest revision of the current branch.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The files, in the order of their paths.</returns>
    public Task<IReadOnlyList<WorkingChange>> WorkingChangesAsync(CancellationToken cancellationToken = default) => Control.WorkingChangesAsync(cancellationToken);

    /// <summary>Reads a file as it is in the newest revision of the current branch.</summary>
    /// <param name="path">The project path.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The text, or null when that revision does not hold the file.</returns>
    public Task<string?> SavedTextAsync(string path, CancellationToken cancellationToken = default) => Control.SavedTextAsync(path, cancellationToken);

    /// <summary>Makes a checkpoint of the named files only, with a system that can (<see cref="SourceControlFeatures.PartialCommit"/>).</summary>
    /// <param name="message">The name.</param>
    /// <param name="paths">The project paths.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when one was made.</returns>
    public Task<bool> CheckpointAsync(string message, IReadOnlyList<string> paths, CancellationToken cancellationToken = default) =>
        Part<ISourceControlPartial>(SourceControlFeatures.PartialCommit).CheckpointAsync(message, paths, cancellationToken);

    /// <summary>
    /// Turns source control on: the first revision (only when there is none), then the backup folder, and last the choice itself. When a step fails, it stays off.
    /// </summary>
    /// <param name="setup">What the person chose.</param>
    /// <param name="progress">Told what is being done, on any thread.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is on.</returns>
    public async Task TurnOnSourceControlAsync(SourceControlSetup setup, Action<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        SourceControlProject project = SourceControlProject;
        SourceControlFileState file = SourceControlFile.Read(ProjectRoot);
        if (!file.CanReplace) throw new AmpleException("AMP5285", file.Problem ?? OffText);
        if (setup.Provider.Unavailable(project) is { } why) throw new AmpleException("AMP5285", why);
        if (setup.BackupFolder is { } folder) CheckBackupTarget(folder);   // before anything is made
        progress?.Invoke("Making the history ready…");
        await setup.Provider.SetUpAsync(project, setup.FirstCheckpoint, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Invoke("Keeping your choices…");
        if (setup.BackupFolder is { } chosen) ChooseBackupFolder(chosen);
        await Task.Run(
            () =>
            {
                if (setup.NewProjects is { } always) SourceControlChoices.WriteForNewProjects(always ? setup.Provider.Id : SourceControlChoices.OffWord);
                SourceControlChoices.Write(ProjectRoot, setup.Provider.Id, setup.CheckpointOnSaveAll);
            },
            CancellationToken.None).ConfigureAwait(false);
        RefreshSourceControl();
    }

    /// <summary>Turns source control off for this project; its history stays where it is and is found again when it is turned on.</summary>
    /// <exception cref="IOException">The choice could not be kept; source control stays on.</exception>
    public void TurnOffSourceControl()
    {
        SourceControlChoices.Write(ProjectRoot, SourceControlChoices.OffWord, null);
        RefreshSourceControl();
    }

    /// <summary>Gets the preferences as they are now.</summary>
    /// <returns>The preferences.</returns>
    public SourceControlPreferences ReadSourceControlPreferences()
    {
        SourceControlState state = SourceControl;
        return new SourceControlPreferences(!state.IsOn || state.CheckpointOnSaveAll, BackupFolder, SourceControlChoices.ForNewProjects(SourceControlSystems) is not null);
    }

    /// <summary>Changes the preferences while source control is on; what stays the same is not written.</summary>
    /// <param name="wanted">The preferences.</param>
    /// <exception cref="IOException">A choice could not be kept.</exception>
    public void ChangeSourceControlPreferences(SourceControlPreferences wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (SourceControl.Provider is not { } provider) throw new AmpleException("AMP5285", OffText);
        SourceControlPreferences now = ReadSourceControlPreferences();
        if (wanted.BackupFolder is { } folder && folder != now.BackupFolder) ChooseBackupFolder(folder);   // refuses a folder that cannot hold them, before the rest
        if (wanted.NewProjects != now.NewProjects) SourceControlChoices.WriteForNewProjects(wanted.NewProjects ? provider.Id : SourceControlChoices.OffWord);
        if (wanted.CheckpointOnSaveAll != now.CheckpointOnSaveAll) SourceControlChoices.WriteSaveAll(ProjectRoot, wanted.CheckpointOnSaveAll);
        RefreshSourceControl();
    }

    /// <summary>Turns source control on for a project that was just made here, when the person chose that for new projects. Any other project stays as it is.</summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when it was turned on.</returns>
    public async Task<bool> StartNewProjectAsync(CancellationToken cancellationToken = default)
    {
        if (!IsNew || !SourceControl.CanTurnOn) return false;
        if (SourceControlChoices.ForNewProjects(SourceControlSystems) is not { } provider) return false;
        await TurnOnSourceControlAsync(new SourceControlSetup(provider, SourceControlSetup.FirstName, true, null, null), null, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private const string OffText = "Source control is off for this project. Turn it on first.";

    // every read and every act of the history goes through here, so an item that is forgotten in a menu still cannot do anything
    private ISourceControl Control
    {
        get
        {
            SourceControlState state = SourceControl;
            if (state.Provider is not { } provider) throw new AmpleException("AMP5285", state.Reason ?? OffText);
            lock (sourceControlLock)
            {
                if (opened is { } known && ReferenceEquals(known.Provider, provider)) return known.Control;
                ISourceControl made = provider.Open(SourceControlProject);
                made.Changed += () => HistoryChanged?.Invoke();
                opened = (provider, made);
                return made;
            }
        }
    }

    // an act only some systems have
    private T Part<T>(SourceControlFeatures feature)
        where T : class
    {
        ISourceControl control = Control;
        SourceControlState state = SourceControl;
        return state.Has(feature) && control is T part ? part : throw new AmpleException("AMP5285", $"{state.Provider?.Name ?? "Source control"} cannot do this.");
    }
}
