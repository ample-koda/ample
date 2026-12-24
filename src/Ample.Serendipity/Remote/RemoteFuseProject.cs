using System.IO;
using System.Text.Json;
using Ample.Language;
using Ample.Storage.Takes;
using Ample.VisualStudio.Remote;

namespace Ample.Serendipity.Remote;

/// <summary>
/// A project on a remote AMPLE server behind a Fuse chain (W41): a block is built on the server (<c>POST /api/build/text</c> with the text as it is now,
/// <c>only</c> the block and <c>intent bake</c>, so the take is the one a local build makes), its take is read (<c>GET /api/takes/{id}</c>) and its data
/// is downloaded once into a local cache by data id (<c>GET /api/data/{id}</c>, checked by its hash). The twins and the instruments run here.
/// When the server cannot be reached, a block that was built before plays the take it had then and is Stale (<see cref="StaleBlocks"/>); one that was
/// never built here cannot play.
/// </summary>
/// <remarks>
/// The songs and the component files of the server's project come through <see cref="Documents"/> into <see cref="ProjectRoot"/> (a song parses with
/// the server's components). A background ping (<see cref="StartWatch"/>) says when the server goes away or answers again. Not here
/// (plan/pulse/remote-fuse.md): the other files of the server's project (an instrument that reads one plays from its take) and build progress.
/// </remarks>
public sealed class RemoteFuseProject : IFuseProject, IDisposable
{
    /// <summary>The most bytes one take may have (a stereo take of an hour at 44.1 kHz is about 640 MB).</summary>
    public const long DefaultMaxTakeBytes = 2L * 1024 * 1024 * 1024;

    private readonly RemoteClient client;
    private readonly RemoteTakeCache cache;
    private readonly object gate = new();
    private readonly Dictionary<string, string> lastData = new(StringComparer.Ordinal);   // block and port (or output) -> the data id it had last
    private readonly HashSet<string> stale = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> lastBars = new(StringComparer.Ordinal);   // the same key -> the bars the server gave with it
    private readonly CancellationTokenSource watch = new();
    private readonly Ample.Engine.Modules.LiveProjectSettings settings;   // of the mirror, as its project file has them now
    private bool reachable = true;
    private int watching;
    private int pingRounds;
    private Task watchLoop = Task.CompletedTask;

    /// <summary>For tests: the background ping loop; it is finished once no ping can follow (after <see cref="Dispose"/>).</summary>
    internal Task WatchLoop => Volatile.Read(ref watchLoop);

    /// <summary>For tests: how many pings have been answered or refused (each one ends here, also when the state did not change).</summary>
    internal int PingRounds => Volatile.Read(ref pingRounds);

