using System.IO;
using System.Windows;
using System.Windows.Threading;
using Ample.Serendipity.Startup;

namespace Ample.Serendipity;

/// <summary>
/// The first project: the last one, a chosen one, or that of a file. With a splash (<see cref="StartStage"/>) it is chosen and loaded in that window while this one stays behind its
/// curtain; without one the chooser stands over this window.
/// </summary>
public partial class MainWindow
{
    /// <summary>The hook of a UI test about the chooser: a run with a project of its own then behaves as that of a person.</summary>
    internal const string ChooserHook = "AMPLE_STUDIO_CHOOSER";

    private readonly StartStage? stage;

    /// <summary>What a load tells about itself, and what came of it.</summary>
    /// <param name="stage">The window that shows it; null once that is gone.</param>
    internal sealed class ProjectLoad(StartStage? stage)
    {
        /// <summary>Gets or sets why the project did not open; null when it did.</summary>
        internal string? Failure { get; set; }

        /// <summary>Gets or sets a value indicating whether the person stopped it.</summary>
        internal bool Cancelled { get; set; }

        /// <summary>A step runs now.</summary>
        /// <param name="step">The step.</param>
        /// <param name="n">Which one of how many, or 0.</param>
        /// <param name="of">How many, or 0.</param>
        internal void Reach(LoadStep step, int n = 0, int of = 0) => stage?.LoadReaches(step, n, of);

        /// <summary>What Cancel does, or null.</summary>
        /// <param name="stop">Ends the load.</param>
        internal void CancelWith(Action? stop) => stage?.CancelWith(stop);
    }

    // the whole start of a window that was just loaded
    private async Task StartAsync()
    {
        try
        {
            if (stage is not null && !PictureRun) KeepLook(stage.Options.Look);
            AskFirstStart();   // before the first project: its first song is that of the workflow (MainWindow.Workflow.cs)
            if (!await OpenFirstProjectAsync()) return;
            if (StartFile is { } named) await OpenStartFileAsync(named);
            if (ActiveSong is not { IsChecking: true }) WarmUpAfter(TimeSpan.Zero);   // with a song, its first check starts the warm-up (SongChecked)
            if (stage is { IsOver: false })
            {
                await FirstSongSeenAsync(stage);
                await stage.LoadEndsAsync();
            }
        }
        finally
        {
            stage?.Finish();
        }

        if (stage is { LoadWasShown: true } && !PictureRun)
        {
            settings.Start.NoteLoad(stage.Options.LoadLook);
            _ = settings.Save(StudioSettings.DefaultPath);
        }
    }

    // said when this window is seen: a notice behind the curtain would be gone before that
    private void SayAtStart()
    {
        if (settings.Problem is { } problem) Say(problem, ToastKind.Warning);
        // where the settings folder of the earlier Studio stands (taken over, kept, or not possible now): said once, never in a picture run
        if (!PictureRun && StudioFolder.Notice is { } folderNotice) Say(folderNotice, StudioFolder.Result == FolderMigration.Failed ? ToastKind.Error : ToastKind.Info);
    }

    private void KeepLook(StartLook look)
    {
        settings.Start.LastLook = StartLooks.Name(look);
        if (!settings.FirstStart) _ = settings.Save(StudioSettings.DefaultPath);   // a first start saves after its question
    }

    private OpeningFacts FactsOfStart() => new(
        shotProject ?? StartFile?.Project,
        StartFile is not null,
        RemembersTabs && (Environment.GetEnvironmentVariable("AMPLE_STUDIO_PROJECT") is not { Length: > 0 }
            || settings.Documents.ReopenLast || Environment.GetEnvironmentVariable(ChooserHook) == "1"),
        settings.Documents.ReopenLast,
        settings.Documents.LastProject.Length > 0 ? settings.Documents.LastProject : settings.RecentProjects.FirstOrDefault() ?? string.Empty,
        DefaultProject());

