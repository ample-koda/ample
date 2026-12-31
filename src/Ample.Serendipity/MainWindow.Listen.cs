using System.IO;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// Listening while editing (J1, plan/native-studio-fuse.md 4): the listening bar of a song asks for a job (the block under the cursor, the song, bars); after a short
/// pause in typing the job is built (from the cache where nothing changed, the song is not saved) and plays in a loop on its own player; a newer build of the same
/// job comes in when the loop comes round (<see cref="TakePlayer.SwapPoint.LoopReturn"/>). One build at a time: an edit while it builds asks for one more after it.
/// </summary>
public partial class MainWindow
{
    private readonly TakePlayer listenPlayer = new("listen");
    private readonly DispatcherTimer listenMarksTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private (string Block, int FirstBar, double BarSeconds, ProjectInfo? Project, IReadOnlyList<(double From, double To)>? Heard)? listenMarking;

    // J1.1: what sounds lights up in the source while a block plays (the web's listen-highlight), mapped back through the trimmed silence
    private void ShowListenMarks()
    {
        if (listenDoc is not { } doc || listenMarking is not { } m || !listenPlayer.Playing)
        {
            listenDoc?.ShowListenMarks([]);
            if (!listenPlayer.Playing) listenMarksTimer.Stop();
            return;
        }

        double t = listenPlayer.Position.TotalSeconds;
        if (m.Heard is { } heard) t = ListenSegments.TakeTimeAt(heard, t);
        double songBar = SongPlaces.Changes(m.Project) ? SongPlaces.BarsAt(m.Project, SongPlaces.SecondsAt(m.Project, m.FirstBar) + t) : m.FirstBar + (t / m.BarSeconds);
        doc.ShowListenMarks(ListenHighlight.Marks(doc.Text, m.Block, songBar, m.FirstBar, SongPlaces.BeatsIn(m.Project, (int)songBar)));
    }
    private readonly DispatcherTimer listenPause = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private SongDocument? listenDoc;     // the song whose bar listens (one at a time)
    private SongDocument? listenWaiting; // the song that asked last, built when the pause ends
    private string? listenKey;           // the job that plays
    private Stream? listenStream;        // its take
    private bool listenBusy;
    private BuildRun? fuseRun;   // the run of the Fuse runtime log in the Build log panel (W65)
    private bool listenAgain;
    private long listenVersion;          // a stop counts on: a build that ends after it plays nothing
    private bool listenShotTaken;
    private bool listenStarting;         // listening starts: the stop of the other playback leaves it alone

