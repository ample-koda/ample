using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Audio.Streaming;
using Ample.Serendipity.Startup;

namespace Ample.Serendipity;

/// <summary>The native Studio (experiment).</summary>
public partial class App : Application
{
    /// <summary>
    /// The longest a tooltip shows, in milliseconds: a day. WPF's own default is int.MaxValue. It keeps a timer of that length for every tooltip and compares timers by
    /// subtracting two ints, so next to a timer that is a moment late the difference wraps: WPF then waits 24 days, and no timer of the Studio ticks until another starts.
    /// </summary>
    internal const int TooltipShows = 24 * 60 * 60 * 1000;

    static App()
    {
        ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(TooltipShows));
        ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkContentElement), new FrameworkPropertyMetadata(TooltipShows));
    }

    /// <inheritdoc/>
    protected override void OnStartup(StartupEventArgs e)
    {
        StartupTrace.Mark("OnStartup");   // AMPLE_STUDIO_TRACE_STARTUP=<file>: the marks and phases of the start (StartupTrace.cs)
        AppIdentity.Apply();   // the taskbar, pins and jump lists group by this ID, not by the path of the exe (the shortcut of the installer carries the same)
        // the folder of the Studio's own files was called studio-app, then stairway, before the Studio was Serendipity: it is taken over once, before anything reads a setting (a test file of its own: not touched)
        // (if it cannot be taken over now, the earlier folder is used for this run and the next start tries again; no dialog here: --mcp, --selftest and --shot must never wait for a person)
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS") is not { Length: > 0 })
        {
            MigrationReport folder;
            using (StartupTrace.Phase("settings folder")) folder = StudioFolder.Start(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (folder.Notice is { } folderNotice)
            {
                try
                {
                    Directory.CreateDirectory(folder.Folder);
                    File.AppendAllText(Path.Combine(folder.Folder, "errors.log"), DateTime.Now.ToString("s") + " " + folderNotice + Environment.NewLine + Environment.NewLine);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // the note is also shown in the window; a folder that cannot be written has other problems
                }
            }
        }

        BeginStart(e.Args);   // the window of the start, before the work that takes long
        using (StartupTrace.Phase("plugins")) InstallPlugins();
        stage?.Done(StartStep.Plugins);

        // an error that nothing caught is written to a log next to the settings and shown in a short message, never lost (plan section 26)
        ErrorNotice notice = new();
        DispatcherUnhandledException += (_, ex) =>
        {
            string folder = Path.GetDirectoryName(StudioSettings.DefaultPath)!;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "errors.log"), DateTime.Now.ToString("s") + " " + ex.Exception + Environment.NewLine + Environment.NewLine);
            ex.Handled = true;
            stage?.Finish();   // never behind the window of the start
            if (e.Args.Length >= 1 && e.Args[0] == "--shot") { Shutdown(3); return; }
            // the one allowed Windows message box: when the theme or the main window is what broke, a themed box could fail too
            // without a window that is seen it belongs to no window, so that it has a taskbar button (it would take the hidden main window for its owner)
            MessageBoxOptions alone = MainWindow is { } main && StartQuestions.IsSeen(main) ? MessageBoxOptions.None : MessageBoxOptions.DefaultDesktopOnly;
            string what = Product.Title + ": something went wrong (it is in errors.log)";
            // security-ok: crash fallback, the one Windows message box
            notice.Show(ex.Exception.Message, words => MessageBox.Show(words, what, MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.OK, alone));   // security-ok: as above
        };
        // a fault on a worker of live play: what failed is silent or stays as it was, and the status line says it
        LiveFault.Told = (what, fault) =>
        {
            Log(what + ": " + fault);
            Dispatcher.BeginInvoke(() =>
            {
                // the window stops the playback for this one, and says so with the fault
                if (what == Playback.AudioMix.SongIsSilent && MainWindow is Serendipity.MainWindow { TransportLoaded: true }) return;
                FuseChainHost.Shared?.Say(what + ": " + fault.Message);
            });
        };
        // a task nobody awaits that fails is written to the same log once it is collected (a Pulse start threw unseen for days, 2026-12-13); no message: it is late
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            try
            {
                string folder = Path.GetDirectoryName(StudioSettings.DefaultPath)!;
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "errors.log"), DateTime.Now.ToString("s") + " unobserved task: " + ex.Exception + Environment.NewLine + Environment.NewLine);
            }
#pragma warning disable CA1031 // the finalizer thread: whatever the log write throws must not end the Studio
            catch (Exception)
            {
                // the log cannot be written: nothing more to do here
            }
