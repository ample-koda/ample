using System.Collections.Concurrent;

namespace Ample.Serendipity;

/// <summary>What a card of the board says about the build of its block.</summary>
public enum CardBuildKind
{
    /// <summary>Not built (or nothing known).</summary>
    None,

    /// <summary>Queued in the build that runs.</summary>
    Waiting,

    /// <summary>Rendering now.</summary>
    Running,

    /// <summary>Rendered in the latest build.</summary>
    Done,

    /// <summary>An existing take was reused (cache hit, frozen, recipe only).</summary>
    Cached,

    /// <summary>The build of the block failed.</summary>
    Failed,

    /// <summary>Not built because another block failed.</summary>
    Blocked,

    /// <summary>Built, but the song changed since that build.</summary>
    Stale,
}

/// <summary>The build state of one card: the kind, how far a running block is (0 to 1), a short text and the message of the engine.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Fraction">How far it is while running.</param>
/// <param name="Text">A short text for the card.</param>
/// <param name="Tip">The message of the engine, or null.</param>
public sealed record CardBuildState(CardBuildKind Kind, double Fraction, string Text, string? Tip = null);

/// <summary>
/// The build states of the blocks of one song, the native twin of <c>statOf</c> of the web canvas: what the engine reports while a build runs (queued, running and how far,
/// <see cref="Ample.Engine.Engine.BuildOptions.Detail"/>), and the result of each block when it ends (rendered, cached, failed, ...). The engine reports from its own threads, so
/// the reports are kept in a thread-safe way; the window reads a snapshot when it draws. A build of one block (<c>only</c>) touches only that block and what it needs.
/// </summary>
public sealed class BlockBuildStates
{
    private readonly ConcurrentDictionary<string, (string State, double Fraction)> live = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Status, string? Message)> results = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> fileChanged = new(StringComparer.Ordinal);   // H9: blocks whose file changed after their build
    private volatile bool running;
    private string builtText = string.Empty;
    private long version;

    /// <summary>Gets a number that changes with every report, so the window redraws only when something changed.</summary>
    public long Version => Interlocked.Read(ref version);

    /// <summary>Gets whether a build runs.</summary>
    public bool Running => running;

    /// <summary>A build of this text starts: what is known of an older build goes.</summary>
    /// <param name="text">The text that is built.</param>
    public void Start(string text)
    {
        live.Clear();
        results.Clear();
        fileChanged.Clear();
        builtText = text ?? string.Empty;
        running = true;
        Interlocked.Increment(ref version);
    }

    /// <summary>The engine says how far a block is (any thread).</summary>
    /// <param name="block">The block.</param>
    /// <param name="state">queued or running.</param>
    /// <param name="fraction">0 to 1.</param>
    public void Report(string block, string state, double fraction)
    {
        live[block] = (state, Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1));
        Interlocked.Increment(ref version);
    }

    /// <summary>The engine says a block is done, with its status (any thread).</summary>
    /// <param name="block">The block.</param>
    /// <param name="status">rendered, cached, frozen, deferred, failed, skipped, ...</param>
    /// <param name="message">The message of the engine, or null.</param>
    public void Finish(string block, string status, string? message = null)
    {
        live.TryRemove(block, out _);
        results[block] = (status, message ?? (results.TryGetValue(block, out var known) ? known.Message : null));
        Interlocked.Increment(ref version);
    }

    /// <summary>A file that some blocks read changed on the disk (H9): those blocks show "out of date" until the next build; the others keep their state.</summary>
    /// <param name="blocks">The blocks (<see cref="StaleReaders.Of"/>).</param>
    public void MarkFileChanged(IEnumerable<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        foreach (string block in blocks) fileChanged[block] = 0;
        Interlocked.Increment(ref version);
    }

    /// <summary>The build ended (or stopped): the result of every block, when known.</summary>
    /// <param name="blocks">The results of the report, or null when the build stopped.</param>
    public void End(IReadOnlyList<(string Block, string Status, string? Message)>? blocks)
    {
        if (blocks is not null)
        {
            foreach ((string block, string status, string? message) in blocks) results[block] = (status, message);
        }

        live.Clear();
        running = false;
        Interlocked.Increment(ref version);
    }

    /// <summary>The states of the cards of some blocks, with one comparison of the text for all of them (the board draws from this snapshot).</summary>
    /// <param name="blocks">The blocks.</param>
    /// <param name="currentText">The text of the song now.</param>
    /// <returns>The state of each block that has one to show.</returns>
    public Dictionary<string, CardBuildState> Snapshot(IEnumerable<string> blocks, string currentText)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        bool changed = !string.Equals(builtText, currentText ?? string.Empty, StringComparison.Ordinal);
        Dictionary<string, CardBuildState> shown = new(StringComparer.Ordinal);
        foreach (string block in blocks)
        {
            CardBuildState state = StateOf(block, changed);
            if (state.Kind != CardBuildKind.None) shown[block] = state;
        }

        return shown;
    }

    /// <summary>The state of the card of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="currentText">The text of the song now (a result of another text is stale).</param>
    /// <returns>The state.</returns>
    public CardBuildState StateOf(string block, string currentText) => StateOf(block, !string.Equals(builtText, currentText ?? string.Empty, StringComparison.Ordinal));

    private CardBuildState StateOf(string block, bool textChanged)
    {
        if (running && live.TryGetValue(block, out var now))
        {
            return now.State == "running"
                ? new CardBuildState(CardBuildKind.Running, now.Fraction, now.Fraction > 0 ? $"building {Math.Round(now.Fraction * 100)}%" : "building")
                : new CardBuildState(CardBuildKind.Waiting, 0, "waiting");
        }

        if (!results.TryGetValue(block, out var done)) return new CardBuildState(CardBuildKind.None, 0, string.Empty);
        CardBuildState state = done.Status switch
        {
            "rendered" => new CardBuildState(CardBuildKind.Done, 1, "rendered", done.Message),
            "cached" or "frozen" or "adopted" => new CardBuildState(CardBuildKind.Cached, 1, "cache hit", done.Message),
            "deferred" => new CardBuildState(CardBuildKind.Cached, 1, "recipe only", "This source recipe is rendered when an audio output requests it."),
            "failed" => new CardBuildState(CardBuildKind.Failed, 0, "build failed", done.Message),
            "skipped" => new CardBuildState(CardBuildKind.Blocked, 0, "blocked", done.Message ?? "Blocked by another error."),
            _ => new CardBuildState(CardBuildKind.None, 0, done.Status, done.Message),
        };
        bool changed = !running && textChanged;
        if (changed && state.Kind is CardBuildKind.Done or CardBuildKind.Cached) return state with { Kind = CardBuildKind.Stale, Text = "out of date" };
        bool fileNewer = !running && fileChanged.ContainsKey(block);
        return fileNewer && state.Kind is CardBuildKind.Done or CardBuildKind.Cached
            ? state with { Kind = CardBuildKind.Stale, Text = "out of date", Tip = "A file it reads changed since this build." }
            : state;
    }
}
