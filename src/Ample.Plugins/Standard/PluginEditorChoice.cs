namespace Ample.Plugins.Standard;

/// <summary>Where the window of a plugin lives: in the process that plays the block when that plugin can (the edits reach its sound there), else in a process of its own.</summary>
internal static class PluginEditorChoice
{
    /// <summary>Tries to open the window in the process that plays the block.</summary>
    /// <param name="live">The running plugin of the block, or null when nothing plays it.</param>
    /// <param name="title">The title of the window.</param>
    /// <param name="owner">The owner window, or the parent of an embedded window.</param>
    /// <param name="embedded">Whether the window is a child of the owner.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The session that now holds the window, or null: the caller opens the window process.</returns>
    public static async Task<PluginLiveSession?> TryShareAsync(PluginLiveSession? live, string title, long owner, bool embedded, CancellationToken cancellationToken)
    {
        if (live is not { SharedEditor: true }) return null;
        return await live.OpenEditorAsync(title, owner, embedded, cancellationToken).ConfigureAwait(false) ? live : null;
    }

    /// <summary>The one line that says which of the two is used.</summary>
    /// <param name="shared">Whether the window is in the process that plays the block.</param>
    /// <returns>The line.</returns>
    public static string Words(bool shared) => shared ? "Plugin window: in the process that plays the block." : "Plugin window: in a process of its own.";
}

/// <summary>The window of a plugin as the Studio uses it, whichever process holds it: the edits, the size, the state and the close.</summary>
internal sealed class PluginEditorHandle : IDisposable
{
    private readonly Func<CancellationToken, Task<PluginAnswer>> read;
    private readonly Func<PluginTaken, CancellationToken, Task> take;
    private readonly Action end;
    private readonly PluginWindowAnswer window;
    private volatile bool closed;

    /// <summary>Initializes a new instance of the <see cref="PluginEditorHandle"/> class.</summary>
    /// <param name="read">Asks the plugin for its state and its values.</param>
    /// <param name="take">Gives it a state and values.</param>
    /// <param name="end">Closes the window.</param>
    /// <param name="window">What the plugin says about its window.</param>
    internal PluginEditorHandle(Func<CancellationToken, Task<PluginAnswer>> read, Func<PluginTaken, CancellationToken, Task> take, Action end, PluginWindowAnswer window)
    {
        this.window = window;
        this.read = read;
        this.take = take;
        this.end = end;
    }

    /// <summary>Raised when a parameter was moved in the window: the key, the value and begin, change or end of the gesture. Not on the UI thread.</summary>
    public event Action<string, double?, string>? Edited;

    /// <summary>Raised when the plugin says its state changed. Not on the UI thread.</summary>
    public event Action? StateChanged;

    /// <summary>Raised when the window opened or changed size. Not on the UI thread.</summary>
    public event Action<int, int>? SizeChanged;

    /// <summary>Raised when the window was closed. Not on the UI thread.</summary>
    public event Action? Closed;

    /// <summary>Gets a value indicating whether the window has closed: who listens a moment later asks here.</summary>
    public bool HasClosed => closed;

    /// <summary>Waits until the plugin says whether its window is there.</summary>
    /// <param name="patience">The longest wait.</param>
    /// <returns>What it did.</returns>
    public Task<PluginWindowOutcome> OpenedAsync(TimeSpan patience) => window.WaitAsync(patience);

    /// <summary>The plugin says that its state changed.</summary>
    internal void TellState() => StateChanged?.Invoke();

    /// <summary>The window has closed.</summary>
    internal void Close()
    {
        if (closed) return;
        closed = true;
        Closed?.Invoke();
    }

    /// <summary>Gets the last size the window reported, or null.</summary>
    public (int Width, int Height)? Size { get; private set; }

    /// <summary>Gets the handle of a window that lives in a process of its own.</summary>
    /// <param name="window">The window session.</param>
    /// <returns>The handle.</returns>
    public static PluginEditorHandle OfWindow(PluginWindowSession window)
    {
        PluginEditorHandle handle = new(window.AnswerAsync, window.TakeAsync, window.Dispose, window.Window) { Size = window.Size };
        window.Edited += (k, v, g) => handle.Edited?.Invoke(k, v, g);
        window.StateChanged += () => handle.StateChanged?.Invoke();
        window.SizeChanged += (w, h) =>
        {
            handle.Size = (w, h);
            handle.SizeChanged?.Invoke(w, h);
        };
        window.Closed += handle.Close;
        if (window.HasClosed) handle.Close();   // before anyone listened
        return handle;
    }

    /// <summary>Gets the handle of a window that lives in the process that plays the block.</summary>
    /// <param name="live">The session whose editor is open.</param>
    /// <returns>The handle.</returns>
    public static PluginEditorHandle OfShared(PluginLiveSession live)
    {
        PluginEditorHandle handle = new(live.AnswerAsync, live.TakeAsync, () => PluginAside.Start(() => live.CloseEditorAsync(CancellationToken.None), "close editor"), live.Window);
        live.Edited += (k, v, g) => handle.Edited?.Invoke(k, v, g);
        live.EditorStateChanged += () => handle.StateChanged?.Invoke();
        live.EditorSized += (w, h) =>
        {
            handle.Size = (w, h);
            handle.SizeChanged?.Invoke(w, h);
        };
        live.EditorClosed += handle.Close;
        if (!live.EditorInProcess) handle.Close();   // before anyone listened
        handle.Size ??= live.EditorSize;   // it can come before this handle listens
        return handle;
    }

    /// <summary>Asks the plugin for its state (what the window made).</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The state, or null when it has none.</returns>
    public async Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => (await read(cancellationToken).ConfigureAwait(false)).State;

    /// <summary>Asks the plugin for its state and what every knob says.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The answer.</returns>
    public Task<PluginAnswer> AnswerAsync(CancellationToken cancellationToken) => read(cancellationToken);

    /// <summary>Gives the window what the song says after an Undo or a typed line.</summary>
    /// <param name="taken">The state and the values.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public Task TakeAsync(PluginTaken taken, CancellationToken cancellationToken) => take(taken, cancellationToken);

    /// <summary>Closes the window.</summary>
    public void Dispose() => end();
}
