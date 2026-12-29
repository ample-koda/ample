using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The one WPF thread of the test process. A process has one <c>App</c> and its resources belong to the thread that made it, so the App is made here, once, and every
/// check that makes panels, windows or brushes runs here, one at a time. The thread runs a dispatcher loop between checks (a thread that waits without pumping holds up
/// every message another window sends it), the App never shuts down when a window closes, a check that does not end in <see cref="Limit"/> fails with a timeout, and
/// later checks then fail at once instead of waiting behind it.
/// </summary>
internal static class WpfThread
{
    /// <summary>The longest one check may take on the shared thread.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    // a check waits its turn at most this long (other classes run their checks in parallel)
    private static readonly TimeSpan TurnLimit = TimeSpan.FromMinutes(10);

    private static readonly SemaphoreSlim Turn = new(1, 1);
    private static readonly Lazy<Dispatcher> Ui = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);
    private static volatile string? stuck;
    private static volatile string step = "not said";
    private static bool running;   // a check runs now (only read and written on the thread)

    /// <summary>Runs a check on the shared WPF thread and waits for it; an exception of the check is thrown here.</summary>
    /// <param name="body">The check.</param>
    /// <param name="file">The caller (named in a timeout).</param>
    /// <param name="line">The line of the caller.</param>
    internal static void Run(Action body, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        ArgumentNullException.ThrowIfNull(body);
        Dispatcher ui = Ui.Value;
        if (ui.CheckAccess())
        {
            body();
            return;
        }

        if (stuck is { } before) throw new TimeoutException("An earlier check never ended on the shared WPF thread: " + before);
        if (!Turn.Wait(TurnLimit)) throw new TimeoutException($"No turn on the shared WPF thread in {TurnLimit.TotalMinutes:0} minutes.");
        ExceptionDispatchInfo? failure = null;
        try
        {
            if (stuck is { } earlier) throw new TimeoutException("An earlier check never ended on the shared WPF thread: " + earlier);
            ManualResetEventSlim done = new(false);   // not disposed: a stuck check still sets it later
            _ = ui.InvokeAsync(() =>
            {
                // as on a thread of its own: no dispatcher context at the top of a check (a check that blocks on an await must not wait for this thread)
                SynchronizationContext? context = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(null);
                running = true;
                step = "not said";
                try { body(); }
                catch (Exception exception) { failure = ExceptionDispatchInfo.Capture(exception); }
                finally
                {
                    running = false;
                    string left = CloseWindows();
                    string frames = LeftFrames();
                    if (failure is null && frames.Length > 0)
                    {
                        failure = ExceptionDispatchInfo.Capture(new InvalidOperationException(
                            "The check left something that follows the frames of the screen (CompositionTarget.Rendering), so every later check draws all the time: " + frames));
                    }

                    if (failure is null && left.Length > 0)
                    {
                        failure = ExceptionDispatchInfo.Capture(new InvalidOperationException("The check left windows that refuse to close: " + left));
                    }

                    SynchronizationContext.SetSynchronizationContext(context);
                    done.Set();
                }
            });
            if (!done.Wait(Limit))
            {
                stuck = Path.GetFileName(file) + ":" + line;
                throw new TimeoutException($"The check did not end in {Limit.TotalMinutes:0} minutes on the shared WPF thread ({stuck}). {WhereItStands(ui)}");
            }
        }
        finally
        {
            Turn.Release();   // after a stuck check the next one gets the turn and fails at once (below)
        }

        failure?.Throw();
    }

    /// <summary>Says which step the running check begins: a check that never ends is reported with the last one.</summary>
    /// <param name="next">The step.</param>
    internal static void Step(string next) => step = $"{next} ({DateTime.Now:HH:mm:ss})";

    // from another thread: the last step, whether the message loop still runs (a dialog that waits) or stands still (a call that does not come back), and the windows that show
    private static string WhereItStands(Dispatcher ui)
    {
        DispatcherOperation asked = ui.InvokeAsync(
            () => string.Join(", ", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).Select(w => $"{w.GetType().Name} \"{w.Title}\"{(w.IsActive ? " (active)" : string.Empty)}")),
            DispatcherPriority.Send);
        bool turns = asked.Wait(TimeSpan.FromSeconds(5)) == DispatcherOperationStatus.Completed;
        return $"Its last step: {step}. " + (turns ? $"The message loop runs; the windows: {asked.Result}." : "The message loop stands still.") + " " + Dump();
    }

    /// <summary>
    /// Writes the stacks of every thread of this process to a file next to the tests, with the program that comes with the runtime. A check that hangs once in many runs is
    /// then looked into on what it did, and not on a guess (dotnet-dump analyze, clrstack -all). ui-tests.yml keeps the file.
    /// </summary>
    /// <remarks>Only the stacks (--normal): the variables of the environment and the rest of the memory are not in it, as CI keeps the file where others can read it.</remarks>
    /// <param name="maker">The program that makes it; createdump.exe of the runtime when it is not given.</param>
    /// <param name="limit">The longest it may take; a minute when it is not given.</param>
    /// <returns>Where the file is, or why there is none.</returns>
    internal static string Dump(ProcessStartInfo? maker = null, TimeSpan? limit = null)
    {
        TimeSpan most = limit ?? TimeSpan.FromMinutes(1);
        string program = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "createdump.exe");
        string file = Path.Combine(AppContext.BaseDirectory, FormattableString.Invariant($"stuck-{Environment.ProcessId}-{Environment.TickCount64}.dmp"));
        string part = file + ".part";   // it has its name when it is whole: half a dump is no dump
        if (maker is null && !File.Exists(program)) return "No dump: the runtime has no createdump.exe.";
        try
        {
            // on Windows it takes no process id: it looks at the program that started it, and that is this one
            ProcessStartInfo start = maker ?? new(program);
            (start.UseShellExecute, start.CreateNoWindow, start.RedirectStandardOutput, start.RedirectStandardError) = (false, true, true, true);
            foreach (string argument in new[] { "--normal", "--name", part }) start.ArgumentList.Add(argument);
            using Process work = Process.Start(start)!;
            Task<string[]> said = Task.WhenAll(work.StandardOutput.ReadToEndAsync(), work.StandardError.ReadToEndAsync());
            if (!work.WaitForExit(most))
            {
                work.Kill(entireProcessTree: true);
                work.WaitForExit(TimeSpan.FromSeconds(5));
                return $"No dump: it was not ready in {most.TotalSeconds:0} seconds.";
            }

            string words = said.Wait(TimeSpan.FromSeconds(5)) ? string.Join(' ', said.Result).Trim() : string.Empty;
            if (work.ExitCode != 0 || !IsDump(part)) return $"No dump: createdump ended with {work.ExitCode}. {words}";
            File.Move(part, file);
            return $"The stacks of all threads: {file}";
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "No dump: " + ex.Message;
        }
        finally
        {
            Ample.Audio.IO.AtomicFile.TryDelete(part);
        }
    }

    // the head of a minidump is written last: MDMP, and the list of what is in it lies inside the file
    private static bool IsDump(string file)
    {
        if (!File.Exists(file)) return false;
        using BinaryReader head = new(File.OpenRead(file));
        if (head.BaseStream.Length < 32 || head.ReadUInt32() != 0x504D444D) return false;
        head.ReadUInt32();
        uint streams = head.ReadUInt32(), at = head.ReadUInt32();
        return streams > 0 && at + (12L * streams) <= head.BaseStream.Length;
    }

    /// <summary>
    /// On the shared thread: runs the message loop for at least <paramref name="leastMs"/> and until <paramref name="done"/> holds (a parse on the pool is slower
    /// under a full run than alone); fails after <paramref name="limitMs"/>.
    /// </summary>
    /// <param name="done">What is waited for.</param>
    /// <param name="leastMs">The time a fixed wait used to give the rest of the work.</param>
    /// <param name="limitMs">The longest wait.</param>
    /// <param name="what">What is waited for, in the message of a wait that ends without it.</param>
    internal static void PumpUntil(Func<bool> done, int leastMs = 1500, int limitMs = 60_000, string what = "")
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < leastMs || !done())
        {
            if (clock.ElapsedMilliseconds > limitMs) throw new TimeoutException($"Not ready after {limitMs / 1000} s." + (what.Length > 0 ? " Waited for: " + what : string.Empty));
            if (Tick(Math.Max(0, limitMs - clock.ElapsedMilliseconds)) is not { } dead) continue;
            string stacks = Dump(), after = Tick(0) is null ? "A new timer ticks again." : "A new timer does not tick either.";
            if (after.Contains("not", StringComparison.Ordinal)) stuck = "the timers of the dispatcher are dead";   // or every later check waits its whole limit
            throw new TimeoutException($"The timer of the message loop did not tick in {clock.ElapsedMilliseconds / 1000} s. {dead} {after} Waited for: {what}. {stacks}");
        }
    }

    /// <summary>
    /// Runs the message loop until a timer of 50 ms ticked. Once in many runs on Windows it never did, while the loop went on, and a limit that is only looked at after the
    /// tick did not help. So a timer of the thread pool asks too, after <paramref name="mostMs"/>. The loop then gets three more seconds, as one that was busy answers first
    /// and ticks later.
    /// </summary>
    /// <param name="mostMs">How long the tick may take.</param>
    /// <returns>Null when it ticked; otherwise how the dispatcher stood.</returns>
    private static string? Tick(long mostMs)
    {
        const int grace = 3000;
        Dispatcher ui = Dispatcher.CurrentDispatcher;
        DispatcherFrame frame = new();
        ConcurrentDictionary<string, int> names = new();
        int posted = 0;
        long asked = 0;   // when the loop answered first
        bool ticked = false;
        string? dead = null;
        DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            ticked = true;
            timer.Stop();
            frame.Continue = false;
        };
        void Count(object? sender, DispatcherHookEventArgs e)
        {
            Interlocked.Increment(ref posted);
            if (Volatile.Read(ref asked) > 0) names.AddOrUpdate(NameOf(e.Operation), 1, (_, n) => n + 1);
        }

        void Ask()
        {
            if (ticked || dead is not null) return;
            if (asked == 0) Volatile.Write(ref asked, Environment.TickCount64);
            if (Environment.TickCount64 - asked < grace) return;
            string most = string.Join(", ", names.OrderByDescending(n => n.Value).Take(5).Select(n => $"{n.Value} {n.Key}"));
            dead = $"{TimersOf(ui, timer)} Posted to the loop: {posted}, in the last {grace / 1000} s: {most}.";   // before Stop, which changes it
            frame.Continue = false;
        }

        ui.Hooks.OperationPosted += Count;
        try
        {
            timer.Start();
            using Timer outside = new(_ => ui.InvokeAsync(Ask, DispatcherPriority.Send), null, mostMs, 500);
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
            ui.Hooks.OperationPosted -= Count;
        }

        return dead;
    }

    // WPF does not show these; a name that is gone reads as "?" and is no error
    private static object? Hidden(object of, string name)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return of.GetType().GetField(name, any)?.GetValue(of) ?? of.GetType().GetProperty(name, any)?.GetValue(of);
    }

    private static string NameOf(DispatcherOperation operation) => Hidden(operation, "Name")?.ToString() ?? "?";

    // what tells the causes apart: a WM_TIMER that waits behind posted messages, a timer that Windows does not have, or a tick that is due and not run
    private static string TimersOf(Dispatcher ui, DispatcherTimer mine)
    {
        const uint timerWaits = 0x10, postWaits = 0x8;
        uint waits = GetQueueStatus(timerWaits | postWaits) >> 16;
        System.Collections.IList? timers = Hidden(ui, "_timers") as System.Collections.IList;
        string due = Hidden(ui, "_dueTimeInTicks") is int at ? FormattableString.Invariant($"{at - Environment.TickCount} ms") : "?";
        string tick = (Hidden(mine, "_operation") as DispatcherOperation)?.Priority.ToString() ?? "none";
        return $"The dispatcher has {timers?.Count.ToString(CultureInfo.InvariantCulture) ?? "?"} timers, this one among them: {timers?.Contains(mine)}; "
            + $"asked Windows for one: {Hidden(ui, "_isWin32TimerSet") ?? "?"}, due in {due}; the tick stands at {tick}. "
            + $"In the queue: a timer message {(waits & timerWaits) != 0}, a posted one {(waits & postWaits) != 0}.";
    }

    [DllImport("user32.dll")]
    private static extern uint GetQueueStatus(uint flags);

    /// <summary>On the shared thread: runs the message loop until the newest text of a song is checked; the message of a wait that ends without it says where the check stands.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="limitMs">The longest wait.</param>
    internal static void PumpUntilChecked(SongDocument doc, int limitMs = 60_000)
    {
        try
        {
            PumpUntil(() => doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, limitMs);
        }
        catch (TimeoutException late)
        {
            ThreadPool.GetAvailableThreads(out int free, out _);
            throw new TimeoutException(
                $"{late.Message} The song is at revision {doc.Revision}, its last check at {doc.ParsedRevision}, a check runs: {doc.IsChecking}. "
                + $"The thread pool has {ThreadPool.ThreadCount} threads, {free} more may work and {ThreadPool.PendingWorkItemCount} jobs wait.",
                late);
        }
    }

    // what still follows the frames of the screen; something that lets go at its next frame gets a moment for it
    private static string LeftFrames()
    {
        List<Delegate> left;
        try
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (FrameHandlers().Count > 0 && clock.ElapsedMilliseconds < 1000) PumpUntil(() => true, 60);
            left = FrameHandlers();
        }
        catch (Exception exception)
        {
            return exception.Message;   // it runs at the end of a check, which must always end
        }

        string names = string.Join(", ", left.Select(h => h.Method.DeclaringType?.Name + "." + h.Method.Name));
        foreach (Delegate handler in left) CompositionTarget.Rendering -= (EventHandler)handler;   // the later checks do not pay for it
        return names;
    }

    // WPF has no public way to ask who listens to CompositionTarget.Rendering
    private static List<Delegate> FrameHandlers()
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        Type context = typeof(CompositionTarget).Assembly.GetType("System.Windows.Media.MediaContext", throwOnError: true)!;
        object mine = context.GetProperty("CurrentMediaContext", any)!.GetValue(null)!;
        FieldInfo rendering = context.GetField("Rendering", any) ?? throw new InvalidOperationException("WPF keeps the listeners of CompositionTarget.Rendering somewhere else now.");
        return [.. (rendering.GetValue(mine) as Delegate)?.GetInvocationList() ?? []];
    }

    private static Dispatcher Start()
    {
        using ManualResetEventSlim ready = new(false);
        Dispatcher? dispatcher = null;
        Exception? failed = null;
        Thread thread = new(() =>
        {
            try
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                if (Application.Current is not null) throw new InvalidOperationException("An App was made before the shared WPF thread: make it only here.");
                App app = new();
                app.InitializeComponent();
                // the first window that closes would otherwise end the App (its Exit disposes the shared audio output and the note preview)
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                SkipStartup(dispatcher);
            }
            catch (Exception exception) { failed = exception; }
            finally { ready.Set(); }

            // an error of a timer or callback a check left behind, between checks, must not end the thread (during a check it reaches the check through its own message loop)
            if (failed is null)
            {
                dispatcher!.UnhandledException += (_, e) => e.Handled = !running;
                Dispatcher.Run();
            }
        })
        { IsBackground = true, Name = "WPF checks" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (failed is not null) throw new InvalidOperationException("The shared WPF thread did not start.", failed);
        return dispatcher!;
    }

    // new App() queues OnStartup on this dispatcher, which would start the Studio: read the person's settings and theme, make and show a MainWindow (it hooks
    // the acknowledgements of the settings) and show a message box on any later error. WPF skips that callback while the application is shutting down, so the
    // flag is up until the callback has passed (a second callback of the same priority runs after it).
    private static void SkipStartup(Dispatcher dispatcher)
    {
        const System.Reflection.BindingFlags Internal = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        System.Reflection.PropertyInfo shutting = typeof(Application).GetProperty("IsShuttingDown", Internal)
            ?? throw new InvalidOperationException("Application.IsShuttingDown is gone: the App of the tests would start the Studio.");
        shutting.SetValue(null, true);
        _ = dispatcher.BeginInvoke(DispatcherPriority.Send, () => shutting.SetValue(null, false));
    }

    // closes what a check left open; gives the windows that refused (a dialog that cancels its Closing until it has an answer), which every later check would see
    private static string CloseWindows()
    {
        if (Application.Current is not { } app || !app.CheckAccess()) return string.Empty;
        foreach (Window window in app.Windows.Cast<Window>().ToList())
        {
            try { window.Close(); }
            catch (InvalidOperationException) { }   // a window that is already closing
        }

        app.MainWindow = null;   // the first window a check showed became the main window
        List<Window> refused = [.. app.Windows.Cast<Window>().Where(Refused.Add)];   // each one is blamed on the check that left it, once
        return string.Join(", ", refused.Select(w => w.GetType().Name));
    }

    private static readonly HashSet<Window> Refused = [];
}
