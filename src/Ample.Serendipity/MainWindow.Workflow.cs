using System.Windows;

namespace Ample.Serendipity;

/// <summary>
/// The workflow in the window (<see cref="StudioBehaviour"/>): it is attached before the first view is made, every change of it reaches the keys, the menus, the bar and the open
/// songs, and a project that prefers a workflow has it while it is open. Nothing here touches a song.
/// </summary>
public partial class MainWindow
{
    // before the first view: a view may ask what it does while it is made
    private void AttachWorkflow()
    {
        KeyMap.OwnKeys = () => settings.Shortcuts.Keys;
        StudioBehaviour.Attach(settings);
        StudioBehaviour.Changed += WorkflowChanged;
        Closed += (_, _) => StudioBehaviour.Changed -= WorkflowChanged;
        AttachMigrationDrop();   // MainWindow.Migration.cs
    }

    // the preference of the project that opened; it holds until another project opens
    private static void UseProjectWorkflow(string projectRoot) =>
        StudioBehaviour.SetProject(Ample.Engine.Modules.ModuleService.ProjectSettingsAt(projectRoot)?.Workflow);

    private void WorkflowChanged()
    {
        KeysChanged();
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>())
        {
            song.ApplyControls(settings.Controls);
            song.ApplyLayout();
        }

        ApplyWorkflowLayout();
        SyncViewButtons();
        SyncAmpleMenu();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);   // a view that changed a behaviour (StudioBehaviour.Set) need not save it
    }

    /// <summary>Writes the keys that hold now wherever a text names one: the menus, the tooltip of Play and the line at rest.</summary>
    private void KeysChanged()
    {
        if (!IsInitialized) return;
        ShowMenuKeys();
        transportShown = null;   // the same state is drawn again, with the other keys
        RefreshTransport();
    }

    /// <summary>
    /// The one question of the first start: only when there was no settings file. A picture run and the UI tests (a project of their own) are not asked; AMPLE_STUDIO_FIRST_START=1 is the
    /// hook of the test that is about it. "Not now" keeps AMPLE, and it is not asked again.
    /// </summary>
    private void AskFirstStart()
    {
        if (!settings.FirstStart || settings.WorkflowChoice.Asked || PictureRun) return;
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_PROJECT") is { Length: > 0 } && Environment.GetEnvironmentVariable("AMPLE_STUDIO_FIRST_START") != "1") return;
        string? chosen = FirstStartWindow.Ask(this);
        settings.WorkflowChoice.Asked = true;
        if (chosen is not null) StudioBehaviour.Choose(chosen);
        _ = settings.Save(StudioSettings.DefaultPath);
    }

    // AMPLE menu > Workflow
    private void WorkflowMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { Tag: string id }) return;
        ChooseWorkflow(id);
    }

    /// <summary>Gives the person a workflow and keeps it. The own shortcut keys stay; the song is not touched.</summary>
    /// <param name="id">The workflow.</param>
    internal void ChooseWorkflow(string id)
    {
        StudioBehaviour.Choose(id);
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        SyncAmpleMenu();
        Status.Text = StudioBehaviour.Current == Workflow.Known(id)
            ? WorkflowTexts.Title(id) + " is on. You can change each part in Settings, Workflow."
            : WorkflowTexts.Title(id) + " is on for your other projects. This project uses " + WorkflowTexts.Title(StudioBehaviour.Current) + ".";
    }
}
