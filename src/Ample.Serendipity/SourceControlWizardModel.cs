using System.Globalization;
using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>The preferences of source control: the same ones in the wizard and in the project settings.</summary>
/// <param name="CheckpointOnSaveAll">Whether Save all makes a checkpoint.</param>
/// <param name="BackupFolder">The backup folder of this project, or null for none.</param>
/// <param name="NewProjects">Whether new projects start with source control on.</param>
public sealed record SourceControlPreferences(bool CheckpointOnSaveAll, string? BackupFolder, bool NewProjects);

/// <summary>What the person chose in the wizard.</summary>
/// <param name="Provider">The system.</param>
/// <param name="FirstCheckpoint">The name of the first revision, when the project has none.</param>
/// <param name="CheckpointOnSaveAll">Whether Save all makes a checkpoint.</param>
/// <param name="BackupFolder">The backup folder, or null to leave it as it is.</param>
/// <param name="NewProjects">Whether new projects start with this system; null leaves that as it is.</param>
public sealed record SourceControlSetup(ISourceControlProvider Provider, string FirstCheckpoint, bool CheckpointOnSaveAll, string? BackupFolder, bool? NewProjects)
{
    /// <summary>The name the first revision gets when the person types no other.</summary>
    public const string FirstName = "Start";
}

/// <summary>The steps of the wizard.</summary>
public enum SourceControlStep
{
    /// <summary>What it is, and which system.</summary>
    System,

    /// <summary>What is kept of this project.</summary>
    Project,

    /// <summary>The preferences.</summary>
    Preferences,

    /// <summary>What will happen, and the button that does it.</summary>
    Summary,
}

/// <summary>
/// The wizard that turns source control on, without its window: the steps, what is wrong with an answer, and the one act at the end. Nothing changes before
/// <see cref="TurnOnAsync"/>. It is used from one thread.
/// </summary>
/// <param name="systems">The systems to choose from.</param>
/// <param name="preferences">The preferences it starts with.</param>
/// <param name="root">The project folder.</param>
public sealed class SourceControlWizardModel(IReadOnlyList<ISourceControlProvider> systems, SourceControlPreferences preferences, string root)
{
    private readonly bool newProjectsBefore = preferences.NewProjects;
    private CancellationTokenSource? running;
    private ISourceControlProvider provider = systems[0];

    /// <summary>Gets what says why a system cannot be used here, or null.</summary>
    public required Func<ISourceControlProvider, string?> Unavailable { get; init; }

    /// <summary>Gets what works out what turning on would do.</summary>
    public required Func<ISourceControlProvider, CancellationToken, Task<SourceControlPlan>> Plan { get; init; }

    /// <summary>Gets what turns it on.</summary>
    public required Func<SourceControlSetup, Action<string>?, CancellationToken, Task> TurnOn { get; init; }

    /// <summary>Raised when something shown changed.</summary>
    public event Action? Changed;

    /// <summary>Gets the project folder.</summary>
    public string Root { get; } = root;

    /// <summary>Gets the systems to choose from.</summary>
    public IReadOnlyList<ISourceControlProvider> Systems { get; } = systems;

    /// <summary>Gets the step.</summary>
    public SourceControlStep Step { get; private set; }

    /// <summary>Gets or sets the chosen system; another one means that the project is looked at again.</summary>
    public ISourceControlProvider Provider
    {
        get => provider;
        set
        {
            if (Busy || ReferenceEquals(provider, value)) return;
            (provider, Planned, Problem) = (value, null, null);
            Changed?.Invoke();
        }
    }

    /// <summary>Gets what turning on would do, once the project was looked at.</summary>
    public SourceControlPlan? Planned { get; private set; }

    /// <summary>Gets or sets the name of the first revision.</summary>
    public string FirstCheckpoint { get; set; } = SourceControlSetup.FirstName;

    /// <summary>Gets or sets the preferences.</summary>
    public SourceControlPreferences Preferences { get; set; } = preferences;

    /// <summary>Gets what is wrong, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Gets what is being done, or null.</summary>
    public string? Progress { get; private set; }

    /// <summary>Gets whether something is being done: only Cancel works then.</summary>
    public bool Busy => running is not null;

    /// <summary>Gets whether source control was turned on.</summary>
    public bool Done { get; private set; }

    /// <summary>Goes a step back.</summary>
    public void Back()
    {
        if (Busy || Step == SourceControlStep.System) return;
        (Step, Problem) = (Step - 1, null);
        Changed?.Invoke();
    }