    /// <summary>Wires the listening bar of a song (from <c>WireSong</c>).</summary>
    /// <param name="doc">The song.</param>
    private void WireListen(SongDocument doc)
    {
        if (FuseChainHost.Shared is null)
        {
            // the window listens to the player it made: what that one says late (the notes of a pass that ends after another player took the shared
            // place, or none) is about that player, and the shared place can be empty by then
            FuseChainHost mine = new(FuseProject, () => StopAudio(keepPosition: true));   // J2: the live chain of the window
            FuseChainHost.Shared = mine;
            mine.StatusChanged += line =>
            {
                // a player that left the shared place has nothing to say to the window any more: its late line would write over the newer one's
                if (!ReferenceEquals(FuseChainHost.Shared, mine)) return;
                Status.Text = line;
                if (!mine.SegmentMode || !mine.Playing) return;
                transportLoaded = true;   // the segment engine has no board states to start these by
                ShowPauseLabel(true);
                playTimer.Start();
            };
            FuseChainHost.Shared.SampleGate = SampleGate;
            FuseChainHost.Shared.SparePlugins = () => settings.Playback.SparePlugins;
            FuseChainHost.Shared.ExactWaitStarted += wait => _ = ShowExactWaitAsync(wait);
            // the takes Fuse builds show in the Build Log like any other build (they showed nothing)
            // the result of the second render of a plugin block ends after the build: it goes into the Build Log as a line of its own
            Ample.Plugins.Standard.ReproCheck.Logged += (_, block, line) => Dispatcher.BeginInvoke(() =>
            {
                if (ActiveSong is not { } song) return;
                BuildRun run = BeginBuildLog(song, block, "Plugin check");
                run.Note("info", line, block);
                run.Close();
            });
            FuseChainHost.OpenLog = (block, kind) => Dispatcher.Invoke(() => ActiveSong is { } song ? BeginBuildLog(song, block, kind) : null);
            FuseChainHost.Shared.RecordingFinished += RecordingFinished;
            FuseChainHost.Shared.StatesChanged += states =>
            {
                Dictionary<string, FuseKind> none = [];
                foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.ShowFuseStates(ReferenceEquals(song, FuseChainHost.Shared.Song) ? states : none);
                if (FuseChainHost.Shared.Playing) playTimer.Start();   // W13: the slider follows the Fuse playback (its start stopped the song's timer)
            };
            FuseSettings.Current = settings.Fuse;
            FuseChainHost.Shared.Logged += (level, text, block) =>
            {
                if (!settings.Fuse.WriteLog) return;
                // W65: the Fuse runtime log is a run of its own in the Build log panel
                if (level == "start" || fuseRun is null || fuseRun.Ended)
                {
                    fuseRun?.Close();
                    fuseRun = buildLog.Begin(level == "start" ? text : "Fuse", "Fuse", DateTimeOffset.Now, build: false);
                    if (level == "start") return;
                }

                fuseRun.Note(level, text, block);
            };
        }

        doc.LiveListenRequested += block => FuseChainHost.Shared.Listen(doc, block);
        doc.Closed += () =>
        {
            // only the song that plays stops the chain when it closes (Z45: a recording of it ends with the song closing)
            FuseChainHost.Shared.CancelPendingPlay(doc);
            if (FuseChainHost.Shared.Sounding && ReferenceEquals(FuseChainHost.Shared.PlayingSong, doc)) FuseChainHost.Shared.Stop(songClosed: true);
        };
        if (listenPause.Tag is null)
        {
            listenPause.Tag = this;
            listenPause.Tick += (_, _) =>
            {
                listenPause.Stop();
                // fire-and-forget-ok: ListenAsync(SongDocument) catches every failure but a cancel and shows it on the Listen status
                if (listenWaiting is { } waiting) _ = ListenAsync(waiting);
            };
        }

        doc.Listen.Changed += () =>
        {
            if (!doc.Listen.IsOn)
            {
                if (ReferenceEquals(listenDoc, doc)) StopListening();
                doc.Listen.ShowStatus(string.Empty);
                return;
            }

            AskListen(doc, TimeSpan.Zero);
        };
        doc.TextChanged += () => { if (doc.Listen.IsOn) AskListen(doc, TimeSpan.FromMilliseconds(600)); };   // after a pause in typing
        doc.CaretMoved += () => { if (doc.Listen.IsOn && doc.Listen.Target == ListenTarget.Cursor) AskListen(doc, TimeSpan.FromMilliseconds(600)); };
        doc.Closed += () => { if (ReferenceEquals(listenDoc, doc)) StopListening(); };
    }

