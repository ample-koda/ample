using System.IO;
using System.Windows;
using System.Windows.Input;
using Ample.Core.Abstractions;
using Ample.Language;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// Debugging the build of a song (plan/native-studio-build-log.md BL6): a Debug build runs the normal build of the active song with the one debugger of the
/// language (<see cref="BuildDebugger"/>, the same as <c>ample dap</c>) as the evaluator's hook, on a thread of its own, in this process. A breakpoint in the gutter
/// of the Source editor on a line of helper code makes it wait there; the Debug panel shows the call stack and the variables of each frame, and Continue (F5),
/// Step over (F10), Step into (F11), Step out (Shift+F11) and Stop (Shift+F5) drive it. A waiting build never blocks the window or the sound: the window only
/// posts the pause to itself, and the build waits on its own thread. When the build ends with an error of helper code, the panel shows the error's stack.
/// The breakpoints are kept per file of the project in the Studio's own folder (<see cref="BreakpointBook"/>), never in the song.
/// </summary>
public partial class MainWindow
{
    private static string StopsIt() => KeyMap.Now("debug-stop") is { } keys ? " (" + keys + " stops it)" : string.Empty;

    private BreakpointBook? breakpointBook;
    private BuildDebugger? debugger;
    private DebugPanel? debugPanel;
    private LayoutAnchorable? debugItem;

    /// <summary>The breakpoints of a project that opens, for every editor of it, and how a dropped project file is written into a text.</summary>
    private void UseProjectBreakpoints(StudioSession next)
    {
        string? studioFolder = Path.GetDirectoryName(StudioSettings.DefaultPath);
        string? folder = studioFolder is { Length: > 0 } && !PictureRun ? BreakpointBook.FolderFor(studioFolder, next.ProjectRoot) : null;
        BreakpointBook book = new(folder, next.ProjectRoot);
        book.Changed += file =>
        {
            if (!ReferenceEquals(book, breakpointBook)) return;
            // a breakpoint set while the build runs counts at once
            debugger?.SetBreakpoints(file, book.LinesOf(file));
            debugger?.SetConditions(file, book.ConditionsOfFile(file));
        };
        breakpointBook = book;
        CodeEditor.Breakpoints = book;
        CodeEditor.FileDropText = path => DroppedPathText(next, path);
        CodeEditor.InsertFileFolder = next.ProjectRoot;   // G4: Insert File… starts in the project
        CodeEditor.RefreshBreakpoints();
    }

    // a file of the project dropped on a text: its project path as the song writes it; a file outside the project or in its private folder is refused
    private static string? DroppedPathText(StudioSession current, string path)
    {
        string? relative = FileKinds.ProjectPath(current.ProjectRoot, path);
        return relative is null || Ample.Audio.IO.ProjectPath.IsPrivate(relative) ? null : ProjectFileList.Written(relative);
    }

    /// <summary>Runs a debug command of the key map; false when the id is not one.</summary>
    private bool RunDebugCommand(string id)
    {
        switch (id)
        {
            case "debug-build": _ = DebugBuildAsync(); return true;
            case "debug-step-over": return StepOrSay(DebugResume.StepOver);
            case "debug-step-into": return StepOrSay(DebugResume.StepInto);
            case "debug-step-out": return StepOrSay(DebugResume.StepOut);
            case "debug-stop":
                if (debugger is null) return false;
                StopDebugging();
                return true;
            case "debug-breakpoint":
                if (FocusedEditor() is not { } editor) return false;
                editor.ToggleBreakpointAtCaret();
                return true;
            default: return false;
        }
    }

    /// <summary>
    /// F5 while a Debug build waits: it goes on. While a Debug build runs (nothing waits) F5 does nothing but say so, so it never cancels that build.
    /// False when no Debug build runs (F5 builds and plays then).
    /// </summary>
    private bool ContinueDebugging()
    {
        if (debugger is null) return false;
        if (!Step(DebugResume.Continue)) Status.Text = "The Debug build runs" + StopsIt() + ".";
        return true;
    }

    // a step that cannot be taken says why
    private bool StepOrSay(DebugResume how)
    {
        if (Step(how)) return true;
        Status.Text = debugger is null ? "No Debug build waits." : "The Debug build runs" + StopsIt() + ".";
        return false;
    }

    private bool Step(DebugResume how)
    {
        if (debugger is not { Current: not null } waiting) return false;
        CodeEditor.ShowPaused(null, 0);
        debugPanel?.ShowRunning(Path.GetFileName(waiting.Current?.File ?? string.Empty));
        waiting.Resume(how);
        return true;
    }

