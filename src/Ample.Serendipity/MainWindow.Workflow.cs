using System.IO;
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
        BlockWaves.Changed += WaveStyleChanged;
        Closed += (_, _) =>
        {
            StudioBehaviour.Changed -= WorkflowChanged;
            BlockWaves.Changed -= WaveStyleChanged;
        };
        AttachMigrationDrop();   // MainWindow.Migration.cs
    }

    // the preference of the project that opened; it holds until another project opens
    private static void UseProjectWorkflow(string projectRoot)
    {
        Ample.Storage.Projects.ProjectSettings? project = Ample.Engine.Modules.ModuleService.ProjectSettingsAt(projectRoot);
        StudioBehaviour.SetProject(project?.Workflow);
        ManyLines.Use(project?.ManyLines, project?.ManyLinesFrom);
        BlockWaves.Use(project?.BlockWaves);
    }

    // View > Waveform style: a setting of the project
    private void FillWaveStyles()
    {
        WaveStyleItem.Items.Clear();
        foreach ((string value, string label) in BlockWaves.Choices)
        {
            System.Windows.Controls.MenuItem item = new() { Header = label, IsCheckable = true, IsChecked = value == BlockWaves.Choice, IsEnabled = session is { Upstream: null } };
            item.Click += (_, _) => _ = ChooseWaveStyleAsync(value);
            WaveStyleItem.Items.Add(item);
        }
    }

    private async Task ChooseWaveStyleAsync(string value)
    {
        if (session is not { } current || value == BlockWaves.Choice) return;
        try
        {
            Ample.Storage.Projects.ProjectSettings was = Ample.Engine.Modules.ModuleService.ProjectSettingsAt(current.ProjectRoot) ?? Ample.Storage.Projects.ProjectSettings.Default;
            await current.SaveProjectSettingsAsync(was with { BlockWaves = value }, was);
            if (ReferenceEquals(session, current)) BlockWaves.Use(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            Say("The waveform style is not saved: " + ex.Message, ToastKind.Error);
        }
    }

    private void WaveStyleChanged()
    {
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.RedrawBoard();
    }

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
        SyncOptionsMenu();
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
        string? chosen = stage is { IsOver: false } ? stage.Ask(() => FirstStartWindow.Ask(null)) : FirstStartWindow.Ask(this);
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
        SyncOptionsMenu();
        Status.Text = StudioBehaviour.Current == Workflow.Known(id)
            ? WorkflowTexts.Title(id) + " is on. You can change each part in Settings, Workflow."
            : WorkflowTexts.Title(id) + " is on for your other projects. This project uses " + WorkflowTexts.Title(StudioBehaviour.Current) + ".";
    }
}
