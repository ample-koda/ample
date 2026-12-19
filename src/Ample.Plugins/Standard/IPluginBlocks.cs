using System.Text.Json.Nodes;

namespace Ample.Plugins.Standard;

/// <summary>What the pump of a live plugin needs from a running plugin: its latency and a block of audio for a list of events. A test gives a fake.</summary>
internal interface IPluginBlocks : IDisposable
{
    /// <summary>Gets the frames the output is behind the input.</summary>
    int Latency { get; }

    /// <summary>Renders one block.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="events">The events of the block, at frames inside it.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Interleaved stereo audio.</returns>
    Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken);
}

/// <summary>A running plugin that also takes audio in (an effect, with an optional key) and reports its tail and aux outputs.</summary>
internal interface IPluginEffectBlocks : IPluginBlocks
{
    /// <summary>Gets the frames of tail the plugin says it has (0: it does not say).</summary>
    int Tail { get; }

    /// <summary>Gets whether the window of the plugin is opened by the process that renders (<c>sharedEditor</c>).</summary>
    bool SharedEditor { get; }

    /// <summary>Gets the audio of the extra output buses of the last block (interleaved stereo each).</summary>
    IReadOnlyList<float[]> LastAux { get; }

    /// <summary>Gets how many extra output buses (out2 and on) the plugin sends with every block, up to <see cref="PluginProcess.MaxAux"/>.</summary>
    int AuxBuses => LastAux.Count;

    /// <summary>Renders one block with an input and, when the block has one, a key.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="events">The events of the block.</param>
    /// <param name="input">Interleaved stereo input, or null (an instrument).</param>
    /// <param name="key">Interleaved stereo key, or null.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Interleaved stereo audio.</returns>
    Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken);

    /// <summary>Tells the plugin to forget what rings.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    Task ResetAsync(CancellationToken cancellationToken);

    /// <summary>Raised for what the plugin says between its answers (an edit of its window, the size, the close), once each, in order. Not on the audio thread.</summary>
    event Action<JsonObject>? Notice
    {
        add { }
        remove { }
    }

    /// <summary>Asks the process that renders to open the plugin's own window.</summary>
    /// <param name="title">The title.</param>
    /// <param name="owner">The owner window or the parent of an embedded window.</param>
    /// <param name="embedded">Whether the window is a child of the owner.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>False when this process does not do windows (the window needs a process of its own).</returns>
    Task<bool> OpenEditorAsync(string title, long owner, bool embedded, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>Asks the plugin for its state.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The state, or null when the plugin has none.</returns>
    Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => Task.FromResult<byte[]?>(null);

    /// <summary>Loads a state into the plugin (a restarted plugin gets the state its window made).</summary>
    /// <param name="state">The state a <see cref="GetStateAsync"/> gave.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>False when this plugin cannot take it.</returns>
    Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>Closes the window opened by <see cref="OpenEditorAsync"/>.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    Task CloseEditorAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>A running plugin process as the blocks the pump asks for.</summary>
/// <param name="Running">The process.</param>
internal sealed record ProcessBlocks(PluginProcess Running) : IPluginEffectBlocks
{
    /// <inheritdoc/>
    public int Latency => Running.Latency;

    /// <inheritdoc/>
    public int Tail => Running.Tail;

    /// <inheritdoc/>
    public bool SharedEditor => Running.SharedEditor;

    /// <inheritdoc/>
    public IReadOnlyList<float[]> LastAux => Running.LastAux;

    /// <inheritdoc/>
    public int AuxBuses => Math.Min(Math.Max(0, Running.Buses.Count(b => b.Direction == "out") - 1), PluginProcess.MaxAux);

    /// <inheritdoc/>
    public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) =>
        Running.ProcessAsync(frames, events, null, null, cancellationToken);

    /// <inheritdoc/>
    public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken) =>
        Running.ProcessAsync(frames, events, input, key, cancellationToken);

    /// <inheritdoc/>
    public Task ResetAsync(CancellationToken cancellationToken) => Running.ResetAsync(cancellationToken);

    /// <inheritdoc/>
    public event Action<JsonObject>? Notice
    {
        add => Running.Notice += value;
        remove => Running.Notice -= value;
    }

    /// <inheritdoc/>
    public Task<bool> OpenEditorAsync(string title, long owner, bool embedded, CancellationToken cancellationToken) =>
        Running.OpenEditorAsync(title, owner, embedded, cancellationToken);

    /// <inheritdoc/>
    public Task CloseEditorAsync(CancellationToken cancellationToken) => Running.CloseEditorAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => Running.GetStateAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken) => Running.SetStateAsync(state, cancellationToken);

    /// <inheritdoc/>
    public void Dispose() => Running.Dispose();
}