#pragma warning restore CA1031

            ex.SetObserved();
        };
        // --selftest <project folder> <out.wav>: opens (or makes) the project, builds its song and writes the master, without a window (for a check by a script)
        if (e.Args.Length == 3 && e.Args[0] == "--selftest")
        {
            // the work runs on the thread pool: waiting for it here on the UI thread would deadlock its awaits
            int code = Task.Run(() => SelfTestAsync(e.Args[1], e.Args[2])).GetAwaiter().GetResult();
            Shutdown(code);
            return;
        }

        // --mcp <copy of a project>: the AMPLE tools of the assistant for Codex (an MCP server over standard input and output), without a window
        if (e.Args.Length is 2 or 3 && e.Args[0] == "--mcp")
        {
            AssistantTools tools = new(e.Args[1], StudioSession.FindAmpleRoot(), e.Args.Length == 3 ? e.Args[2] : null);
            Shutdown(Task.Run(() => tools.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), CancellationToken.None)).GetAwaiter().GetResult());
            return;
        }

        if (e.Args.Length == 2 && e.Args[0] == "--bench-song")
        {
            Bench.WriteBigSong(e.Args[1]);
            Shutdown(0);
            return;
        }

        // --bench-ui <scratch project folder> <report.txt>: times drawing the roll and the board on the UI thread (a measurement, no window shown)
        if (e.Args.Length == 3 && e.Args[0] == "--bench-ui")
        {
            _ = Dispatcher.InvokeAsync(async () => Shutdown(await Bench.RunUiAsync(e.Args[1], e.Args[2])));
            return;
        }

        // --bench-long <report.txt>: opens a long compressed take and times it, without a window
        if (e.Args.Length == 2 && e.Args[0] == "--bench-long")
        {
            Shutdown(Task.Run(() => Bench.RunLong(e.Args[1])).GetAwaiter().GetResult());
            return;
        }

        // --bench-gpu <scratch project folder> <report.txt>: redraws the roll and the board for a few seconds in a window and counts the frames
        if (e.Args.Length == 3 && e.Args[0] == "--bench-gpu")
        {
            _ = Dispatcher.InvokeAsync(async () => Shutdown(await Bench.RunGpuAsync(e.Args[1], e.Args[2])));
            return;
        }

        // --bench <scratch project folder> <report.txt>: times what the UI thread does on a big song (the performance goal), without a window
        if (e.Args.Length == 3 && e.Args[0] == "--bench")
        {
            Shutdown(Task.Run(() => Bench.RunAsync(e.Args[1], e.Args[2])).GetAwaiter().GetResult());
            return;
        }

        base.OnStartup(e);
        // before any window or view: they read the colours once; a picture run (--shot) may name the theme with AMPLE_STUDIO_SHOT_THEME=dark, neon or metal
        string? shotTheme = ShotWindows.IsShot(e.Args) ? Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_THEME") : null;
        using (StartupTrace.Phase("theme (settings read + theme apply)"))
        {
            StudioTheme.Apply(
                Resources,
                shotTheme ?? UiTestLayout.Theme ?? (startSettings ?? StudioSettings.Load(StudioSettings.DefaultPath)).Appearance.Theme);
        }

        stage?.Done(StartStep.Theme);
        StartupTrace.WatchDispatcher(Dispatcher);
        MainWindow window;
        using (StartupTrace.Phase("MainWindow constructor")) window = new(stage) { StartFile = StudioStart.Of(e.Args) };
        stage?.Hide(window);
        UiTestLayout.StartIfRequested(this);
        // --shot <png> [project folder]: draws the window into a picture once the board is shown, and ends (to look at a change without a person)
        if (e.Args.Length >= 2 && e.Args[0] == "--shot") window.ShotWhenReady(e.Args[1], e.Args.Length >= 3 ? e.Args[2] : null, e.Args.Length >= 4 ? e.Args[3] : null);
        // every picture run: its window lies beside the screens and never takes the focus (it took the focus from the owner's work; a click of a person ended a run)
        if (ShotWindows.IsShot(e.Args))
        {
            // the owner may watch a demo (AMPLE_STUDIO_DEMO_VISIBLE=1): its windows stay where they are put, they are still never activated
            shotRules = ShotWindows.Start(e.Args[1], aside: Environment.GetEnvironmentVariable("AMPLE_STUDIO_DEMO_VISIBLE") != "1");
            ShotWindows.OffScreen(window);
            shotQuiet = ShotWindows.HoldActivation();   // also the dialogs and editors a picture opens: no window of this thread is activated
        }
        else
        {
            // a question before the window is there has a taskbar button of its own
            startQuestions = StartQuestions.Watch(() => StartQuestions.IsSeen(window) && stage is not { HidesMain: true });
        }

        using (StartupTrace.Phase("Show()")) window.Show();
        StartupTrace.Mark("window shown (Show returned)");
        UiTestLayout.HoldAfterShowIfRequested(this);
    }

    // shows the window of the start on its own thread, when this run has one and the person wants it
    private void BeginStart(string[] args)
    {
        SplashPlace place = StartRun.Of(args, Environment.GetEnvironmentVariable);
        if (place == SplashPlace.None) return;
        using (StartupTrace.Phase("settings (before the splash)")) startSettings = StudioSettings.Load(StudioSettings.DefaultPath);
        UserFolderText.Use(startSettings.UserFolder);   // before the first window: the start window lists folders
        if (!startSettings.Start.Splash) return;
        bool still = !SystemParameters.ClientAreaAnimation;
        StartLook look = StartLooks.Next(startSettings.Start.LastLook, Random.Shared.NextDouble());
        startSettings.Layout.Normalize(
            SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        StartOptions options = new(
            ContrastPalette.IsOn ? StartColours.OfWindows() : StartColours.Of(startSettings.Appearance.Theme),
            look,
            StartLooks.NextLoad(look, startSettings.Start.LastLoads, Random.Shared.NextDouble(), still),
            still,
            Aside: place == SplashPlace.Aside,
            StartScreen.Of(startSettings.Layout));
        stage = new StartStage(
            options,
            fault => Log("the window of the start: " + fault),
            () =>
            {
                StartupTrace.Mark("splash first frame");
                splashAt = StartupTrace.Now;
            },
            folder => ToMain(w => w.ForgetProject(folder)),
            on => ToMain(w => w.KeepReopen(on)));
        stage.Done(StartStep.Settings);
        stage.Finished += () => ShotWindows.Trace(
            FormattableString.Invariant($"main seen; the splash had its first frame {splashAt:0} ms after the process started"));
    }

    private void ToMain(Action<MainWindow> act) => Dispatcher.BeginInvoke(() =>
    {
        if (MainWindow is MainWindow window) act(window);
    });

    private static void Log(string what)
    {
        try
        {
            string folder = Path.GetDirectoryName(StudioSettings.DefaultPath)!;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "errors.log"), DateTime.Now.ToString("s") + " " + what + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the log cannot be written: nothing more to do here
        }
    }

    private StartStage? stage;   // the window of the start; null in every run without one
    private double splashAt;
    private StudioSettings? startSettings;
    private IDisposable? shotQuiet;   // held for the whole picture run
    private IDisposable? shotRules;   // the same
    private IDisposable? startQuestions;   // held as long as the Studio runs

    private static async Task<int> SelfTestAsync(string folder, string wavPath)
    {
        {
            int code = 1;
            try
            {
                using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
                BuildOutcome outcome = await session.BuildAsync(session.FirstSong, File.ReadAllText(session.FirstSong));
                // the components the Toolbox would offer for the first song, one line each (a check of the catalogue without a window)
                System.Diagnostics.Stopwatch catalogClock = System.Diagnostics.Stopwatch.StartNew();
                IEnumerable<string> catalog = session.ComponentCatalog(File.ReadAllText(session.FirstSong))
                    .Select(c => $"component {c.Source}: {c.Name} ({c.Title}){(c.ImportPath is null ? string.Empty : " import " + c.ImportPath)}");
                // the level envelope of every mixer lane (what the strip meters will show while the song plays)
                IEnumerable<string> lanes = session.LaneEnvelopes(outcome.Lanes ?? [], CancellationToken.None)
                    .Select(l => $"lane {l.Key.Mixer}/{l.Key.Index + 1}: {l.Value.Length} steps, peak {(l.Value.Length == 0 ? 0 : l.Value.Max()):0.000}");
                using Stream? audio = outcome.Audio;
                string[] catalogLines = [.. catalog];
                string timing = $"catalog: {catalogLines.Length} entries, first read {catalogClock.ElapsedMilliseconds} ms";
                catalogClock.Restart();
                _ = session.ComponentCatalog(File.ReadAllText(session.FirstSong));
                timing += $", again {catalogClock.ElapsedMilliseconds} ms";
                File.WriteAllText(wavPath + ".txt", outcome.Message + Environment.NewLine + string.Join(Environment.NewLine, catalogLines.Concat(lanes).Append(timing)));
                if (audio is not null)
                {
                    await using FileStream wav = File.Create(wavPath);
                    await audio.CopyToAsync(wav);
                    code = 0;
                }
            }
            catch (Exception ex)
            {
                File.WriteAllText(wavPath + ".txt", ex.ToString());
            }

            return code;
        }
    }

    // the plugins this Studio runs; a build without plugins has none
    static partial void InstallPlugins();
}