    /// <summary>A picture of listening: AMPLE_STUDIO_SHOT_LISTEN=cursor, song or bars (with AMPLE_STUDIO_SHOT_TAB=1 for the source); silent.</summary>
    /// <returns>True when the picture waits for the listening build.</returns>
    private bool ShotListen()
    {
        // AMPLE_STUDIO_SHOT_PULSE=<seconds>: a measurement of the UI thread while the song plays in Pulse (silent), with AMPLE_STUDIO_TRACE_RENDER=<log>;
        // no input is sent to the desktop: the mode and Play are pressed in code. The totals go to the log at the end, then the picture as always.
#if STUDIO_DEMOS
        // the scripted demos are in MainWindow.Demo*.cs; a copy of the sources without them builds without these two calls
        if (!listenShotTaken && Environment.GetEnvironmentVariable("AMPLE_STUDIO_DEMO_PULSE_LIVE") is { Length: > 0 } liveFolder)
        {
            listenShotTaken = true;
            _ = RunPulseLiveDemoAsync(liveFolder);   // knobs and notes while Pulse plays (MainWindow.DemoPulse.cs)
            return true;
        }

        if (!listenShotTaken && Environment.GetEnvironmentVariable("AMPLE_STUDIO_DEMO_PERFORM") is { Length: > 0 } demoFolder)
        {
            listenShotTaken = true;
            _ = RunDemoAsync(demoFolder);   // the scripted demo of the Perform screen (MainWindow.Demo.cs); it ends the run itself
            return true;
        }
#endif

        if (!listenShotTaken && double.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PULSE"), System.Globalization.CultureInfo.InvariantCulture, out double pulseSeconds))
        {
            listenShotTaken = true;
            StudioAudioOutput.Shared.Volume = 0f;
            SetPlayMode(PlayMode.Pulse);
            // AMPLE_STUDIO_SHOT_GC=sustained: the run plays with GCSettings.LatencyMode SustainedLowLatency (to compare)
            if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_GC") == "sustained") System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            RenderTrace.ResetTotals();
            RenderTrace.Line("pulse play starts");
            _ = BuildAndPlayAsync();
            DispatcherTimer pulseEvery = new() { Interval = TimeSpan.FromSeconds(5) };   // how many takes still build, with the totals so far
            pulseEvery.Tick += (_, _) => RenderTrace.Line($"{DateTime.Now:HH:mm:ss} waiting {FuseChainHost.Shared?.PulseWaiting}; {RenderTrace.Summary()}");
            pulseEvery.Start();
            // one Go to Definition while it plays (UI-LAG): the command of the editor timed on the UI thread, at a third of the run, on the first call of a block (no key is sent)
            DispatcherTimer gotoDef = new() { Interval = TimeSpan.FromSeconds(Math.Max(5, pulseSeconds / 3)) };
            gotoDef.Tick += (_, _) =>
            {
                gotoDef.Stop();
                if (ActiveSong is not { } defSong) return;
                long clickStart = System.Diagnostics.Stopwatch.GetTimestamp();
                bool ran = defSong.RunEditorCommand("go-to-definition");
                RenderTrace.Line($"go to definition while Pulse plays: ran {ran}, {System.Diagnostics.Stopwatch.GetElapsedTime(clickStart).TotalMilliseconds:0} ms on the UI thread");
            };
            gotoDef.Start();
            DispatcherTimer pulseWait = new() { Interval = TimeSpan.FromSeconds(pulseSeconds) };
            pulseWait.Tick += (_, _) =>
            {
                pulseWait.Stop();
                RenderTrace.Line("pulse totals: " + RenderTrace.Summary() + $"; waiting {FuseChainHost.Shared?.PulseWaiting}");
                if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_PULSE_PLAYING") == "1") { TakeShot(); return; }   // the picture while it plays (TakeShot ends the run)
                long stopping = System.Diagnostics.Stopwatch.GetTimestamp();
                StopAll();
                RenderTrace.Line($"stop took {System.Diagnostics.Stopwatch.GetElapsedTime(stopping).TotalMilliseconds:0} ms on the UI thread");
                TakeShot();
            };
            pulseWait.Start();
            return true;
        }

        if (!listenShotTaken && Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_FUSE") is { Length: > 0 } fuseBlock && ActiveSong is { } fuseSong)
        {
            listenShotTaken = true;   // a picture of the live chain of a block (J2): silent, the status line says what runs live
            StudioAudioOutput.Shared.Volume = 0f;
            FuseChainHost.ListenTo(fuseSong, fuseBlock);
            DispatcherTimer fuseWait = new() { Interval = TimeSpan.FromSeconds(5) };
            fuseWait.Tick += (_, _) =>
            {
                fuseWait.Stop();
                TakeShot();
            };
            fuseWait.Start();
            return true;
        }

        if (listenShotTaken || Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_LISTEN") is not { Length: > 0 } what || ActiveSong is not { } song) return false;
        listenShotTaken = true;
        song.Listen.Target = what switch { "song" => ListenTarget.Song, "bars" => ListenTarget.Bars, _ => ListenTarget.Cursor };
        if (song.Listen.Target == ListenTarget.Bars) song.Listen.SetBars(2, 3);
        song.GoToLine(8, 3);   // the cursor in the second block of the picture song
        song.Listen.IsOn = true;
        DispatcherTimer wait = new() { Interval = TimeSpan.FromSeconds(5) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            TakeShot();
        };
        wait.Start();
        return true;
    }

    private void AskListen(SongDocument doc, TimeSpan after)
    {
        listenWaiting = doc;
        listenPause.Stop();
        listenPause.Interval = after <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : after;
        listenPause.Start();
    }

    /// <summary>Stops listening: its player, its take, and the bar of the song that listened.</summary>
    private void ListenMarksTick(object? sender, EventArgs e) => ShowListenMarks();

    private void StopListening()
    {
        listenVersion++;
        listenPlayer.Stop();
        listenPlayer.ReleaseWhenDone(listenStream);
        listenStream = null;
        listenKey = null;
        listenMarking = null;
        listenMarksTimer.Stop();
        listenDoc?.ShowListenMarks([]);
        if (listenDoc is { } was && was.Listen.IsOn)
        {
            was.Listen.IsOn = false;   // the transport or a preview took over: the bar says so
            was.Listen.ShowStatus("Stopped: something else plays.");
        }

        listenDoc = null;
    }

    private async Task ListenAsync(SongDocument doc)
    {
        if (session is not { } current || !doc.Listen.IsOn) return;
        if (listenBusy)
        {
            listenAgain = true;   // one build at a time: the newest text is built after this one
            return;
        }

        string text = doc.Text;
        AmpleDocument parsed = current.Parse(text);
        if (parsed.Diagnostics.Any(d => d.Severity == Severity.Error))
        {
            doc.Listen.ShowStatus("The song has errors: what plays is the last version that built.");
            return;
        }

        ListenJob? job = ListenModel.JobFor(parsed, current.Spec, doc.Listen.Target, doc.CaretLine, doc.Listen.FirstBar, doc.Listen.LastBar, out string? why);
        if (job is null)
        {
            doc.Listen.ShowStatus(why ?? "Nothing to hear here.");
            return;
        }

        listenBusy = true;
        long mine = listenVersion;
        bool same = ReferenceEquals(listenDoc, doc) && listenKey == job.Key && listenPlayer.Playing;
        doc.Listen.ShowStatus((same ? "Playing " + job.Label + "; building the change…" : "Building " + job.Label + "…") + (why is null ? string.Empty : "  " + why));
        BuildRun run = BeginBuildLog(doc, job.Block, "Listen");
        try
        {
            string intent = doc.Listen.Quality;
            (WaveSource? sound, string message) = await Task.Run(() => current.BuildBlockAsync(doc.Path, text, job.Block, CancellationToken.None, run, intent: intent));
            if (mine != listenVersion || !ReferenceEquals(session, current) || !doc.Listen.IsOn) return;
            if (sound is null)
            {
                doc.Listen.ShowStatus(message);
                return;
            }

            Stream stream = await Task.Run(() => current.OpenBlockSound(sound, CancellationToken.None));
            if (mine != listenVersion || !doc.Listen.IsOn)
            {
                stream.Dispose();
                return;
            }

            double tempo = parsed.Project?.Tempo ?? 120, beats = parsed.Project?.BeatsPerBar ?? 4;
            double barSeconds = 60.0 / tempo * beats;
            string skipped = string.Empty;
            IReadOnlyList<(double From, double To)>? heardParts = null;
            if (job.Key.StartsWith("block:", StringComparison.Ordinal) && doc.Listen.Silence != ListenSilence.Original)
            {
                // a block: its silence is trimmed or skipped as the setting says (the web's playSegments); the heard parts play one after the other
                ListenSilence mode = doc.Listen.Silence;
                (Stream heard, double gone) = await Task.Run(() =>
                {
                    using NAudio.Wave.WaveFileReader reader = new(stream);
                    (float[][] channels, int rate) = SeamPreview.Read(reader);
                    double seconds = channels.Length == 0 ? 0 : channels[0].Length / (double)rate;
                    var cut = ListenSegments.Play(ListenSegments.SilentWindows(channels, rate), (0, seconds), mode, barSeconds);
                    heardParts = cut.Segments;
                    return (ListenSegments.Joined(channels, rate, cut.Segments), cut.Skipped);
                });
                stream = heard;
                if (gone > 0.05) skipped = $" {gone:0.0} s of silence skipped.";
            }

            if (same)
            {
                listenPlayer.SwapTo(stream, TakePlayer.SwapPoint.LoopReturn, barSeconds);   // the newer take comes in when the loop comes round
            }
            else
            {
                listenStarting = true;
                try
                {
                    StopAudio(keepPosition: true);   // the song, a block on its own and a preview stop
                }
                finally
                {
                    listenStarting = false;
                }

                if (listenDoc is { } older && !ReferenceEquals(older, doc)) older.Listen.IsOn = false;   // one song listens at a time
                listenDoc = doc;
                listenPlayer.DeviceId = settings.Playback.OutputDeviceId;
                listenPlayer.Volume = PictureRun ? 0f : 1f;   // a picture run makes no sound; the listening volume is on the output
                listenPlayer.SetLoop(null);
                listenPlayer.Play(stream, TimeSpan.Zero);
                if (ListenModel.LoopOf(job, parsed.Project, listenPlayer.Length) is { } loop) listenPlayer.Position = loop.From;
            }

            listenPlayer.ReleaseWhenDone(listenStream);
            listenStream = stream;
            listenKey = job.Key;
            if (job.Key.StartsWith("block:", StringComparison.Ordinal))
            {
                int firstBar = parsed.Blocks.FirstOrDefault(b => b.Name == job.Block)?.Parts.Select(p => p.At).DefaultIfEmpty(1).Min() ?? 1;
                listenMarking = (job.Block, firstBar, barSeconds, parsed.Project, heardParts);
                if (!listenMarksTimer.IsEnabled)
                {
                    listenMarksTimer.Tick -= ListenMarksTick;
                    listenMarksTimer.Tick += ListenMarksTick;
                    listenMarksTimer.Start();
                }
            }
            else
            {
                listenMarking = null;
                doc.ShowListenMarks([]);
            }
            listenPlayer.SetLoop(ListenModel.LoopOf(job, parsed.Project, listenPlayer.Length));
            doc.Listen.ShowStatus("Playing " + job.Label + (same ? " (change plays next loop)" : string.Empty) + ". " + message + skipped);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)   // E4: also an AmpleException of the build; it is said, never lost
        {
            run.Fail("Listening failed: " + ex.Message);
            doc.Listen.ShowStatus("Listening failed: " + ex.Message);
        }
        finally
        {
            listenBusy = false;
            if (listenAgain)
            {
                listenAgain = false;
                AskListen(doc, TimeSpan.FromMilliseconds(50));
            }
        }
    }
}
