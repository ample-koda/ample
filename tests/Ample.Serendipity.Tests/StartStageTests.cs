using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Serendipity.Startup;

namespace Ample.Serendipity.Tests;

/// <summary>The window of the start on its own thread, the curtain before the main window, and every way out. All windows stay beside the screens.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class StartStageTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static StartOptions Options(StartLook look = StartLook.Letters, LoadLook load = LoadLook.Blocks) =>
        new(StartColours.Of(StudioTheme.Dark), look, load, Still: false, Aside: true);

    private static Window MainNow() => new() { Left = -9000, Top = -9000, Width = 300, Height = 200, ShowInTaskbar = false, Title = "main of a test" };

    private static void Ended(Task work) => Assert.True(work.Wait(Limit), "a task of the start did not end");

    private static T Of<T>(Task<T> work)
    {
        Ended(work);
        return work.Result;
    }

    private static T On<T>(StartShow show, Func<StartWindow, T> read)
    {
        TaskCompletionSource<T> got = new(TaskCreationOptions.RunContinuationsAsynchronously);
        show.Post((w, _) =>
        {
            try
            {
                got.TrySetResult(read(w));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                got.TrySetException(ex);
            }
        });
        Assert.True(got.Task.Wait(Limit), "the window of the start did not answer");
        return got.Task.Result;
    }

    private static void Until(StartShow show, StartPage page)
    {
        Assert.True(SpinWait.SpinUntil(() => On(show, w => w.Page) == page, Limit), $"the start shows {On(show, w => w.Page)}, not {page}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_window_starts_and_closes_twenty_times_without_a_hang(bool atOnce)
    {
        for (int i = 0; i < 20; i++)
        {
            using ManualResetEventSlim seen = new();
            List<Exception> faults = [];
            StartShow show = StartShow.Begin(Options(), () => 0, faults.Add, seen.Set);
            if (!atOnce) Assert.True(seen.Wait(Limit), "no first frame in run " + i);
            show.Dispose();
            show.Dispose();
            Ended(show.Gone);
            show.Done(StartStep.Theme);   // a message after the end is nothing
            Assert.Empty(faults);
        }
    }

    [Fact]
    public void The_choice_of_the_person_and_the_end_of_the_window_both_answer_the_question()
    {
        ChooserModel Model() => new([new RecentRow("C:\\a\\Night Drive", "Today")], reopen: false);
        using StartShow show = StartShow.Begin(Options(), Clock());
        show.Done(StartStep.AudioAndLayout);
        Task<ProjectChoice?> choice = show.ChooseAsync(Model(), _ => true);
        Until(show, StartPage.Chooser);
        Assert.True(SpinWait.SpinUntil(() => On(show, w => Press(w, "Open")), Limit), "Open never came on");
        Assert.Equal(new ProjectChoice(ChoiceKind.Open, "C:\\a\\Night Drive"), Of(choice));

        Task<ProjectChoice?> never = show.ChooseAsync(Model(), _ => true);
        Task<AfterFailure> failed = show.FailAsync("why", "where");
        show.Dispose();
        Assert.Null(Of(never));
        Assert.Equal(AfterFailure.Gone, Of(failed));
    }

    [Fact]
    public void A_load_that_fails_says_why_and_offers_another_project()
    {
        using StartShow show = StartShow.Begin(Options(), Clock());
        show.LoadStarts("Night Drive");
        Task<AfterFailure> next = show.FailAsync("Access to the path is denied.", "C:\\a\\Night Drive");
        Until(show, StartPage.Failed);
        string[] said = On(show, w => DialogParts.All<TextBlock>(w).Select(t => t.Text).ToArray());
        Assert.Contains("Could not open Night Drive", said);
        Assert.Contains("Access to the path is denied.", said);
        Assert.Contains("Step: Project folder", said);
        Assert.True(On(show, w => Press(w, "Choose another project")));
        Assert.Equal(AfterFailure.Another, Of(next));
    }

    [Fact]
    public void Cancel_is_there_only_while_it_cancels()
    {
        int stopped = 0;
        using StartShow show = StartShow.Begin(Options(), Clock());
        show.Done(StartStep.AudioAndLayout);
        show.LoadStarts("Night Drive");
        show.CancelWith(() => Interlocked.Increment(ref stopped));
        Until(show, StartPage.Loading);
        Assert.True(On(show, w => Press(w, "Cancel")));
        Assert.Equal(1, stopped);
        show.CancelWith(null);
        show.LoadReaches(LoadStep.Tabs, 2, 3);
        Assert.False(On(show, w => Press(w, "Cancel")));
        Assert.Contains("Song tabs 2 of 3", On(show, w => DialogParts.All<TextBlock>(w).Select(t => t.Text).ToArray()));
        Assert.True(show.LoadWasShown);
        show.LoadEnds();
        Ended(show.Over);
    }

    [Fact]
    public void A_fault_in_the_window_of_the_start_ends_it_and_not_the_Studio()
    {
        List<Exception> faults = [];
        StartShow show = StartShow.Begin(Options(), () => 0, faults.Add);
        show.Post((_, _) => throw new InvalidOperationException("a fault of the test"));
        Ended(show.Gone);
        Assert.Contains(faults, f => f.Message == "a fault of the test");
    }

    // every way a start ends: the main window is seen after it
    public static TheoryData<string> Ends() => new() { "finish", "window closed", "fault", "silence", "question", "dispose from the pool" };

    [Theory]
    [MemberData(nameof(Ends))]
    public void The_main_window_is_always_shown_at_the_end(string end) => WpfThread.Run(() =>
    {
        double now = 0;
        StartWatchdog dog = new(limitMs: 1000);
        using StartStage stage = new(Options(), clock: () => Volatile.Read(ref now), watchdog: dog, lookMs: 20);
        Window main = MainNow();
        stage.Hide(main);
        int finished = 0;
        stage.Finished += () => finished++;
        main.Show();
        Assert.True(MainCurtain.Hides(main), "the main window is seen before the start is over");
        Assert.True(stage.HidesMain);
        Assert.False(main.IsActive);
        switch (end)
        {
            case "finish": stage.Finish(); break;
            case "window closed": stage.Show.Post((w, _) => w.Close()); break;
            case "fault": stage.Show.Post((_, _) => throw new InvalidOperationException("a fault of the test")); break;
            case "silence": Volatile.Write(ref now, 1000); break;
            case "dispose from the pool": Ended(Task.Run(stage.Dispose)); break;
            case "question":
                Window question = new() { Owner = main, Width = 100, Height = 80, ShowInTaskbar = false, ShowActivated = false };
                question.Dispatcher.BeginInvoke(
                    () =>
                    {
                        Assert.False(MainCurtain.Hides(main), "a question waits behind the curtain");
                        question.Close();
                    },
                    DispatcherPriority.ApplicationIdle);
                question.ShowDialog();
                break;
        }

        WpfThread.PumpUntil(() => finished == 1, 0, 20_000, "the end of the start: " + end);
        Assert.False(MainCurtain.Hides(main));
        Assert.False(stage.HidesMain);
        Assert.True(stage.IsOver);
        Ended(stage.Show.Gone);
        Assert.Equal((-9000.0, -9000.0, 300.0, 200.0), (main.Left, main.Top, main.Width, main.Height));
        main.Close();
    });

    [Fact]
    public void Nothing_ends_the_start_while_the_person_chooses() => WpfThread.Run(() =>
    {
        double now = 0;
        using StartStage stage = new(Options(), clock: () => Volatile.Read(ref now), watchdog: new StartWatchdog(1000), lookMs: 10);
        Task<ProjectChoice?> choice = stage.ChooseAsync(new ChooserModel([], false), _ => true);
        Volatile.Write(ref now, 1e7);
        using ManualResetEventSlim looked = new();
        using Timer later = new(_ => looked.Set(), null, 300, Timeout.Infinite);
        looked.Wait(Limit);
        Assert.False(stage.IsOver);
        stage.Finish();
        WpfThread.PumpUntil(() => choice.IsCompleted, 0, 20_000);
        Assert.Null(Of(choice));
    });

    [Fact]
    public void A_main_window_that_closes_during_the_start_takes_the_other_window_along() => WpfThread.Run(() =>
    {
        using StartStage stage = new(Options());
        Window main = MainNow();
        stage.Hide(main);
        main.Show();
        main.Close();
        Assert.True(stage.IsOver);
        Ended(stage.Show.Gone);
    });

    [Fact]
    public void A_start_that_is_over_before_there_is_a_main_window_leaves_that_window_alone() => WpfThread.Run(() =>
    {
        using StartStage stage = new(Options());
        stage.Finish();
        Window main = MainNow();
        main.ShowActivated = false;
        int told = 0;
        stage.Finished += () => told++;
        stage.Hide(main);
        Assert.Equal(0, told);   // a notice needs a window that is there
        main.Show();
        WpfThread.PumpUntil(() => told > 0, 0, 20_000, "the end of the start is told");
        Assert.Equal(1, told);
        Assert.False(MainCurtain.Hides(main));
        main.Close();
    });

    [Fact]
    public void A_main_window_that_fills_the_screen_stays_so_behind_the_curtain_and_after_it() => WpfThread.Run(() =>
    {
        using StartStage stage = new(Options());
        Window main = MainNow();
        main.WindowState = WindowState.Maximized;   // with ShowActivated off WPF refuses this: the curtain keeps the keyboard away in another way
        stage.Hide(main);
        main.Show();
        Assert.True(MainCurtain.Hides(main));
        Assert.False(main.IsActive);
        Assert.Equal(WindowState.Maximized, main.WindowState);
        Assert.Equal((300.0, 200.0), (main.RestoreBounds.Width, main.RestoreBounds.Height));
        main.Close();   // never uncloaked: it would fill the screen of who works here
    });

    // ---- the real main window ----

    private static StartStage Stage(StartLook look = StartLook.Letters) => new(Options(look));

    private static void Check(Func<MainWindowRig, StartStage?> start, Action<MainWindowRig> body) => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        new MainWindowRig(sourceControl: false, history: false, start).Run(body);
    });

    private static void Settings(MainWindowRig rig, Action<StudioSettings> set)
    {
        string file = Path.Combine(rig.Folder, "settings", "settings.json");
        StudioSettings settings = new();
        settings.WorkflowChoice.Asked = true;
        set(settings);
        Assert.True(settings.Save(file));
        rig.Set("AMPLE_STUDIO_REOPEN", "1");
        rig.Set(MainWindow.ChooserHook, "1");
    }

    [Fact]
    public void The_last_project_loads_behind_the_word_and_the_window_is_shown_with_its_song()
    {
        StartStage? stage = null;
        Check(
            rig =>
            {
                Settings(rig, s =>
                {
                    s.Documents.LastProject = Path.Combine(rig.Folder, "project");
                    s.Documents.LastTabs = [new OpenTabState { Path = "song.amplet", Active = true }, new OpenTabState { Path = "notes.txt" }];
                });
                return stage = Stage(StartLook.Koda);
            },
            rig =>
            {
                Assert.True(MainCurtain.Hides(rig.Window));
                stage!.Done(StartStep.Theme);
                WpfThread.PumpUntil(() => stage.IsOver, 0, 60_000, "the end of the start");
                Assert.False(MainCurtain.Hides(rig.Window));
                Assert.Equal(2, rig.Window.OpenDocuments().Count());
                Assert.False(rig.Window.OpenDocuments().OfType<SongDocument>().Single().IsChecking);
                Assert.Equal("koda", StudioSettings.Load(StudioSettings.DefaultPath).Start.LastLook);
            });
    }

    [Fact]
    public void The_project_of_the_last_time_chosen_from_the_list_has_its_tabs_again()
    {
        StartStage? stage = null;
        Check(
            rig =>
            {
                Settings(rig, s =>
                {
                    s.Documents.ReopenLast = false;
                    s.AddRecent(Path.Combine(rig.Folder, "project"));
                    s.Documents.LastProject = Path.Combine(rig.Folder, "project");
                    s.Documents.LastTabs = [new OpenTabState { Path = "song.amplet", Active = true }, new OpenTabState { Path = "notes.txt" }];
                });
                return stage = Stage();
            },
            rig =>
            {
                WpfThread.PumpUntil(() => On(stage!.Show, w => w.Page == StartPage.Chooser && Press(w, "Open")), 0, 60_000, "the list");
                WpfThread.PumpUntil(() => stage!.IsOver, 0, 60_000, "the end of the start");
                Assert.Equal(2, rig.Window.OpenDocuments().Count());
            });
    }

    [Fact]
    public void A_last_project_whose_folder_is_gone_is_offered_as_missing_and_never_made()
    {
        StartStage? stage = null;
        string gone = string.Empty;
        Check(
            rig =>
            {
                gone = Path.Combine(rig.Folder, "gone away");
                Settings(rig, s =>
                {
                    s.AddRecent(Path.Combine(rig.Folder, "project"));
                    s.AddRecent(gone);
                    s.Documents.LastProject = gone;
                });
                return stage = Stage();
            },
            rig =>
            {
                WpfThread.PumpUntil(() => On(stage!.Show, w => w.Page) == StartPage.Chooser, 0, 60_000, "the chooser");
                WpfThread.PumpUntil(() => On(stage!.Show, w => DialogParts.All<TextBlock>(w).Any(t => t.Text == "Folder not found: " + gone)), 0);
                On(stage!.Show, w =>
                {
                    Key(w, System.Windows.Input.Key.Enter);   // opens nothing
                    Key(w, System.Windows.Input.Key.Delete);
                    return 0;
                });
                WpfThread.PumpUntil(() => On(stage.Show, w => Press(w, "Open")), 0, 20_000, "Open for the project that is there");
                WpfThread.PumpUntil(() => stage.IsOver, 0, 60_000, "the end of the start");
                Assert.False(Directory.Exists(gone));
                Assert.Equal(Path.Combine(rig.Folder, "project"), rig.Session.ProjectRoot, ignoreCase: true);
            });
    }

    [Fact]
    public void A_project_that_does_not_open_says_why_in_the_same_window_and_the_list_comes_back()
    {
        StartStage? stage = null;
        Check(
            rig =>
            {
                string broken = Path.Combine(rig.Folder, "broken");
                Directory.CreateDirectory(Path.Combine(broken, "song.amplet"));   // a folder where the song has to come
                File.WriteAllText(Path.Combine(broken, ".ample"), "a file where the folder of the project has to come");
                Settings(rig, s =>
                {
                    s.AddRecent(Path.Combine(rig.Folder, "project"));
                    s.Documents.LastProject = broken;
                });
                return stage = Stage();
            },
            rig =>
            {
                WpfThread.PumpUntil(() => On(stage!.Show, w => w.Page) == StartPage.Failed, 0, 60_000, "the reason");
                Assert.True(MainCurtain.Hides(rig.Window));
                Assert.True(On(stage!.Show, w => Press(w, "Choose another project")));
                WpfThread.PumpUntil(() => On(stage.Show, w => w.Page == StartPage.Chooser && Press(w, "Open")), 0, 20_000, "the list");
                WpfThread.PumpUntil(() => stage.IsOver, 0, 60_000, "the end of the start");
                Assert.NotNull(rig.Window.OpenSession);
            });
    }

    [Fact]
    public void Esc_on_the_list_closes_the_Studio_and_keeps_the_project_of_the_last_time()
    {
        StartStage? stage = null;
        Check(
            rig =>
            {
                Settings(rig, s =>
                {
                    s.Documents.ReopenLast = false;
                    s.AddRecent(Path.Combine(rig.Folder, "project"));
                    s.Documents.LastProject = Path.Combine(rig.Folder, "project");
                });
                return stage = Stage();
            },
            rig =>
            {
                bool closed = false;
                rig.Window.Closed += (_, _) => closed = true;
                WpfThread.PumpUntil(() => On(stage!.Show, w => w.Page) == StartPage.Chooser, 0, 60_000, "the chooser");
                On(stage!.Show, w =>
                {
                    Key(w, System.Windows.Input.Key.Escape);
                    return 0;
                });
                WpfThread.PumpUntil(() => closed, 0, 20_000, "the main window closes");
                Assert.Equal(Path.Combine(rig.Folder, "project"), StudioSettings.Load(StudioSettings.DefaultPath).Documents.LastProject, ignoreCase: true);
            });
    }

    [Fact]
    public void Without_a_splash_the_chooser_stands_over_the_main_window() => Check(
        rig =>
        {
            Settings(rig, s =>
            {
                s.Start.Splash = false;
                s.Documents.ReopenLast = false;
                s.AddRecent(Path.Combine(rig.Folder, "project"));
            });
            rig.Expect("Project chooser", w => WpfThread.PumpUntil(() => Press(w, "Open"), 0, 20_000));
            return null;
        },
        rig =>
        {
            WpfThread.PumpUntil(() => rig.Window.OpenDocuments().Any(), 0, 60_000, "the chosen project");
            Assert.False(MainCurtain.Hides(rig.Window));
        });

    private static Func<double> Clock()
    {
        Stopwatch clock = Stopwatch.StartNew();
        return () => clock.Elapsed.TotalMilliseconds;
    }

    // presses a button as a person can: only when it is there and on
    private static bool Press(Window window, string content)
    {
        window.UpdateLayout();
        Button? button = DialogParts.All<Button>(window).FirstOrDefault(b => b.Content as string == content);
        if (button is not { IsVisible: true, IsEnabled: true }) return false;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        return true;
    }

    private static void Key(Window window, Key key)
    {
        UIElement at = DialogParts.All<ListBoxItem>(window).FirstOrDefault(i => i.IsSelected) ?? (UIElement)window.Content;
        at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }
}
