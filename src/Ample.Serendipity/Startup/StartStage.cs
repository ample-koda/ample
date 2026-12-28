using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Ample.Serendipity.Startup;

/// <summary>
/// The start as the App sees it: the window of the start in front, the main window behind its curtain, and one way out, <see cref="Finish"/>. Whatever ends the start (the first
/// song, a fault, a question, a window that is closed, or nothing at all for 30 seconds), the main window is shown before the window of the start goes.
/// </summary>
internal sealed class StartStage : IDisposable
{
    private readonly StartShow show;
    private readonly StartOptions options;
    private readonly Func<double> clock;
    private readonly StartWatchdog watchdog;
    private readonly Timer look;
    private readonly Lock gate = new();
    private MainCurtain? curtain;
    private Dispatcher? modalOf;
    private bool finished;
    private bool asking;   // a question of the start itself, without the main window
    private volatile bool chose;   // the person picked a project in the start window

    /// <summary>Initializes a new instance of the <see cref="StartStage"/> class: the window of the start is on its way when it returns.</summary>
    /// <param name="options">What it shows.</param>
    /// <param name="faulted">Hears a fault of the window of the start.</param>
    /// <param name="firstFrame">Hears its first frame.</param>
    /// <param name="removed">Hears a project that goes off the list.</param>
    /// <param name="reopen">Hears the checkbox.</param>
    /// <param name="clock">The time in milliseconds (a test gives its own).</param>
    /// <param name="watchdog">The longest silence (a test gives its own).</param>
    /// <param name="lookMs">How often the silence is measured.</param>
    internal StartStage(
        StartOptions options,
        Action<Exception>? faulted = null,
        Action? firstFrame = null,
        Action<string>? removed = null,
        Action<bool>? reopen = null,
        Func<double>? clock = null,
        StartWatchdog? watchdog = null,
        int lookMs = 500)
    {
        long from = Stopwatch.GetTimestamp();
        this.options = options;
        this.clock = clock ?? (() => Stopwatch.GetElapsedTime(from).TotalMilliseconds);
        this.watchdog = watchdog ?? new StartWatchdog();
        this.watchdog.Sign(this.clock());
        show = StartShow.Begin(options, this.clock, faulted, firstFrame, removed, reopen);
        look = new Timer(_ => Look(), null, lookMs, lookMs);
        show.Gone.ContinueWith(_ => Finish(), TaskScheduler.Default);
    }

    /// <summary>Raised once, on the thread of the main window, when that window is shown.</summary>
    internal event Action? Finished;

    /// <summary>Gets the looks.</summary>
    internal StartOptions Options => options;

    /// <summary>Gets a value indicating whether the picture of a load was shown.</summary>
    internal bool LoadWasShown => show.LoadWasShown;

    /// <summary>Gets a value indicating whether the main window is still behind its curtain.</summary>
    internal bool HidesMain
    {
        get
        {
            lock (gate) return !finished && curtain is { IsOpen: false };
        }
    }

    /// <summary>Gets a value indicating whether the start is over.</summary>
    internal bool IsOver
    {
        get
        {
            lock (gate) return finished;
        }
    }

    /// <summary>Gets the window of the start (a test).</summary>
    internal StartShow Show => show;

    /// <summary>Puts the main window behind the curtain; before it is shown, on its thread.</summary>
    /// <param name="main">The main window.</param>
    internal void Hide(Window main)
    {
        lock (gate)
        {
            if (!finished)
            {
                curtain = MainCurtain.Before(main);
                modalOf = main.Dispatcher;
            }
        }

        if (modalOf is null)   // it was over before there was a main window: what waits for the end is told once that window is there
        {
            main.Loaded += (_, _) => Finished?.Invoke();
            return;
        }

        ComponentDispatcher.EnterThreadModal += Asked;   // this event is of this thread only
        main.Closed += (_, _) => Finish();
    }

    /// <summary>A step of the start is done.</summary>
    /// <param name="step">The step.</param>
    internal void Done(StartStep step)
    {
        watchdog.Sign(clock());
        show.Done(step);
    }

    /// <summary>Lets the person choose a project.</summary>
    /// <param name="model">The list.</param>
    /// <param name="exists">Whether a folder is there.</param>
    /// <returns>The choice, or null when the window is gone.</returns>
    internal async Task<ProjectChoice?> ChooseAsync(ChooserModel model, Func<string, bool> exists)
    {
        watchdog.Rest();
        ProjectChoice? choice = await show.ChooseAsync(model, exists);
        // a project was chosen here (also through the folder dialog of Windows, which hands the front to whatever lies behind it when it closes)
        if (choice is { Kind: not ChoiceKind.None }) chose = true;
        watchdog.Sign(clock());
        return choice;
    }