    /// <summary>Checks the answers of this step and goes on; what is wrong is in <see cref="Problem"/>.</summary>
    /// <returns>When the next step can be shown.</returns>
    public async Task NextAsync()
    {
        if (Busy || Step == SourceControlStep.Summary) return;
        Problem = Step switch
        {
            SourceControlStep.System => Unavailable(Provider),
            SourceControlStep.Project when Planned is { HasHistory: false } => NameProblem(),
            SourceControlStep.Preferences => PreferencesProblem(Root, Preferences),
            _ => null,
        };
        if (Problem is null && Step == SourceControlStep.System && Planned is null)
        {
            await RunAsync("Looking at the project…", async stop => Planned = await Plan(Provider, stop));
        }

        if (Problem is null && (Step != SourceControlStep.System || Planned is not null)) Step++;
        Changed?.Invoke();
    }

    /// <summary>Turns source control on; only from the last step. After a failure the wizard stays open with the reason and it is still off.</summary>
    /// <returns>When it is on, or refused.</returns>
    public async Task TurnOnAsync()
    {
        if (Busy || Done || Step != SourceControlStep.Summary) return;
        SourceControlSetup setup = Setup();
        await RunAsync("Turning source control on…", async stop =>
        {
            await TurnOn(setup, Report, stop);
            Done = true;
        });
        Changed?.Invoke();
    }

    /// <summary>Stops what is being done.</summary>
    public void Cancel() => running?.Cancel();

    /// <summary>The choices as they are handed on.</summary>
    /// <returns>The choices.</returns>
    public SourceControlSetup Setup() => new(
        Provider,
        FirstCheckpoint.Trim(),
        Preferences.CheckpointOnSaveAll,
        string.IsNullOrWhiteSpace(Preferences.BackupFolder) ? null : Preferences.BackupFolder.Trim(),
        Preferences.NewProjects == newProjectsBefore ? null : Preferences.NewProjects);

    /// <summary>What there is already, or what is made first, in a sentence.</summary>
    /// <returns>The sentence.</returns>
    public string AboutHistory() => Planned switch
    {
        null => string.Empty,
        { HasHistory: true } plan => $"This project has a history already: {Count(plan.Revisions, "checkpoint")}, {(plan.Branches.Count == 1 ? "branch" : "branches")} {List(plan.Branches)}. "
            + $"It is kept and you go on from there, on the branch {plan.Branch}.",
        var plan => $"This project has no history yet. A first checkpoint is made of its {Count(plan.Files.Count, "file")}, on the branch {plan.Branch}.",
    };

    /// <summary>What the last button does, one line each.</summary>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> Summary()
    {
        SourceControlSetup setup = Setup();
        List<string> lines = ["Source control: " + setup.Provider.Name + $", for the project \"{Path.GetFileName(Path.TrimEndingDirectorySeparator(Root))}\"", AboutHistory()];
        if (Planned is { HasHistory: false }) lines.Add($"Name of the first checkpoint: {setup.FirstCheckpoint}");
        lines.Add(setup.CheckpointOnSaveAll ? "Save all makes a checkpoint." : "Save all makes no checkpoint; you make them yourself.");
        lines.Add(setup.BackupFolder is { } folder ? "Backup folder: " + folder : "No backup folder. You can choose one later in Backups.");
        lines.Add(Preferences.NewProjects ? "New projects start with source control on." : "New projects start with source control off.");
        lines.Add("On or off goes along with the project folder; the other choices stay on this computer. You can turn it off again at any time; the history is kept.");
        return lines;
    }

    /// <summary>Says what is wrong with the preferences, or null.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="wanted">The preferences.</param>
    /// <returns>The reason, or null.</returns>
    public static string? PreferencesProblem(string root, SourceControlPreferences wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        return string.IsNullOrWhiteSpace(wanted.BackupFolder) ? null : BackupRules.TargetError(root, wanted.BackupFolder.Trim());
    }

    private string? NameProblem()
    {
        string name = FirstCheckpoint.Trim();
        if (name.Length == 0) return "Give the first checkpoint a name.";
        return name.Any(char.IsControl) ? "A name is one line of text." : null;
    }

    private void Report(string text)
    {
        if (!Busy) return;   // a report that comes after the end
        Progress = text;
        Changed?.Invoke();
    }

    private async Task RunAsync(string text, Func<CancellationToken, Task> work)
    {
        using CancellationTokenSource stop = new();
        (running, Progress, Problem) = (stop, text, null);
        Changed?.Invoke();
        try
        {
            await work(stop.Token);
        }
        catch (OperationCanceledException)
        {
            Problem = "Stopped. Source control is off.";
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Problem = ex.Message;
        }
        finally
        {
            (running, Progress) = (null, null);
        }
    }

    private static string Count(int number, string what) => number.ToString(CultureInfo.InvariantCulture) + " " + what + (number == 1 ? string.Empty : "s");

    private static string List(IReadOnlyList<string> names) =>
        names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
}