    /// <summary>Ends a Debug build (the waiting statement wakes with a cancellation, the build stops).</summary>
    private void StopDebugging()
    {
        if (debugger is not { } running) return;
        running.Abort();
        builds.CancelAll();
        CodeEditor.ShowPaused(null, 0);
    }

    // the editor that has the keyboard: its text area is inside it
    private static CodeEditor? FocusedEditor()
    {
        for (DependencyObject? at = Keyboard.FocusedElement as DependencyObject; at is not null; at = System.Windows.Media.VisualTreeHelper.GetParent(at))
        {
            if (at is CodeEditor editor) return editor;
        }

        return null;
    }

    private DebugPanel ShowDebugPanel()
    {
        debugPanel ??= MakeDebugPanel();
        if (debugItem is null || debugItem.Parent is null)
        {
            debugItem = new LayoutAnchorable { ContentId = "debug", Title = "Debug", Content = debugPanel, CanClose = true };
            if (Panel("buildlog") is { Parent: LayoutAnchorablePane pane }) pane.Children.Add(debugItem);   // next to the Build Log of the layout in use
            else debugItem.AddToLayout(Dock, AnchorableShowStrategy.Bottom);
        }

        debugItem.Show();
        debugItem.IsSelected = true;
        return debugPanel;
    }

    private DebugPanel MakeDebugPanel()
    {
        DebugPanel panel = new();
        panel.ResumeRequested += how => Step(how);
        panel.StopRequested += StopDebugging;
        panel.FrameRequested += (file, line) => _ = ShowFileLineAsync(file, line);
        return panel;
    }

