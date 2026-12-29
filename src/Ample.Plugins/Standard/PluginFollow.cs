using System.Collections.Concurrent;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>
/// What the keys need to know of the plugin of the song (plan M25). The keys play a copy of it, in a process of its own, because a running plugin has one twin that pumps
/// it. This passes on what changes in the original: a parameter (its window, a knob of the Studio, the text of the song) and its whole state (a preset, a sample that
/// was loaded). It goes one way: nothing here writes to the plugin of the song, only its state is read. While no copy runs, every call is nothing.
/// </summary>
public static class PluginFollow
{
    private static readonly ConcurrentDictionary<(string Root, string Block), PluginFeed> Feeds = new();
    private static readonly object Gate = new();

    /// <summary>Raised with the project, the block and one line when a state could not be copied, and with an empty line when that is over. On any thread.</summary>
    public static event Action<string, string, string>? Said;

    /// <summary>Gets what is wrong with the copy of a block, or an empty text.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block.</param>
    /// <returns>The line.</returns>
    public static string MessageOf(string projectRoot, string block) => Find(projectRoot, block)?.Message ?? string.Empty;

    /// <summary>The block without what a running copy follows: a change of the rest makes the copy again.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song: a VST3 plugin in an older one keeps the old host.</param>
    /// <returns>The block for a comparison; the same one when its plugin is not here.</returns>
    public static BlockNode Fixed(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return PluginCatalog.Find(block, songVersion) is { } plugin ? Fixed(block, plugin) : block;
    }

    /// <summary>The text of the song changed: the copy takes the parameters and the state that differ from the text before.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block as it is now.</param>
    /// <param name="songVersion">The version of the song: a VST3 plugin in an older one keeps the old host.</param>
    public static void Written(string projectRoot, BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (Find(projectRoot, block.Name) is not null && PluginCatalog.Find(block, songVersion, projectRoot) is { } plugin) Written(projectRoot, block, plugin);
    }

    /// <summary>As <see cref="Fixed(BlockNode, int)"/>, for a plugin that is known.</summary>
    /// <param name="block">The block.</param>
    /// <param name="plugin">Its plugin.</param>
    /// <returns>The block for a comparison.</returns>
    internal static BlockNode Fixed(BlockNode block, InstalledPlugin plugin)
    {
        HashSet<string> followed = [.. plugin.Params.Select(p => plugin.LineOf(p.Id))];
        BlockNode rest = block.CopyHeader();
        rest.Blob = null;
        // with a state or without one: a plugin that runs cannot go back to having none
        rest.Parameters.AddRange(block.Parameters.Where(p => !followed.Contains(p.Name)).Select(p => p.Name == "state" ? p with { Value = "kept" } : p));
        return rest;
    }

    /// <summary>As <see cref="Written(string, BlockNode, int)"/>, for a plugin that is known.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block.</param>
    /// <param name="plugin">Its plugin.</param>
    internal static void Written(string projectRoot, BlockNode block, InstalledPlugin plugin)
    {
        if (Find(projectRoot, block.Name) is not { } feed) return;
        try
        {
            HashSet<string> written = [];
            Dictionary<string, double> values = ValuesOf(plugin, block, written);
            byte[]? state = feed.HasState(StandardHost.Value(block, "state")) ? null : PluginState.Read(projectRoot, block);
            feed.Written(values, state, [.. plugin.Params.Where(p => written.Contains(p.Id)).Select(p => p.WireKey)]);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            feed.Say(FollowTrouble.Text, "the song has a value or a state that cannot be read");
        }
    }

    /// <summary>A parameter of the plugin of the song was turned.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block.</param>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value.</param>
    internal static void Turned(string projectRoot, string block, string key, double value)
    {
        Find(projectRoot, block)?.Turned(key, value);
        PluginTurns.Turned(projectRoot, block, key, value);
    }

    /// <summary>The state of the plugin of the song changed: it is read once it is quiet, and the copy loads it.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block.</param>
    /// <param name="read">Asks the plugin that has the state for it.</param>
    internal static void StateChanged(string projectRoot, string block, Func<CancellationToken, Task<byte[]?>> read) => Find(projectRoot, block)?.Dirty(read);

    /// <summary>As the one above, for a plugin with parameters that wait: the state does not hold those.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block.</param>
    /// <param name="read">Asks the plugin for its state and the keys that wait.</param>
    internal static void StateChanged(string projectRoot, string block, Func<CancellationToken, Task<(byte[]? State, IReadOnlySet<string> Waiting)>> read) =>
        Find(projectRoot, block)?.Dirty(read);

