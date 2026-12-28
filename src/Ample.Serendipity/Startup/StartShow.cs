using System.Windows;
using System.Windows.Threading;

namespace Ample.Serendipity.Startup;

/// <summary>What a start shows and with which looks.</summary>
/// <param name="Colours">The colours, read on the thread of the App.</param>
/// <param name="Look">The letters or Koda.</param>
/// <param name="LoadLook">What a load shows.</param>
/// <param name="Still">Whether nothing moves.</param>
/// <param name="Aside">Beside the screens and never activated (tests, measurements).</param>
/// <param name="Place">Where the main window comes; null: in the middle of the screen with the mouse.</param>
internal sealed record StartOptions(StartColours Colours, StartLook Look, LoadLook LoadLook, bool Still, bool Aside = false, StartScreen? Place = null);

/// <summary>
/// The window of the start on its thread. Every call from the App is a message that nobody waits for, and every answer is a task: neither thread can hold the other up, whichever
/// ends first. When the window is gone, for whatever reason, <see cref="Gone"/> ends and every question that is open has "nobody" as its answer.
/// </summary>
internal sealed class StartShow : IDisposable
{
    private readonly StartOptions options;
    private readonly Func<double> clock;
    private readonly Lock gate = new();
    private readonly List<Action> early = [];   // what came before the thread could hear it
    private readonly TaskCompletionSource gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Dispatcher? dispatcher;
    private StartWindow? window;
    private bool closing;
    private TaskCompletionSource<ProjectChoice>? choice;
    private TaskCompletionSource<AfterFailure>? answer;

    private StartShow(StartOptions options, Func<double> clock) => (this.options, this.clock) = (options, clock);

    /// <summary>Gets what ends when the window is gone.</summary>
    internal Task Gone => gone.Task;

    /// <summary>Gets what ends when the main window may take over.</summary>
    internal Task Over => over.Task;

    /// <summary>Gets a value indicating whether the picture of a load was shown.</summary>
    internal bool LoadWasShown { get; private set; }

    /// <summary>Gets or sets what a fault on the thread of the window is written with.</summary>
    internal Action<Exception>? Faulted { get; init; }

    /// <summary>Gets or sets what is called for a project that goes off the list (on the thread of the window).</summary>
    internal Action<string>? Removed { get; init; }

    /// <summary>Gets or sets what is called when the checkbox changed (on the thread of the window).</summary>
    internal Action<bool>? ReopenChanged { get; init; }

    /// <summary>Gets or sets what is called at the first frame (on the thread of the window).</summary>
    internal Action? FirstFrame { get; init; }

    /// <summary>Shows the window on a thread of its own and returns at once.</summary>
    /// <param name="options">What it shows.</param>
    /// <param name="clock">The time in milliseconds.</param>
    /// <param name="faulted">Hears a fault.</param>
    /// <param name="firstFrame">Hears the first frame.</param>
    /// <param name="removed">Hears a project that goes off the list.</param>
    /// <param name="reopen">Hears the checkbox.</param>
    /// <returns>The show.</returns>
    internal static StartShow Begin(
        StartOptions options, Func<double> clock, Action<Exception>? faulted = null, Action? firstFrame = null, Action<string>? removed = null, Action<bool>? reopen = null)
    {
        StartShow show = new(options, clock) { Faulted = faulted, FirstFrame = firstFrame, Removed = removed, ReopenChanged = reopen };
        Thread thread = new(show.Run) { IsBackground = true, Name = "Start window" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return show;
    }

    /// <summary>Gets a value indicating whether the window was in front once: Windows does not give that to every program that starts.</summary>
    internal bool HadKeyboard
    {
        get => hadKeyboard;
        private set => hadKeyboard = value;
    }

    /// <summary>A step of the start is done.</summary>
    /// <param name="step">The step.</param>
    internal void Done(StartStep step)
    {
        double now = clock();
        Post((w, f) =>
        {
            f.Done(step, now);
            w.Turn(stir: true);
        });
    }

    /// <summary>Lets the person choose a project.</summary>
    /// <param name="model">The list; from here on it belongs to the window.</param>
    /// <param name="exists">Whether a folder is there (asked on the pool).</param>
    /// <returns>The choice, or null when the window is gone.</returns>
    internal async Task<ProjectChoice?> ChooseAsync(ChooserModel model, Func<string, bool> exists)
    {
        TaskCompletionSource<ProjectChoice> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) choice = asked;
        Post((w, _) => w.Ask(model, exists));
        await Task.WhenAny(asked.Task, Gone);
        return asked.Task.IsCompletedSuccessfully ? await asked.Task : null;
    }

    /// <summary>A project begins to load.</summary>
    /// <param name="name">Its name.</param>
    internal void LoadStarts(string name)
    {
        double now = clock();
        Post((w, _) => w.LoadStarts(name, now));
    }