    /// <summary>A project begins to load.</summary>
    /// <param name="name">Its name.</param>
    internal void LoadStarts(string name)
    {
        watchdog.Sign(clock());
        show.LoadStarts(name);
    }

    /// <summary>A step of the load runs now.</summary>
    /// <param name="step">The step.</param>
    /// <param name="n">Which one of how many, or 0.</param>
    /// <param name="of">How many, or 0.</param>
    internal void LoadReaches(LoadStep step, int n = 0, int of = 0)
    {
        watchdog.Sign(clock());
        show.LoadReaches(step, n, of);
    }

    /// <summary>What Cancel does, or null.</summary>
    /// <param name="stop">Ends the load.</param>
    internal void CancelWith(Action? stop) => show.CancelWith(stop);

    /// <summary>The first song can be seen: ends when the window of the start had its time.</summary>
    /// <returns>A task.</returns>
    internal async Task LoadEndsAsync()
    {
        watchdog.Sign(clock());
        show.LoadEnds();
        await Task.WhenAny(show.Over, show.Gone);
    }

    /// <summary>Says why a project did not open.</summary>
    /// <param name="reason">Why.</param>
    /// <param name="folder">Its folder.</param>
    /// <returns>What the person wants next.</returns>
    internal async Task<AfterFailure> FailAsync(string reason, string folder)
    {
        watchdog.Rest();
        AfterFailure next = await show.FailAsync(reason, folder);
        watchdog.Sign(clock());
        return next;
    }

    /// <summary>
    /// Asks a question of the start itself, before there is a project: the window of the start makes room and the question has a button in the taskbar of its own
    /// (<see cref="StartQuestions"/>). A window that belongs to the main window would be hidden with it.
    /// </summary>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="question">Shows the window and waits; it gets no owner.</param>
    /// <returns>The answer.</returns>
    internal T Ask<T>(Func<T> question)
    {
        if (IsOver) return question();
        asking = true;
        watchdog.Rest();
        curtain?.Quiet(false);
        try
        {
            // the question is on the screen and has the keyboard before the other window goes: the program stays in front
            modalOf?.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                if (asking) show.Hide(true);
            });
            return question();
        }
        finally
        {
            asking = false;
            show.Hide(false);
            curtain?.Quiet(true);
            watchdog.Sign(clock());
        }
    }

    /// <summary>Shows the main window and closes the window of the start. From every thread; the first call counts.</summary>
    internal void Finish()
    {
        MainCurtain? before;
        lock (gate)
        {
            if (finished) return;
            finished = true;
            before = curtain;
        }

        look.Dispose();
        IntPtr front = GetForegroundWindow();
        before?.Open(activate: !options.Aside && TakesKeyboard(front == IntPtr.Zero || IsOurs(front), show.HadKeyboard, chose));
        show.Dispose();
        if (modalOf is not { } ui) return;
        if (ui.CheckAccess()) End();
        else ui.BeginInvoke(DispatcherPriority.Normal, End);
    }

    /// <inheritdoc/>
    public void Dispose() => Finish();

    private void End()
    {
        ComponentDispatcher.EnterThreadModal -= Asked;
        Finished?.Invoke();
    }

    // every window of the App that waits for an answer: it belongs to the main window, so that has to be seen
    private void Asked(object? sender, EventArgs e)
    {
        if (!asking) Finish();
    }

    private void Look()
    {
        if (watchdog.Due(clock())) Finish();
    }

    /// <summary>
    /// Whether the main window asks for the keyboard. A person who went from the splash to another program is not pulled out of it. A splash that never was in front says nothing about
    /// the person: the main window asks, as a program without a splash does.
    /// </summary>
    /// <param name="ours">Whether a window of the Studio is in front, or none at all.</param>
    /// <param name="splashHadIt">Whether the splash was in front at any moment.</param>
    /// <param name="chose">Whether the person chose a project in the start window: they were working in it a moment ago, so the front is not a choice for another program.</param>
    /// <returns>True when it asks.</returns>
    internal static bool TakesKeyboard(bool ours, bool splashHadIt, bool chose = false) => chose || ours || !splashHadIt;

    private static bool IsOurs(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out uint process);
        return process == Environment.ProcessId;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
