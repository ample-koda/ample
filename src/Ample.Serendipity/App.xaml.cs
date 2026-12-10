using System.IO;
using System.Windows;

namespace Ample.Serendipity;

/// <summary>The native Studio (experiment).</summary>
public partial class App : Application
{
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

        using (StartupTrace.Phase("plugins")) InstallPlugins();

        // an error that nothing caught is written to a log next to the settings and shown in a short message, never lost (plan section 26)
        DispatcherUnhandledException += (_, ex) =>
        {
            string folder = Path.GetDirectoryName(StudioSettings.DefaultPath)!;
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "errors.log"), DateTime.Now.ToString("s") + " " + ex.Exception + Environment.NewLine + Environment.NewLine);
            ex.Handled = true;
            if (e.Args.Length >= 1 && e.Args[0] == "--shot") { Shutdown(3); return; }
            // the one allowed Windows message box: when the theme or the main window is what broke, a themed box could fail too
            MessageBox.Show(ex.Exception.Message, Product.Title + ": something went wrong (it is in errors.log)");   // security-ok: crash fallback, the one Windows message box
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
        // before any window or view: they read the colours once; a picture run (--shot) may name the theme with AMPLE_STUDIO_SHOT_THEME=dark or neon
        string? shotTheme = e.Args.Length >= 2 && e.Args[0] == "--shot" ? Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_THEME") : null;
        using (StartupTrace.Phase("theme (settings read + theme apply)")) StudioTheme.Apply(Resources, shotTheme ?? StudioSettings.Load(StudioSettings.DefaultPath).Appearance.Theme);
        StartupTrace.WatchDispatcher(Dispatcher);
        MainWindow window;
        using (StartupTrace.Phase("MainWindow constructor")) window = new();
        UiTestLayout.StartIfRequested(this);
        // --shot <png> [project folder]: draws the window into a picture once the board is shown, and ends (to look at a change without a person)
        if (e.Args.Length >= 2 && e.Args[0] == "--shot") window.ShotWhenReady(e.Args[1], e.Args.Length >= 3 ? e.Args[2] : null, e.Args.Length >= 4 ? e.Args[3] : null);
        if (e.Args.Length >= 2 && e.Args[0] == "--shot" && (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PULSE") is { Length: > 0 }
            || Environment.GetEnvironmentVariable("AMPLE_STUDIO_DEMO_PERFORM") is { Length: > 0 }))
        {
            // the Pulse measurement runs a minute: its window lies beside the screens and never takes the focus (a click of a person ended a run)
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = SystemParameters.VirtualScreenLeft - 4000;
            window.Top = SystemParameters.VirtualScreenTop;
        }

        using (StartupTrace.Phase("Show()")) window.Show();
        StartupTrace.Mark("window shown (Show returned)");
        UiTestLayout.HoldAfterShowIfRequested(this);
    }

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
