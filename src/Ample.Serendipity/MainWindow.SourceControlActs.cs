using System.IO;
using System.Windows;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>Turning source control on and off for the open project.</summary>
public partial class MainWindow
{
    /// <summary>Opens the wizard that turns source control on for the open project.</summary>
    /// <returns>When it is done or cancelled.</returns>
    internal Task TurnOnSourceControlAsync() => TurnOnSourceControlAsync(this);

    /// <summary>Turns source control off for the open project, after a question.</summary>
    /// <returns>When it is done or cancelled.</returns>
    internal Task TurnOffSourceControlAsync() => TurnOffSourceControlAsync(this);

    /// <summary>Opens the wizard over another window.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>When it is done or cancelled.</returns>
    internal async Task TurnOnSourceControlAsync(Window owner)
    {
        if (session is not { } current)
        {
            Status.Text = "Open a project first.";
            return;
        }

        SourceControlState state = current.SourceControl;
        if (state.IsOn) return;
        if (!state.CanTurnOn)
        {
            Say(state.Reason ?? "Source control cannot be turned on for this project.", ToastKind.Error);
            return;
        }

        SourceControlWizardModel model = new(current.SourceControlSystems.All, current.ReadSourceControlPreferences(), current.ProjectRoot)
        {
            Unavailable = p => p.Unavailable(current.SourceControlProject),
            Plan = (p, stop) => p.PlanSetupAsync(current.SourceControlProject, stop),
            TurnOn = current.TurnOnSourceControlAsync,
        };
        if (await SourceControlWizard.AskAsync(owner, model) && ReferenceEquals(session, current))
        {
            Say("Source control is on for this project.");
            ShowSourceControlPanel();   // the next step is there: a message for the first checkpoint
        }
    }

    // a project that was just made here follows what the person chose for new projects; a failure leaves it off and says so
    private async Task StartSourceControlAsync(StudioSession made)
    {
        try
        {
            if (await made.StartNewProjectAsync() && ReferenceEquals(session, made)) Say("Source control is on for this new project, as you chose for new projects.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (ReferenceEquals(session, made)) Say("Source control is off for this new project: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>Asks over another window whether source control goes off, and turns it off.</summary>
    /// <param name="owner">The window the question belongs to.</param>
    /// <returns>When it is done or cancelled.</returns>
    internal Task TurnOffSourceControlAsync(Window owner)
    {
        if (session is not { SourceControl.IsOn: true } current) return Task.CompletedTask;
        if (ChoiceDialog.Ask(
            owner,
            "Turn off source control",
            "Serendipity then makes no checkpoints for this project and hides its branches and history. The history itself stays in the project: turn source control on "
            + "again and you go on from there. AMPLE Redux, undo and backups go on as always.",
            ["Turn off", "Cancel"]) != 0) return Task.CompletedTask;
        if (!ReferenceEquals(session, current)) return Task.CompletedTask;
        try
        {
            current.TurnOffSourceControl();
            Say("Source control is off for this project. Its history is kept.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say("Source control is still on: " + ex.Message, ToastKind.Error);
        }

        return Task.CompletedTask;
    }
}