    /// <summary>Initializes a new instance of the <see cref="RemoteFuseProject"/> class.</summary>
    /// <param name="client">The signed-in client of the server (its address and credential come from the person's own settings, never a project).</param>
    /// <param name="spec">The templates.</param>
    /// <param name="cacheFolder">The local folder of the takes.</param>
    /// <param name="maxTakeBytes">The most bytes one take may have.</param>
    /// <param name="maxCacheBytes">The most bytes all takes in the cache may have together (finding 66).</param>
    public RemoteFuseProject(
        RemoteClient client, SpecData spec, string cacheFolder, long maxTakeBytes = DefaultMaxTakeBytes, long maxCacheBytes = RemoteTakeCache.DefaultMaxTotalBytes)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(spec);
        this.client = client;
        Spec = spec;
        cache = new RemoteTakeCache(Path.Combine(cacheFolder, "data"), maxTakeBytes, maxCacheBytes);
        ProjectRoot = Path.GetFullPath(Path.Combine(cacheFolder, "files"));   // the songs and component files fetched from the server, nothing else
        settings = new Ample.Engine.Modules.LiveProjectSettings(ProjectRoot, () => null);
        Directory.CreateDirectory(ProjectRoot);
        Documents = new RemoteDocuments(client, ProjectRoot);
    }

    /// <summary>Says one line for the log each time the server goes away or answers again (the background ping).</summary>
    public event Action<string>? Logged;

    /// <summary>Gets the songs and the text files of the server's project (the document source of the Studio).</summary>
    public RemoteDocuments Documents { get; }

    /// <summary>Says whether the server can be reached, each time that changes (true: it answered again).</summary>
    public event Action<bool>? ReachableChanged;

    /// <inheritdoc/>
    public string ProjectRoot { get; }

    /// <inheritdoc/>
    public SpecData Spec { get; }

    /// <summary>Gets whether the server answered the last request.</summary>
    public bool Reachable
    {
        get
        {
            lock (gate) return reachable;
        }
    }

    /// <inheritdoc/>
    public IReadOnlySet<string> StaleBlocks
    {
        get
        {
            lock (gate) return new HashSet<string>(stale, StringComparer.Ordinal);
        }
    }

    /// <summary>Gets the cache of takes.</summary>
    public RemoteTakeCache Cache => cache;

    /// <inheritdoc/>
    /// <remarks>The components the song can see are read from the component files fetched into <see cref="ProjectRoot"/>
    /// (<see cref="RemoteDocuments.FetchComponentsAsync"/>), with no library of this machine: the server's project decides. Its limits,
    /// capabilities, strict ... are in the project file of the mirror (<see cref="RemoteDocuments.FetchSettingsAsync"/>).</remarks>
    public AmpleDocument Parse(string text)
    {
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.ForProject(
            ProjectRoot, () => null, null, settings.Read());
        return Parser.Parse(text, Spec, modules.WrittenOptions(text, Spec));
    }

    /// <summary>Starts the background ping: every <paramref name="every"/> the server is asked whether it is there (<c>GET /api/ping</c>). When it does
    /// not answer, every block that was built is Stale and <see cref="ReachableChanged"/> says false; when it answers again, it says true (the host then
    /// makes the tree again, which makes the blocks fresh). One line is logged per change, never one per ping.</summary>
    /// <param name="every">The time between two pings (a few seconds).</param>
    public void StartWatch(TimeSpan every)
    {
        if (Interlocked.Exchange(ref watching, 1) == 1) return;
        CancellationToken stop = watch.Token;
        Volatile.Write(ref watchLoop, Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(every, stop).ConfigureAwait(false);
                    await PingAsync(stop).ConfigureAwait(false);
                }
                catch (Exception ex) when (stop.IsCancellationRequested && ex is OperationCanceledException or ObjectDisposedException)
                {
                    return;   // disconnected
                }
            }
        }));
    }

    /// <summary>Asks the server once whether it is there and changes <see cref="Reachable"/> (and Stale) by the answer.</summary>
    /// <param name="cancellationToken">Stops the ping.</param>
    /// <returns>True when the server answered.</returns>
    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        bool answered;
        try
        {
            _ = await client.GetStringAsync("/api/ping", cancellationToken).ConfigureAwait(false);
            answered = true;
        }
        catch (Exception ex) when (Lost(ex, cancellationToken) || ex is RemoteRequestException)
        {
            answered = false;
        }

        bool changed;
        lock (gate)
        {
            changed = reachable != answered;
            reachable = answered;
            if (!answered)
            {
                foreach (string key in lastData.Keys) stale.Add(key[..key.IndexOf('\n', StringComparison.Ordinal)]);   // nothing can be made again now
            }
        }

        if (changed)
        {
            Logged?.Invoke(answered ? "The server answers again: the chain is made again." : "The server cannot be reached: the blocks play the takes they had (Stale).");
            ReachableChanged?.Invoke(answered);
        }

        Interlocked.Increment(ref pingRounds);
        return answered;
    }

    /// <inheritdoc/>
    public async Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
        string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
    {
        (WaveSource? sound, string message) = await BuildOnServerBlockAsync(text, block, port, cancellationToken).ConfigureAwait(false);
        if (sound is null) run?.Fail(message);
        else
        {
            run?.Note("info", message, block);
            run?.Close();
        }

        return (sound, message);
    }

    private async Task<(WaveSource? Sound, string Message)> BuildOnServerBlockAsync(string text, string block, string? port, CancellationToken cancellationToken)
    {
        string key = block + "\n" + (port ?? string.Empty);
        try
        {
            (IReadOnlyList<TakeDataRef> data, _) = await BuildOnServerAsync(text, block, cancellationToken).ConfigureAwait(false);
            bool main = port is not null && StudioSession.IsMainOutput(Spec, Parse(text), block, port);
            if (StudioSession.PickWave(data, port, main) is not { } pick) return (null, $"{block} has no sound to play (its output is not audio).");
            await FetchAsync(pick.DataId, cancellationToken).ConfigureAwait(false);
            Fresh(block, key, pick.DataId);
            return (new WaveSource(block, pick.DataId), $"Built {block} on the server.");
        }
        catch (Exception ex) when (Lost(ex, cancellationToken))
        {
            return Offline(block, key) is { } old
                ? (new WaveSource(block, old), $"The server cannot be reached: {block} plays the take it had before.")
                : (null, $"The server cannot be reached and {block} was not built here before.");
        }
        catch (Exception ex) when (Refused(ex))
        {
            return (null, $"{block} could not be built on the server: {Says(ex)}");
        }
    }

    /// <inheritdoc/>
    /// <remarks>The bars are the song's bars as the server counts them (its playlist files count), the same number a local build gives.</remarks>
    public async Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
        string songPath, string text, string block, string output, CancellationToken cancellationToken = default)
    {
        string key = block + "\n" + output + "\ndata";
        try
        {
            (IReadOnlyList<TakeDataRef> data, int bars) = await BuildOnServerAsync(text, block, cancellationToken).ConfigureAwait(false);
            if ((data.FirstOrDefault(d => d.Role == output) ?? data.FirstOrDefault()) is not { } pick) return (null, 0, $"{block} has no {output}.");
            await FetchAsync(pick.DataId, cancellationToken).ConfigureAwait(false);
            Fresh(block, key, pick.DataId);
            lock (gate) lastBars[key] = bars;
            return (cache.ReadAll(pick.DataId), bars, string.Empty);
        }
        catch (Exception ex) when (Lost(ex, cancellationToken))
        {
            return Offline(block, key) is { } old
                ? (cache.ReadAll(old), BarsOf(key), string.Empty)
                : (null, 0, $"the server cannot be reached and {block} was not built here before");
        }
        catch (Exception ex) when (Refused(ex))
        {
            return (null, 0, $"{block} could not be built on the server: {Says(ex)}");
        }
    }

    /// <inheritdoc/>
    public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        return cache.Open(source.DataId);
    }

    /// <summary>Stops the ping and releases the client.</summary>
    public void Dispose()
    {
        watch.Cancel();
        watch.Dispose();
        client.Dispose();
    }

    private int BarsOf(string key)
    {
        lock (gate) return lastBars.TryGetValue(key, out int bars) ? bars : 0;
    }

    // the build of one block on the server and the data of its take; the ids are checked before they go into a path or a URL
    private async Task<(IReadOnlyList<TakeDataRef> Data, int Bars)> BuildOnServerAsync(string text, string block, CancellationToken cancellationToken)
    {
        string request = JsonSerializer.Serialize(new { text, only = block, intent = "bake" });
        string built = await client.PostJsonAsync("/api/build/text", request, cancellationToken).ConfigureAwait(false);
        string? takeId = null;
        string status = "not in the song";
        int bars = 0;
        using (JsonDocument report = JsonDocument.Parse(built))
        {
            if (Property(report.RootElement, "songBars") is { ValueKind: JsonValueKind.Number } counted && counted.TryGetInt32(out int n) && n is > 0 and <= 100_000)
            {
                bars = n;
            }

            if (Property(report.RootElement, "blocks") is { ValueKind: JsonValueKind.Array } blocks)
            {
                foreach (JsonElement b in blocks.EnumerateArray())
                {
                    if (Text(b, "block") != block) continue;
                    status = Text(b, "status") ?? "unknown";
                    takeId = Text(b, "takeId");
                }
            }
        }

        if (takeId is null || status == "failed") throw new NotBuiltException($"{block} could not be built ({status}).");
        if (!Takebank.IsId(takeId)) throw new InvalidDataException("The server gave a take id that is not one.");
        string take = await client.GetStringAsync("/api/takes/" + Uri.EscapeDataString(takeId), cancellationToken).ConfigureAwait(false);
        List<TakeDataRef> data = [];
        using JsonDocument read = JsonDocument.Parse(take);
        if (Property(read.RootElement, "take") is { } record && Property(record, "data") is { ValueKind: JsonValueKind.Array } list)
        {
            foreach (JsonElement d in list.EnumerateArray())
            {
                if (Text(d, "role") is { } role && Text(d, "dataId") is { } id && Takebank.IsId(id)) data.Add(new TakeDataRef(role, id));
            }
        }

        return (data, bars);
    }

    private async Task FetchAsync(string dataId, CancellationToken cancellationToken)
    {
        if (cache.Has(dataId)) return;
        using HttpResponseMessage response = await client.SendAsync(
            b => new HttpRequestMessage(HttpMethod.Get, b + "/api/data/" + Uri.EscapeDataString(dataId)), HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new RemoteRequestException((int)response.StatusCode, "the take data could not be read");
        await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await cache.StoreAsync(dataId, body, cancellationToken).ConfigureAwait(false);
    }

    private void Fresh(string block, string key, string dataId)
    {
        bool changed;
        lock (gate)
        {
            lastData[key] = dataId;
            stale.Remove(block);
            changed = !reachable;
            reachable = true;
        }

        if (changed) ReachableChanged?.Invoke(true);
    }

    // the server went away: the data the block had last, when it is still here (the block is then stale)
    private string? Offline(string block, string key)
    {
        bool changed;
        string? old;
        lock (gate)
        {
            old = lastData.TryGetValue(key, out string? id) && cache.Has(id) ? id : null;
            if (old is not null) stale.Add(block);
            changed = reachable;
            reachable = false;
        }

        if (changed) ReachableChanged?.Invoke(false);
        return old;
    }

    // a lost connection (also in the middle of a download); a cancel that was asked for is not one
    private static bool Lost(Exception ex, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested && ex is RemoteConnectionException or HttpRequestException or IOException;

    private static bool Refused(Exception ex) => ex is NotBuiltException or RemoteRequestException or RemoteAuthException or InvalidDataException or JsonException;

    // what the server said, short (a problem body says its message; nothing secret travels in it)
    private static string Says(Exception ex)
    {
        string said = ex.Message;
        if (said.Contains("\"detail\"", StringComparison.Ordinal))
        {
            try
            {
                using JsonDocument problem = JsonDocument.Parse(said[said.IndexOf('{', StringComparison.Ordinal)..]);
                said = Text(problem.RootElement, "detail") ?? said;
            }
            catch (JsonException)
            {
                // keep the text as it is
            }
        }

        return said.Length > 300 ? said[..300] + "…" : said;
    }

    private static JsonElement? Property(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        }

        return null;
    }

    private static string? Text(JsonElement e, string name) => Property(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    // the server answered, but the block has no take (it failed, or it is not in the song)
    private sealed class NotBuiltException(string message) : Exception(message);
}