    /// <summary>A copy starts to follow a block.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The name of the block in the song.</param>
    /// <param name="values">Every parameter as the copy is set up, by the key of the plugin.</param>
    /// <param name="stateId">The id of the state it is set up with, or an empty text.</param>
    /// <param name="quiet">How long a state must not change before it is read; null for the normal time.</param>
    /// <returns>What the copy reads; dispose it when the copy ends.</returns>
    internal static PluginFollower Start(string projectRoot, string block, IReadOnlyDictionary<string, double> values, string stateId, TimeSpan? quiet = null)
    {
        (string, string) at = At(projectRoot, block);
        PluginFeed feed;
        lock (Gate)
        {
            feed = Feeds.GetOrAdd(at, _ => new PluginFeed(values, stateId, quiet ?? PluginFeed.Quiet, line => Tell(projectRoot, block, line)));
            feed.Copies++;
        }

        // a preset that was chosen just now is in the running plugin and not in the song yet
        if (PluginLiveSessions.FindFor(projectRoot, block) is { StateIsNew: true } running) feed.Dirty(running.StateForKeysAsync);
        return new PluginFollower(feed, () => End(at, feed));
    }

    /// <summary>Every parameter of a block by the key of the plugin.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="block">The block.</param>
    /// <param name="written">Gets the ids of those the block writes.</param>
    /// <returns>The values.</returns>
    internal static Dictionary<string, double> ValuesOf(InstalledPlugin plugin, BlockNode block, HashSet<string> written)
    {
        Dictionary<string, double> values = PluginValues.Resolve(plugin, name => StandardHost.Value(block, name), null, written);
        Dictionary<string, double> byKey = new(StringComparer.Ordinal);
        foreach (PluginParam p in plugin.Params) byKey[p.WireKey] = values[p.Id];
        return byKey;
    }

    private static PluginFeed? Find(string projectRoot, string block) => Feeds.IsEmpty ? null : Feeds.GetValueOrDefault(At(projectRoot, block));

    /// <summary>What a block is known by. As in <see cref="PluginLiveSessions"/>, two spellings of a folder are one project.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block.</param>
    /// <returns>The key.</returns>
    internal static (string Root, string Block) At(string projectRoot, string block) =>
        (Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot)).ToUpperInvariant(), block);

    private static void End((string, string) at, PluginFeed feed)
    {
        lock (Gate)
        {
            if (--feed.Copies > 0) return;
            Feeds.TryRemove(at, out _);
        }

        feed.Stop();
    }

    private static void Tell(string projectRoot, string block, string line)
    {
        Said?.Invoke(projectRoot, block, line);
        if (line.Length > 0) PluginLiveSessions.For(projectRoot).Say(block, line);   // the Build Log
    }
}

/// <summary>What one copy reads of a <see cref="PluginFeed"/>, on the thread that runs its plugin (never the audio thread).</summary>
internal sealed class PluginFollower : IDisposable
{
    private readonly PluginFeed feed;
    private readonly Action end;
    private long taken;
    private int disposed;

    /// <summary>Initializes a new instance of the <see cref="PluginFollower"/> class.</summary>
    /// <param name="feed">What it reads.</param>
    /// <param name="end">Called once when the copy ends.</param>
    public PluginFollower(PluginFeed feed, Action end)
    {
        this.feed = feed;
        this.end = end;
    }

    /// <summary>The plugin of the copy starts, or starts again: it gets everything that changed since it was set up.</summary>
    public void Again() => taken = 0;

    /// <summary>Loads a new state into the copy, also while no key is down, and collects the parameters that go in front of the notes of its next block.</summary>
    /// <param name="running">The plugin of the copy.</param>
    /// <param name="waiting">The parameters that wait, by key: the last value of each.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public void Take(IPluginBlocks running, Dictionary<string, double> waiting, CancellationToken cancellationToken)
    {
        long before = taken;
        IReadOnlyList<(string Key, double Value)> turned = feed.Take(ref taken, out byte[]? state);
        if (state is not null)
        {
            bool loaded = false;
            try
            {
                loaded = running is IPluginEffectBlocks plugin && plugin.SetStateAsync(state, cancellationToken).GetAwaiter().GetResult();
            }
#pragma warning disable CA1031 // a state the plugin does not take leaves the copy as it was; a plugin that ended says so at its next block
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                loaded = false;
            }

            if (loaded) waiting.Clear();   // they are older than the state
            else TakeCovered(before, waiting);
            feed.Say(FollowTrouble.Load, loaded ? string.Empty : "it does not load a state while it runs");
        }

        foreach ((string key, double value) in turned) waiting[key] = value;
    }

    // the state would have brought these
    private void TakeCovered(long since, Dictionary<string, double> waiting)
    {
        foreach ((string key, double value) in feed.Covered(since)) waiting[key] = value;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0) end();
    }
}