    /// <summary>Builds the active song (or the last one) with the debugger: it waits at the breakpoints of the project. While one runs, it goes on instead.</summary>
    private async Task DebugBuildAsync()
    {
        if (RefusedInLook("Debug build")) return;
        if (session is not { } current) return;
        if (debugger is not null)
        {
            ContinueDebugging();
            return;
        }

        if ((ActiveSong ?? lastSong) is not { } song) { Status.Text = "Open a song to debug its build."; return; }
        if (breakpointBook is not { } book) return;
        SaveSequenceTabs();
        song.FlushRedux();
        BuildTicket? ticket = builds.Start(BuildKind.Debug, song);
        if (ticket is null) return;
        string text = song.Text, path = song.Path, name = Path.GetFileName(path);
        StopAudio(keepPosition: true);
        DebugPanel panel = ShowDebugPanel();
        BuildRun run = BeginBuildLog(song, name, "Debug build");
        BuildDebugger? made = null;
        made = new BuildDebugger(
            origin => OriginFile(current, path, origin),
            pause =>
            {
                // the build's thread: write the line, post the pause to the window and wait (nothing here blocks the window)
                run.Note("info", $"Waiting at line {pause.Line} of {Path.GetFileName(pause.File)} ({pause.Reason}).");
                Dispatcher.BeginInvoke(() => ShowPause(made!, pause));
            });
        BuildDebugger dbg = made;
        foreach ((string file, IReadOnlyList<int> lines) in book.All())
        {
            dbg.SetBreakpoints(file, lines);
            dbg.SetConditions(file, book.ConditionsOfFile(file));
        }
        debugger = dbg;
        IReadOnlyList<int> songBreaks = book.LinesOf(Path.GetFullPath(path));
        CancellationTokenRegistration stopWithTicket = ticket.Token.Register(dbg.Abort);
        CancellationTokenSource both = CancellationTokenSource.CreateLinkedTokenSource(ticket.Token, dbg.Token);
        ShowBuildBusy();
        panel.ShowRunning(name);
        Status.Text = "Debug build of " + name + "…" + StopsIt();
        try
        {
            BlockBuildRun states = song.BuildStarted(text);
            BuildOutcome outcome;
            try
            {
                outcome = await Task.Run(
                    () =>
                    {
                        if (songBreaks.Count > 0) WatchBlockLines(current, text, songBreaks, run, dbg);
                        NotePipeline.AmbientDebug.Value = dbg.Hook;   // only the flow of this build sees the hook; the checks of the editors do not
                        return current.BuildAsync(path, text, both.Token, states, run);
                    },
                    both.Token);
            }
            finally
            {
                song.BuildEnded(states);
            }

            outcome.Audio?.Dispose();   // a Debug build does not play: F5 plays the takes it made from the cache
            if (current != session || !OpenDocuments().Contains(song)) { panel.ShowIdle("Debug build ended."); return; }
            if (builds.Owns(ticket) && current.InProject(path) is not null) song.MarkSaved(text);
            IReadOnlyList<Diagnostic> problems = await Task.Run(() => current.Check(text));
            if (ErrorStack.FirstOf(problems) is { } failed)
            {
                List<DebugStackRow> rows = [new DebugStackRow($"{failed.Error.Code} at line {failed.Error.Line} of {name}", path, failed.Error.Line, [])];
                foreach (ErrorFrame f in failed.Frames)
                {
                    string file = f.Origin.Length == 0 ? string.Empty : OriginFile(current, path, f.Origin);
                    rows.Add(new DebugStackRow($"{f.Name}  ({(f.Origin.Length == 0 ? "?" : Path.GetFileName(file))}, line {f.Line})", file, f.Line, []));
                }

                panel.ShowError(failed.Error.Message, rows);
                Say("Debug build: " + failed.Error.Code + " " + failed.Error.Message, ToastKind.Error);
            }
            else
            {
                panel.ShowIdle("Debug build ended. " + outcome.Message);
                Say("Debug build ended. " + outcome.Message);
            }
        }
        catch (OperationCanceledException)
        {
            run.Fail("Debugging stopped.", stopped: true);
            panel.ShowIdle("Debugging stopped.");
            if (current == session) Say("Debugging stopped.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException)
        {
            run.Fail("Debug build failed: " + ex.Message);
            panel.ShowIdle("Debug build failed: " + ex.Message);
            if (current == session) Say("Debug build failed: " + ex.Message, ToastKind.Error);
        }
        finally
        {
            if (ReferenceEquals(debugger, dbg)) debugger = null;
            CodeEditor.ShowPaused(null, 0);
            stopWithTicket.Dispose();   // first: a late cancel of the ticket must not reach the disposed debugger
            both.Dispose();
            dbg.Dispose();
            builds.Finish(ticket);
            if (!windowClosed) ShowBuildBusy();
        }
    }

    // the build's thread: a breakpoint on a line of a block makes the build wait when that block starts to render (block expressions are not helper code)
    private static void WatchBlockLines(StudioSession current, string text, IReadOnlyList<int> lines, BuildRun run, BuildDebugger dbg)
    {
        AmpleDocument written = current.Parse(text);
        BlockBreakpoints stops = new(written.Blocks.Select(b => (b.Name, b.Line, b.CloseLine)), lines);
        if (stops.Count == 0) return;
        run.Reported = (block, state) =>
        {
            if (stops.Starting(block, state) is not { } line) return;
            NotePipeline.DebugVariable name = new("block", block, "Text");
            dbg.Hook(new NotePipeline.DebugStop(0, 0, new SourceSite("song", line, 1, 1), []) { Variables = [name], FrameVariables = [[name]] });
        };
    }

    // the window's thread: the build waits at a statement
    private void ShowPause(BuildDebugger from, DebugPause pause)
    {
        if (!ReferenceEquals(from, debugger) || from.Current is null) return;   // a pause of a build that has ended or gone on meanwhile
        ShowDebugPanel().ShowPause(pause);
        CodeEditor.ShowPaused(pause.File, pause.Line);
        Status.Text = $"Waiting at line {pause.Line} of {Path.GetFileName(pause.File)}." + DebugPanel.StepKeys(all: false);
        _ = ShowFileLineAsync(pause.File, pause.Line);
    }

    /// <summary>Opens a file of the project at a line (a frame of the call stack, the waiting line); a place outside the project is not opened.</summary>
    private async Task ShowFileLineAsync(string file, int line)
    {
        if (session is not { } current || line < 1 || file.Length == 0 || current.InProject(file) is null || !File.Exists(file)) return;
        if (await OpenFileAsync(file) is { } doc) doc.GoToLine(line, 1);
        CodeEditor.ShowPaused(CodeEditor.PausedAt?.File, CodeEditor.PausedAt?.Line ?? 0);   // the editor that just came on screen marks the line too
    }

    // the origin of a statement ("song", or a project path of a component file) as the full path the breakpoints are set on; text from the language is
    // resolved inside the project (ProjectPath.Resolve, links that lead out are refused), never joined onto the folder
    private static string OriginFile(StudioSession current, string songPath, string origin)
    {
        if (origin == "song") return Path.GetFullPath(songPath);
        if (Ample.Audio.IO.ProjectPath.IsPrivate(origin)) return origin;
        try
        {
            return Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, origin);
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return origin;   // an embedded or built-in component: not a file, no breakpoints
        }
    }

    private void DebugBuildClick(object sender, RoutedEventArgs e) => _ = DebugBuildAsync();

    private void DebugContinueClick(object sender, RoutedEventArgs e)
    {
        if (!ContinueDebugging()) Status.Text = "No Debug build waits.";
    }

    private void DebugStepOverClick(object sender, RoutedEventArgs e) => StepOrSay(DebugResume.StepOver);

    private void DebugStepIntoClick(object sender, RoutedEventArgs e) => StepOrSay(DebugResume.StepInto);

    private void DebugStepOutClick(object sender, RoutedEventArgs e) => StepOrSay(DebugResume.StepOut);

    private void DebugStopClick(object sender, RoutedEventArgs e) => StopDebugging();

    private void DebugToggleBreakpointClick(object sender, RoutedEventArgs e)
    {
        CodeEditor? editor = FocusedEditor() ?? CodeEditor.OnScreen().FirstOrDefault(c => c.IsVisible && c.BreakpointFile is { } f && ActiveDocument is { } d
            && string.Equals(Path.GetFullPath(f), Path.GetFullPath(d.Path), StringComparison.OrdinalIgnoreCase));
        if (editor is null) { Status.Text = "Open the Source view of a song to set a breakpoint."; return; }
        editor.ToggleBreakpointAtCaret();
    }

    private void DebugBreakpointConditionClick(object sender, RoutedEventArgs e)
    {
        CodeEditor? editor = FocusedEditor() ?? CodeEditor.OnScreen().FirstOrDefault(c => c.IsVisible && c.BreakpointFile is { } f && ActiveDocument is { } d
            && string.Equals(Path.GetFullPath(f), Path.GetFullPath(d.Path), StringComparison.OrdinalIgnoreCase));
        if (editor is null) { Status.Text = "Open the Source view of a song to set a breakpoint condition."; return; }
        editor.EditConditionAtCaret();
    }

    private void DebugClearBreakpointsClick(object sender, RoutedEventArgs e)
    {
        int removed = breakpointBook?.ClearAll() ?? 0;
        CodeEditor.RefreshBreakpoints();
        Status.Text = removed == 1 ? "Removed 1 breakpoint." : $"Removed {removed} breakpoints.";
    }

    private void DebugWindowClick(object sender, RoutedEventArgs e) => ShowDebugPanel();

    private void LiveRingsClick(object sender, RoutedEventArgs e) => new LiveRingsWindow { Owner = this }.Show();

#if DEBUG
    // Debug builds only: Build > Debug > Slow down a block plays a slow PC for one block (Playback.FuseBranch.SlowOnPurpose), to hear and test what Pulse does then
    private void AddSlowDownMenu()
    {
        System.Windows.Controls.MenuItem slow = new() { Header = "Slo_w down a block" };
        Hint.SetText(slow, "Act as if this computer is too slow for one block");
        slow.Items.Add(new System.Windows.Controls.MenuItem { Header = "Off" });   // a submenu opens only with an item in it
        slow.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, slow)) FillSlowDown(slow, (Playback.FuseWorkers.ForStudio?.All ?? []).Select(r => r.Block));
        };
        DebugMenu.Items.Add(slow);
    }

    /// <summary>The factors of Build > Debug > Slow down a block, in seconds of work per second of audio.</summary>
    internal static readonly double[] SlowDownFactors = [0.5, 1.0, 1.5, 2.0];

    /// <summary>Fills Build > Debug > Slow down a block: Off, then each block that has a ring now with its factors; the choice that holds is checked.</summary>
    /// <param name="slow">The menu.</param>
    /// <param name="ringBlocks">The blocks of the rings that play now.</param>
    internal static void FillSlowDown(System.Windows.Controls.MenuItem slow, IEnumerable<string> ringBlocks)
    {
        slow.Items.Clear();
        (string Block, double SecondsPerSecond)? now = Playback.FuseBranch.SlowOnPurpose;
        System.Windows.Controls.MenuItem off = new() { Header = "_Off", IsChecked = now is null };
        off.Click += (_, _) => Playback.FuseBranch.SlowOnPurpose = null;
        slow.Items.Add(off);
        string[] blocks = [.. ringBlocks.Where(b => b.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (blocks.Length == 0)
        {
            slow.Items.Add(new System.Windows.Controls.MenuItem { Header = "No live tree", IsEnabled = false });
            return;
        }

        slow.Items.Add(new System.Windows.Controls.Separator());
        foreach (string block in blocks)
        {
            System.Windows.Controls.MenuItem item = new() { Header = block.Replace("_", "__", StringComparison.Ordinal), IsChecked = now?.Block == block };   // "_" is an access key
            foreach (double factor in SlowDownFactors)
            {
                string header = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{factor:0.0} s per s");
                System.Windows.Controls.MenuItem one = new() { Header = header, IsChecked = now == (block, factor) };
                one.Click += (_, _) => Playback.FuseBranch.SlowOnPurpose = (block, factor);
                item.Items.Add(one);
            }

            slow.Items.Add(item);
        }
    }
#endif
}