    // opens projects until one is open; false: this window closes
    private async Task<bool> OpenFirstProjectAsync()
    {
        OpeningFacts facts = FactsOfStart();
        // on the pool: a network folder that does not answer must not hold the window
        string? folder = (await Task.Run(() => OpeningPlan.Of(facts, Directory.Exists))).Folder;
        while (!windowClosed)
        {
            bool made = folder is not null && string.Equals(folder, facts.FirstSong, StringComparison.OrdinalIgnoreCase);
            if (folder is null)
            {
                if (await ChooseProjectAsync() is not { } choice) continue;   // the window with the list is gone: asked again over this one
                if (choice.Kind == ChoiceKind.None)
                {
                    Close();
                    return false;
                }

                made = choice.Kind != ChoiceKind.Open;
                folder = choice.Folder;
            }

            string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            StartStage? shown = stage is { IsOver: false } ? stage : null;
            ProjectLoad load = new(shown);
            shown?.LoadStarts(name);
            bool there = made || shotProject is not null || await Task.Run(() => Directory.Exists(folder));
            if (there) await OpenProjectAsync(folder, atStart: shotProject is null, load);
            else load.Failure = "The folder is not there any more.";   // opening it would make a new, empty project
            if (load.Cancelled)
            {
                folder = null;
                continue;
            }

            if (load.Failure is not { } why) return !windowClosed;
            if (shotPath is not null)
            {
                Close();
                return false;
            }

            AfterFailure next = shown is null ? AfterFailure.Gone : await shown.FailAsync(why, folder);
            if (next == AfterFailure.Gone)
            {
                Say("Could not open the project: " + why, ToastKind.Error);
                return !windowClosed;
            }

            if (next == AfterFailure.Another) folder = null;
        }

        return false;
    }

    // asks which project; null: the window that asked is gone. A new project is named here, so the answer always has a folder
    private async Task<ProjectChoice?> ChooseProjectAsync()
    {
        while (true)
        {
            ChooserModel model = ChooserModel.From(settings, DateTime.Now);
            ProjectChoice choice;
            if (stage is { IsOver: false })
            {
                if (await stage.ChooseAsync(model, Directory.Exists) is not { } answer)
                {
                    stage.Finish();
                    return null;
                }

                choice = answer;
            }
            else
            {
                choice = AskChooser(model);
            }

            if (choice.Kind == ChoiceKind.FirstSong) return choice with { Folder = DefaultProject() };
            if (choice.Kind != ChoiceKind.New) return choice;
            string? why = null;
            string? target = stage is { IsOver: false } ? stage.Ask(() => NameNewProject(null, out why)) : NameNewProject(this, out why);
            if (target is not null) return choice with { Folder = target };
            if (why is null) continue;
            stage?.Finish();   // a message belongs to this window
            StudioMessage.Ask(this, "New project", why, ["OK"], StudioMessageKind.Error);
        }
    }

    private ProjectChoice AskChooser(ChooserModel model)
    {
        ChooserWindow window = new(StudioTheme.HighContrast ? StartColours.OfWindows() : StartColours.Of(StudioTheme.Current), model) { Owner = this };
        window.View.Removed += ForgetProject;
        window.View.ReopenChanged += KeepReopen;
        // at the start the splash had the front and is gone: the list must not open behind another program (File > Project chooser needs none of it)
        if (stage is not null && !PictureRun) window.ContentRendered += (_, _) => StartQuestions.BringToFront(window);
        window.ShowDialog();
        return window.Choice;
    }

    /// <summary>Takes a project off the recent list; its folder is not touched.</summary>
    /// <param name="folder">The folder.</param>
    internal void ForgetProject(string folder)
    {
        settings.RemoveRecent(folder);
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>Keeps whether the last project always opens.</summary>
    /// <param name="on">The checkbox.</param>
    internal void KeepReopen(bool on)
    {
        settings.Documents.ReopenLast = on;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    // File > Project chooser
    private async void ProjectChooserClick(object sender, RoutedEventArgs e)
    {
        ProjectChoice choice = AskChooser(ChooserModel.From(settings, DateTime.Now));
        switch (choice.Kind)
        {
            case ChoiceKind.New:
                NewProjectClick(sender, e);
                break;
            case ChoiceKind.FirstSong:
                await OpenProjectAsync(DefaultProject());
                break;
            case ChoiceKind.Open when await Task.Run(() => Directory.Exists(choice.Folder)):
                await OpenProjectAsync(choice.Folder);
                break;
            case ChoiceKind.Open:
                Say("The folder is not there any more: " + choice.Folder, ToastKind.Error);
                break;
        }
    }

    // the song that is shown is checked and its views are drawn
    private async Task FirstSongSeenAsync(StartStage shown)
    {
        if (ActiveSong is { IsChecking: true } song)
        {
            shown.LoadReaches(LoadStep.Check);
            TaskCompletionSource ended = new();
            void Ended()
            {
                if (!song.IsChecking) ended.TrySetResult();
            }

            song.CheckEnded += Ended;
            try
            {
                Ended();
                await ended.Task;
            }
            finally
            {
                song.CheckEnded -= Ended;
            }
        }

        shown.LoadReaches(LoadStep.Board);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);   // after the layout and the drawing that the check asked for
    }
}
