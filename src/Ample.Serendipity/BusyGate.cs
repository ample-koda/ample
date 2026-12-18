namespace Ample.Serendipity;

/// <summary>
/// Counts the things that keep the Studio busy (opening a project, reading a big file) so the window can grey itself out with a message while
/// any is running. It knows nothing about windows: the caller shows the overlay when <see cref="IsBusy"/> and hides it when it is not.
/// Work that ends is never left behind: ending is safe to do twice, and the message shown is always the newest one that is still running.
/// </summary>
public sealed class BusyGate
{
    private readonly List<BusyWork> running = [];
    private readonly SynchronizationContext? context = SynchronizationContext.Current;
    private readonly int ownerThread = Environment.CurrentManagedThreadId;

    /// <summary>Raised on the thread that called it, after the busy state or its message changed.</summary>
    public event Action? Changed;

    /// <summary>Gets whether anything is running.</summary>
    public bool IsBusy => running.Count > 0;

    /// <summary>Gets the message of the newest running work, or an empty text.</summary>
    public string Message => running.Count > 0 ? running[^1].Message : string.Empty;

    /// <summary>Gets whether the newest running work can be cancelled (the busy screen then shows a Cancel button).</summary>
    public bool CanCancel => running.Count > 0 && running[^1].CancelAction is not null;

    /// <summary>Asks the newest running work to stop (nothing happens when it cannot be cancelled). The work still ends its scope itself.</summary>
    public void RequestCancel()
    {
        if (running.Count > 0) running[^1].CancelAction?.Invoke();
    }

    /// <summary>Gets how many works are running.</summary>
    public int Count => running.Count;

    /// <summary>Starts a piece of work that keeps the Studio busy until the returned scope is disposed.</summary>
    /// <param name="message">What the person is waiting for (one short line).</param>
    /// <param name="cancel">What to call when the person presses Cancel (for example the Cancel of a token source), or null when the work cannot be cancelled.</param>
    /// <returns>The scope; dispose it when the work ended, also when it failed.</returns>
    public IDisposable Begin(string message, Action? cancel = null) => BeginWork(message, cancel);

    /// <summary>Gets how far the newest running work is (0 to 1), or null when it does not know (the busy screen then shows a bar that only moves).</summary>
    public double? Progress => running.Count > 0 ? running[^1].Progress : null;

    /// <summary>Gets whether the newest running work shows its progress in a window of its own.</summary>
    public bool InOwnWindow => running.Count > 0 && running[^1].OwnWindow;

    /// <summary>As <see cref="Begin"/>, and the work can say how far it is (<see cref="BusyWork.Report"/>).</summary>
    /// <param name="message">What the person is waiting for (one short line).</param>
    /// <param name="cancel">What to call when the person presses Cancel, or null.</param>
    /// <returns>The work; dispose it when it ended.</returns>
    /// <param name="ownWindow">True when the work shows its progress in a window of its own (the busy screen then stays hidden).</param>
    public BusyWork BeginWork(string message, Action? cancel = null, bool ownWindow = false)
    {
        BusyWork scope = new(this, message ?? string.Empty, cancel) { OwnWindow = ownWindow };
        running.Add(scope);
        Changed?.Invoke();
        return scope;
    }

    private void End(BusyWork scope)
    {
        if (!running.Remove(scope)) return;   // ended already
        Changed?.Invoke();
    }

    // progress may come from a worker thread (an export reports from the thread pool); Changed then runs on the thread that made the gate
    private void Moved()
    {
        if (context is null || Environment.CurrentManagedThreadId == ownerThread) Changed?.Invoke();
        else context.Post(_ => Changed?.Invoke(), null);
    }

    /// <summary>One piece of work that keeps the Studio busy.</summary>
    public sealed class BusyWork(BusyGate owner, string message, Action? cancel) : IDisposable
    {
        /// <summary>Gets the message.</summary>
        public string Message { get; } = message;

        /// <summary>Gets whether the work shows its progress in a window of its own.</summary>
        public bool OwnWindow { get; init; }

        /// <summary>Gets what Cancel does, or null.</summary>
        public Action? CancelAction { get; } = cancel;

        /// <summary>Gets how far the work is (0 to 1), or null when it is not known.</summary>
        public double? Progress { get; private set; }

        /// <summary>Says how far the work is; safe from any thread (Changed is raised on the thread that made the gate).</summary>
        /// <param name="fraction">0 to 1 (clamped).</param>
        public void Report(double fraction)
        {
            Progress = Math.Clamp(double.IsNaN(fraction) ? 0 : fraction, 0, 1);
            owner.Moved();
        }

        /// <inheritdoc />
        public void Dispose() => owner.End(this);
    }
}