    /// <summary>A step of the load runs now.</summary>
    /// <param name="step">The step.</param>
    /// <param name="n">Which one of how many, or 0.</param>
    /// <param name="of">How many, or 0.</param>
    internal void LoadReaches(LoadStep step, int n = 0, int of = 0)
    {
        double now = clock();
        Post((w, f) =>
        {
            f.Load.Reach(step, n, of, now);
            w.Turn(stir: true);
        });
    }

    /// <summary>What Cancel does, or null when the load cannot be cancelled any more.</summary>
    /// <param name="stop">Ends the load; called on the thread of the window.</param>
    internal void CancelWith(Action? stop) => Post((w, _) => w.CancelWith(stop));

    /// <summary>The first song can be seen.</summary>
    internal void LoadEnds()
    {
        double now = clock();
        Post((w, f) =>
        {
            f.LoadEnds(now);
            w.Turn(stir: true);
        });
    }

    /// <summary>Says why the project did not open.</summary>
    /// <param name="reason">Why.</param>
    /// <param name="folder">Its folder.</param>
    /// <returns>What the person wants next.</returns>
    internal async Task<AfterFailure> FailAsync(string reason, string folder)
    {
        TaskCompletionSource<AfterFailure> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) answer = asked;
        Post((w, _) => w.Fail(reason, folder));
        await Task.WhenAny(asked.Task, Gone);
        return asked.Task.IsCompletedSuccessfully ? await asked.Task : AfterFailure.Gone;
    }

    /// <summary>Takes the window off the screen while a question of the App stands there, or puts it back.</summary>
    /// <param name="hidden">Whether it is away.</param>
    internal void Hide(bool hidden) => Post((w, f) =>
    {
        if (hidden)
        {
            w.Hide();
            return;
        }

        f.HoldAgain(clock());
        w.Show();
        if (!options.Aside) w.Activate();
        w.Turn();
    });

    /// <summary>Closes the window. Nobody waits for it; doing it twice is fine.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (closing) return;
            closing = true;
            early.Clear();
            dispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);
        }
    }

    /// <summary>Runs something on the thread of the window (a test).</summary>
    /// <param name="act">What it does.</param>
    internal void Post(Action<StartWindow, StartFlow> act)
    {
        void Now()
        {
            if (window is { } w && !closing) act(w, Flow);
        }

        lock (gate)
        {
            if (closing) return;
            if (dispatcher is null) early.Add(Now);
            else dispatcher.BeginInvoke(DispatcherPriority.Normal, Now);
        }
    }

    private StartFlow Flow { get; set; } = null!;

    private volatile bool hadKeyboard;

    private void Run()
    {
        try
        {
            Dispatcher mine = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(mine));
            mine.UnhandledException += (_, e) =>
            {
                e.Handled = true;   // a fault here never ends the Studio: the main window goes on without it
                Fault(e.Exception);
            };
            Flow = new StartFlow(options.Look, options.Still);
            window = Make();
            window.Show();
            lock (gate)
            {
                if (closing) return;
                dispatcher = mine;
                foreach (Action act in early) mine.BeginInvoke(DispatcherPriority.Normal, act);
                early.Clear();
            }

            Dispatcher.Run();
        }
#pragma warning disable CA1031 // whatever breaks the splash, the start goes on
        catch (Exception ex)
        {
            Fault(ex);
        }
#pragma warning restore CA1031
        finally
        {
            lock (gate) closing = true;
            try
            {
                window?.Close();
            }
            catch (InvalidOperationException)
            {
                // it closes already
            }

            gone.TrySetResult();
        }
    }

    private StartWindow Make()
    {
        StartWindow made = new(options.Colours, Flow, options.LoadLook, clock);
        if (options.Aside)
        {
            made.WindowStartupLocation = WindowStartupLocation.Manual;
            (made.Left, made.Top, made.ShowActivated, made.ShowInTaskbar) = (-9000, -9000, false, false);
        }
        else
        {
            options.Place?.Put(made);
        }

        made.Activated += (_, _) => HadKeyboard = true;
        made.FirstFrame += () => FirstFrame?.Invoke();
        made.LoadShown += () => LoadWasShown = true;
        made.Over += () => over.TrySetResult();
        made.Removed += folder => Removed?.Invoke(folder);
        made.ReopenChanged += on => ReopenChanged?.Invoke(on);
        made.Chosen += chosen => Take(ref choice)?.TrySetResult(chosen);
        made.Answered += next => Take(ref answer)?.TrySetResult(next);
        made.Closing += (_, _) =>
        {
            // Alt+F4 on the list is a choice for nothing; at any other moment the main window takes over
            if (!closing && made.Page == StartPage.Chooser) Take(ref choice)?.TrySetResult(new ProjectChoice(ChoiceKind.None));
        };
        made.Closed += (_, _) => Dispose();
        return made;
    }

    private T? Take<T>(ref T? from)
        where T : class
    {
        lock (gate)
        {
            T? was = from;
            from = null;
            return was;
        }
    }

    private void Fault(Exception fault)
    {
        Faulted?.Invoke(fault);
        Dispose();
    }
}
