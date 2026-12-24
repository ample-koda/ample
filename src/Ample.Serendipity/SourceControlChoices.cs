using System.IO;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>Everything that decides whether source control is on for a project.</summary>
/// <param name="Provider">The name of the system the project says (<see cref="SourceControlFile"/>), or <see cref="SourceControlChoices.OffWord"/>.</param>
/// <param name="CheckpointOnSaveAll">Whether Save all makes a checkpoint, as this computer says.</param>
/// <param name="Problem">Why the project's file cannot be used, or null.</param>
/// <param name="CanTurnOn">Whether turning it on may write the project's file.</param>
/// <param name="Confirmed">The system the project says, when the person turned that one on for this project on this computer; else null.</param>
public sealed record SourceControlChoice(string Provider, bool CheckpointOnSaveAll, string? Problem = null, bool CanTurnOn = true, string? Confirmed = null);

/// <summary>
/// The choices about source control of this computer: a checkpoint on Save all, the system of new projects, and which system was turned on here. They are system-user
/// settings (<see cref="SystemUserSettings"/>, docs/system-user-settings.md), and no project may choose them. Whether it is on is in the project (<see cref="SourceControlFile"/>).
/// </summary>
/// <param name="home">The AMPLE folder of the user (<see cref="AmpleHome.DefaultPath"/>).</param>
public sealed class SourceControlChoices(string home)
{
    /// <summary>The value for a project where it is off.</summary>
    public const string OffWord = SystemUserSettings.Off;

    /// <summary>Reads what the project says and what this computer says about it; writes nothing.</summary>
    /// <param name="project">The project folder.</param>
    /// <returns>The choice. When the file of this computer cannot be read, nothing is done by itself and nothing counts as confirmed.</returns>
    public SourceControlChoice Read(string project)
    {
        SourceControlFileState state = SourceControlFile.Read(project);
        bool saveAll = SystemUserSettings.CanRead(home) && SystemUserSettings.Resolve(home, SystemUserSettings.CheckpointOnSaveAll, project).IsOn;
        // only what was said for this project: a default for all projects confirms nothing
        bool confirmed = state.Provider != OffWord && SystemUserSettings.ChoiceFor(home, Confirmed(state.Provider), project) == state.Provider;
        return new SourceControlChoice(state.Provider, saveAll, state.Problem, state.CanReplace, confirmed ? state.Provider : null);
    }

    /// <summary>
    /// Keeps the choice for a project: first what this computer keeps, last the file of the project, so a step that fails leaves source control as it was.
    /// </summary>
    /// <param name="project">The project folder.</param>
    /// <param name="provider">The name of the system, or <see cref="OffWord"/>.</param>
    /// <param name="checkpointOnSaveAll">Whether Save all makes a checkpoint; null leaves it as it was.</param>
    /// <exception cref="IOException">A file cannot be read or written; source control is as it was.</exception>
    public void Write(string project, string provider, bool? checkpointOnSaveAll)
    {
        ArgumentException.ThrowIfNullOrEmpty(provider);
        if (checkpointOnSaveAll is { } save) WriteSaveAll(project, save);
        if (provider != OffWord) SystemUserSettings.SetForProject(home, Confirmed(provider), project, provider);
        SourceControlFile.Write(project, provider);
    }

    /// <summary>Keeps whether Save all makes a checkpoint in a project, on this computer; the project itself is not touched.</summary>
    /// <param name="project">The project folder.</param>
    /// <param name="on">Whether it does.</param>
    /// <exception cref="IOException">The file cannot be read or written; it stays as it was.</exception>
    public void WriteSaveAll(string project, bool on) =>
        SystemUserSettings.SetForProject(home, SystemUserSettings.CheckpointOnSaveAll, project, on ? SystemUserSettings.On : SystemUserSettings.Off);

    /// <summary>Reads which system a new project starts with.</summary>
    /// <param name="systems">The systems there are.</param>
    /// <returns>The system, or null for none (also when the file cannot be read, or names a system that is not there).</returns>
    public ISourceControlProvider? ForNewProjects(SourceControlProviders systems)
    {
        ArgumentNullException.ThrowIfNull(systems);
        return systems.Find(SystemUserSettings.Resolve(home, NewProjects([.. systems.All.Select(p => p.Id)])).Value);
    }

    /// <summary>Keeps which system a new project starts with.</summary>
    /// <param name="provider">The name of the system, or <see cref="OffWord"/>.</param>
    /// <exception cref="IOException">The file cannot be read or written; it stays as it was.</exception>
    public void WriteForNewProjects(string provider)
    {
        ArgumentException.ThrowIfNullOrEmpty(provider);
        SystemUserSettings.SetDefault(home, NewProjects([provider]), provider);
    }

    // the values of these two are the names of the systems, so the setting is made for the names that are asked about
    private static SystemUserSetting Confirmed(string system) => new("sourceControl.confirmed", OffWord, [OffWord, system], ProjectMayChoose: false);

    private static SystemUserSetting NewProjects(IReadOnlyList<string> systems) => new("sourceControl.newProjects", OffWord, [OffWord, .. systems], ProjectMayChoose: false);
}
