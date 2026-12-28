using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>What the window of a dangerous act says about backups.</summary>
/// <param name="Age">How old the last backup is, in words.</param>
/// <param name="Folder">The backup folder the person chose for this project, or null: then no backup can be made from the window.</param>
/// <param name="Auto">True when a backup into that folder is made before the act by itself.</param>
/// <param name="AutoElsewhere">True when the project asks for an automatic backup into a folder that was not chosen on this computer, so none is made.</param>
public sealed record DangerBackup(string Age, string? Folder, bool Auto, bool AutoElsewhere)
{
    /// <summary>The line about the automatic backup, or null.</summary>
    public string? AutoLine => Auto ? $"A backup into {Folder} is made first."
        : AutoElsewhere ? "This project asks for an automatic backup first, but its backup folder was not chosen on this computer: choose it in Project > Backups." : null;
}

/// <summary>
/// The one dialog of the dangerous acts without its window: the dry run, the backup, the typed text, the reason, and when "Do it" may be pressed. The text and
/// the reason are the person's; nothing here fills them in.
/// </summary>
/// <param name="plan">Works out the dry run (called again after a backup, and when the plan changed).</param>
/// <param name="run">Runs the act with the plan that is shown, the typed text and the reason.</param>
/// <param name="backup">Reads what is known about the backups.</param>
/// <param name="makeBackup">Makes a backup into the chosen folder and says what was made.</param>
public sealed class DangerousActModel(
    Func<CancellationToken, Task<DangerPlan>> plan,
    Func<DangerPlan, string, string, CancellationToken, Task> run,
    Func<DangerBackup> backup,
    Func<string, CancellationToken, Task<string>> makeBackup)
{
    /// <summary>Raised when something the window shows changed.</summary>
    public event Action? Changed;

    /// <summary>Gets the dry run that is shown; null until <see cref="PlanAsync"/> gave one.</summary>
    public DangerPlan? Plan { get; private set; }

    /// <summary>Gets what is known about the backups.</summary>
    public DangerBackup Backup { get; private set; } = new(string.Empty, null, false, false);

    /// <summary>Gets what the person typed to accept the act.</summary>
    public string Typed { get; private set; } = string.Empty;

    /// <summary>Gets the reason.</summary>
    public string Reason { get; private set; } = string.Empty;

    /// <summary>Gets the last thing that happened (a backup, a refusal), or an empty text.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Gets whether a backup or the act is running.</summary>
    public bool Busy { get; private set; }

    /// <summary>Gets whether the act itself is running: it cannot be stopped halfway, so the window stays until it ends.</summary>
    public bool Running { get; private set; }

    /// <summary>Gets whether the act was done.</summary>
    public bool Done { get; private set; }

    /// <summary>Gets what is still missing before the act may run, or null.</summary>
    public string? Missing => Plan is { } p ? DangerAnswer.Problem(p.Acceptance, Typed, Reason) : "The dry run is not there yet.";

    /// <summary>Gets whether "Do it" may be pressed.</summary>
    public bool CanRun => !Busy && !Done && Missing is null;

    /// <summary>Gets whether "Make a backup now" may be pressed.</summary>
    public bool CanBackUp => !Busy && !Done && Backup.Folder is not null;

    /// <summary>Works out the dry run; an act that is not possible throws, before any window opens.</summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is there.</returns>
    public async Task PlanAsync(CancellationToken cancellationToken = default)
    {
        Plan = await plan(cancellationToken).ConfigureAwait(true);
        Backup = backup();
        Changed?.Invoke();
    }

    /// <summary>Takes what the person typed.</summary>
    /// <param name="typed">The acceptance.</param>
    /// <param name="reason">The reason.</param>
    public void Answer(string typed, string reason)
    {
        Typed = typed ?? string.Empty;
        Reason = reason ?? string.Empty;
        Changed?.Invoke();
    }

    /// <summary>Makes a backup into the chosen folder, and works out the dry run again (a backup can change what an act on the backups does).</summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is made.</returns>
    public async Task BackUpAsync(CancellationToken cancellationToken = default)
    {
        if (!CanBackUp || Backup.Folder is not { } folder) return;
        await WorkAsync(
            "Making a backup…",
            async () =>
            {
                string made = await makeBackup(folder, cancellationToken).ConfigureAwait(true);
                await PlanAsync(cancellationToken).ConfigureAwait(true);
                return made;
            }).ConfigureAwait(true);
    }

    /// <summary>Runs the act. When the plan changed since it was shown nothing is done: the new plan is shown and must be accepted again.</summary>
    /// <param name="cancellationToken">Stops the wait for the project; the act itself is never cut off halfway by the window.</param>
    /// <returns>True when it was done.</returns>
    public async Task<bool> RunAsync(CancellationToken cancellationToken = default)
    {
        if (!CanRun || Plan is not { } shown) return false;
        Running = true;
        try
        {
            await WorkAsync(
                "Working…",
                async () =>
                {
                    try
                    {
                        await run(shown, Typed, Reason.Trim(), cancellationToken).ConfigureAwait(true);
                        Done = true;
                        return string.Empty;
                    }
                    catch (AmpleException ex) when (ex.DiagnosticCode == "AMP5245")
                    {
                        Typed = string.Empty;   // what was accepted is not what is shown now
                        await PlanAsync(cancellationToken).ConfigureAwait(true);
                        return ex.Message;
                    }
                }).ConfigureAwait(true);
        }
        finally
        {
            Running = false;
            Changed?.Invoke();
        }

        return Done;
    }

    private async Task WorkAsync(string doing, Func<Task<string>> work)
    {
        Busy = true;
        Status = doing;
        Changed?.Invoke();
        try
        {
            Status = await work().ConfigureAwait(true);
        }
        catch (Exception ex) when (HistoryFlows.Expected(ex) || ex is OperationCanceledException)
        {
            Status = ex is OperationCanceledException ? "Stopped. Nothing was changed." : ex.Message;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }
}
