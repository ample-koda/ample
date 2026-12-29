using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>One running plugin spoken to with the frames of the Standard: u32 length, u8 kind (1 JSON, 2 audio), payload.</summary>
public sealed class StandardSession(Stream toPlugin, Stream fromPlugin, TimeSpan patience) : IDisposable
{
    private const int MaxJson = 1 << 20;

    // notices (an edit, the size of the window) a call skips before its answer; a plugin that never stops sending them gets the call refused, not waited for
    private const int MaxNoticesPerAnswer = 10_000;

    // a state answer carries the state (up to PluginState.MaxBytes) as base64 inside JSON, and what every knob says; no other JSON frame may be bigger than MaxJson
    private const int MaxStateJson = (((PluginState.MaxBytes + 2) / 3) * 4) + MaxJson;

    /// <summary>The messages a plugin sends between its answers: an edit of its window, the size of the window, the close of the window, a changed state.</summary>
    private const int MaxPumpFrame = 8192 * 8 * 4;

    private readonly SemaphoreSlim readSide = new(1, 1);
    private Channel<(byte Kind, byte[] Payload)>? pump;
    private volatile bool reading;   // a reader has the pipe; the queue of the one before can still be there when nothing was asked since

    private static readonly string[] NoticeTypes = ["stateDirty", "edited", "gui.opened", "gui.size", "gui.closed", "latency"];

    /// <summary>Raised for each notice read while an answer is waited for, in the order they came, once each. Not on the UI thread.</summary>
    public event Action<JsonObject>? Notice;

    /// <summary>Says hello and gives the answer. A program that ended before the hello reached it can have written why: that is read before it is called stopped.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The answer.</returns>
    internal async Task<JsonObject> GreetAsync(CancellationToken cancellationToken)
    {
        JsonObject hello = new() { ["type"] = "hello", ["standard"] = new JsonArray(StandardPlugins.Standard, "0.2"), ["host"] = "AMPLE" };
        try
        {
            await SendAsync(hello, cancellationToken).ConfigureAwait(false);
        }
        catch (AmpleException)
        {
            // what it wrote before it ended is in the pipe already: a program that keeps its output open is not waited for
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(1));
            try
            {
                await ExpectAsync("hello", limit.Token).ConfigureAwait(false);   // throws the better reason; an answer does not make a closed pipe good
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // it wrote nothing: the send says it
            }

            throw;
        }

        return await ExpectAsync("hello", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a message.</summary>
    public async Task SendAsync(JsonObject message, CancellationToken cancellationToken)
    {
        byte[] payload = Encoding.UTF8.GetBytes(message.ToJsonString());
        byte[] frame = new byte[5 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)payload.Length);
        frame[4] = 1;
        payload.CopyTo(frame, 5);
        await Patient(async token =>
        {
            await toPlugin.WriteAsync(frame, token).ConfigureAwait(false);
            await toPlugin.FlushAsync(token).ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends interleaved stereo audio (frame kind 2) to the plugin: the input of an effect, or its key.</summary>
    public async Task SendAudioAsync(float[] samples, int frames, CancellationToken cancellationToken)
    {
        byte[] frame = new byte[5 + (frames * 8)];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)(frames * 8));
        frame[4] = 2;
        for (int i = 0; i < frames * 2; i++) BinaryPrimitives.WriteSingleLittleEndian(frame.AsSpan(5 + (i * 4)), samples[i]);
        await Patient(async token =>
        {
            await toPlugin.WriteAsync(frame, token).ConfigureAwait(false);
            await toPlugin.FlushAsync(token).ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the next frame whatever it is, for a plugin that speaks without being asked (its window). Null at the end of the pipe.</summary>
    public async Task<(byte Kind, JsonObject? Message)?> ReadAnyAsync(CancellationToken cancellationToken)
    {
        byte[] head = new byte[5];
        if (await fromPlugin.ReadAtLeastAsync(head, 5, false, cancellationToken).ConfigureAwait(false) < 5) return null;
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (length > MaxStateJson) throw Broken("it sent a frame that is too big");
        byte[] payload = new byte[length];
        if (await fromPlugin.ReadAtLeastAsync(payload, (int)length, false, cancellationToken).ConfigureAwait(false) < length) return null;
        return (head[4], head[4] == 1 ? Parse(payload) : null);
    }

    /// <summary>Reads a JSON answer of a type.</summary>
    public async Task<JsonObject> ExpectAsync(string type, CancellationToken cancellationToken)
    {
        (byte kind, byte[] payload) = await ReadAsync(type == "state" ? MaxStateJson : MaxJson, cancellationToken).ConfigureAwait(false);
        JsonObject answer = kind == 1 ? Parse(payload) : throw Broken("it sent audio where an answer was expected");
        string? got = answer["type"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
        int skipped = 0;
        while (got is not null && got != type && NoticeTypes.Contains(got))
        {
            if (++skipped > MaxNoticesPerAnswer) throw Broken("it sent too many messages before its answer");
            Notice?.Invoke(answer);
            (kind, payload) = await ReadAsync(type == "state" ? MaxStateJson : MaxJson, cancellationToken).ConfigureAwait(false);
            answer = kind == 1 ? Parse(payload) : throw Broken("it sent audio where an answer was expected");
            got = answer["type"] is JsonValue w && w.TryGetValue(out string? t) ? t : null;
        }

        if (got == "error") throw Broken("it says: " + Said(answer));
        return got == type ? answer : throw Broken($"it sent '{got}' where '{type}' was expected");
    }

    /// <summary>Reads an audio answer of exactly the given frames.</summary>
    public async Task<float[]> AudioAsync(int frames, CancellationToken cancellationToken)
    {
        (byte kind, byte[] payload) = await ReadAsync(Math.Max(MaxJson, frames * 8), cancellationToken).ConfigureAwait(false);
        // a notice the plugin sends without being asked (a plugin can flag its state as changed at any time) is not an answer: skip it
        int skipped = 0;
        while (kind == 1 && Parse(payload) is { } notice && NoticeTypes.Contains(Text(notice)))
        {
            if (++skipped > MaxNoticesPerAnswer) throw Broken("it sent too many messages before its answer");
            Notice?.Invoke(notice);
            (kind, payload) = await ReadAsync(Math.Max(MaxJson, frames * 8), cancellationToken).ConfigureAwait(false);
        }

        if (kind == 1) throw Broken("it says: " + Said(Parse(payload)));
        if (kind != 2 || payload.Length != frames * 8) throw Broken("it sent audio of the wrong size");
        float[] audio = new float[frames * 2];
        for (int i = 0; i < audio.Length; i++)
        {
            float x = BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(i * 4));
            audio[i] = float.IsFinite(x) ? x : 0;
        }

        return audio;
    }

    private static string Text(JsonObject message) => message["type"] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;

    private static string Said(JsonObject answer)
    {
        string text = answer["message"] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : "an error";
        return new string([.. text.Take(300).Select(c => char.IsControl(c) ? ' ' : c)]);
    }

    private static JsonObject Parse(byte[] payload)
    {
        try
        {
            return JsonNode.Parse(payload) as JsonObject ?? throw Broken("it sent a message that is not an object");
        }
        catch (JsonException)
        {
            throw Broken("it sent a message that cannot be read");
        }
    }

    private static AmpleException Broken(string what) => new("AMP5270", "The plugin failed: " + what + ".");

    /// <summary>
    /// Lets one reader own the pipe between calls (a plugin window open in this process speaks without being asked). The reader reads every frame: a notice is raised at once,
    /// anything else waits in a queue that the calls read from instead of the pipe, so there is never a second reader and no frame is lost or read twice. It ends with the
    /// <c>gui.closed</c> notice, or when the pipe ends.
    /// </summary>
    /// <param name="cancellationToken">Cancels the start (not the reading).</param>
    /// <returns>False when a reader is already there.</returns>
    public async Task<bool> StartListeningAsync(CancellationToken cancellationToken)
    {
        await readSide.WaitAsync(cancellationToken).ConfigureAwait(false);   // a call that is reading right now finishes its frame first
        try
        {
            Channel<(byte Kind, byte[] Payload)>? before = Volatile.Read(ref pump);
            if (before is not null && reading) return false;
            Channel<(byte Kind, byte[] Payload)> queue = Channel.CreateUnbounded<(byte Kind, byte[] Payload)>(new UnboundedChannelOptions { SingleWriter = true });
            while (before?.Reader.TryRead(out (byte Kind, byte[] Payload) left) == true) queue.Writer.TryWrite(left);   // an answer nobody took yet
            reading = true;
            Volatile.Write(ref pump, queue);
            PluginAside.Start(() => ListenAsync(queue.Writer), "idle reader");
            return true;
        }
        finally
        {
            readSide.Release();
        }
    }

    private async Task ListenAsync(ChannelWriter<(byte Kind, byte[] Payload)> writer)
    {
        try
        {
            while (true)
            {
                byte[] head = new byte[5];
                if (await fromPlugin.ReadAtLeastAsync(head, 5, false, CancellationToken.None).ConfigureAwait(false) < 5) throw Broken("it stopped");
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(head);
                // a JSON frame may be the answer to state.get (it holds the whole state); the call that takes it checks it against its own limit (ReadAsync)
                if (length > (head[4] == 1 ? MaxStateJson : MaxPumpFrame)) throw Broken("it sent a frame that is too big");
                byte[] payload = new byte[length];
                if (await fromPlugin.ReadAtLeastAsync(payload, (int)length, false, CancellationToken.None).ConfigureAwait(false) < length) throw Broken("it stopped");
                if (head[4] == 1 && Parse(payload) is { } message && NoticeTypes.Contains(Text(message)))
                {
                    if (Text(message) == "gui.closed")
                    {
                        writer.TryComplete();
                        reading = false;   // before it is told: who hears it may open the window again at once
                        Notice?.Invoke(message);
                        return;
                    }

                    Notice?.Invoke(message);
                    continue;
                }

                writer.TryWrite((head[4], payload));
            }
        }
        catch (Exception ex) when (ex is AmpleException or IOException or ObjectDisposedException)
        {
            writer.TryComplete(ex);
            reading = false;
        }
    }

    private async Task<(byte Kind, byte[] Payload)> ReadAsync(int max, CancellationToken cancellationToken)
    {
        while (true)
        {
            Channel<(byte Kind, byte[] Payload)>? queue = Volatile.Read(ref pump);
            if (queue is null)
            {
                await readSide.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (Volatile.Read(ref pump) is null) return await ReadDirectAsync(max, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    readSide.Release();
                }

                continue;
            }

            (byte Kind, byte[] Payload)? frame = await Patient(async token =>
            {
                if (!await queue.Reader.WaitToReadAsync(token).ConfigureAwait(false)) return ((byte, byte[])?)null;
                return queue.Reader.TryRead(out (byte Kind, byte[] Payload) got) ? got : null;
            }, cancellationToken).ConfigureAwait(false);
            if (frame is null)
            {
                // the reader ended and everything it queued was read: the pipe belongs to the calls again
                if (queue.Reader.Completion.IsCompleted) Interlocked.CompareExchange(ref pump, null, queue);
                continue;
            }

            if (frame.Value.Payload.Length > max) throw Broken("it sent a frame that is too big");
            return frame.Value;
        }
    }

    private Task<(byte Kind, byte[] Payload)> ReadDirectAsync(int max, CancellationToken cancellationToken) => Patient(async token =>
    {
        byte[] head = new byte[5];
        if (await fromPlugin.ReadAtLeastAsync(head, 5, false, token).ConfigureAwait(false) < 5) throw Broken("it stopped");
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (length > max) throw Broken("it sent a frame that is too big");
        byte[] payload = new byte[length];
        if (await fromPlugin.ReadAtLeastAsync(payload, (int)length, false, token).ConfigureAwait(false) < length) throw Broken("it stopped");
        return (head[4], payload);
    }, cancellationToken);

    private async Task<T> Patient<T>(Func<CancellationToken, Task<T>> act, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(patience);
        try
        {
            // a pipe read may not watch the token: WaitAsync does
            return await act(limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Broken("it did not answer in time");
        }
        catch (IOException)
        {
            throw Broken("it stopped");
        }
    }

    /// <summary>Ends the gate that serialises the readers; the streams belong to the caller.</summary>
    public void Dispose() => readSide.Dispose();
}

/// <summary>The host of this program: finds the installed plugin of a block and renders with it.</summary>
public sealed class StandardHost(Func<string>? root = null) : IPluginInstrumentHost
{
    private readonly Func<string> root = root ?? (() => StandardPlugins.Root);
    private readonly bool customRoot = root is not null;

    /// <inheritdoc/>
    public IReadOnlyCollection<string> Installed => [.. StandardPlugins.Discover(root()).Plugins.Select(p => p.Id).Distinct()];

    /// <inheritdoc/>
    public PluginSchema? Schema(string id, string requirement) =>
        StandardPlugins.Pick(StandardPlugins.Discover(root()).Plugins, id, requirement) is { } plugin ? PluginCatalog.SchemaOf(plugin) : null;

    /// <summary>
    /// Switches plugins on for a program that is not the Studio, only when the person asked for it (the variable AMPLE_PLUGINS=1): a plugin is a program that
    /// runs with the rights of this one, so a server never does it by itself.
    /// </summary>
    /// <param name="arguments">The command line: never for a public (lite or remix) server.</param>
    public static void InstallWhenAsked(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        bool publicServer = arguments.Any(a => a.Contains("lite", StringComparison.OrdinalIgnoreCase) || a.Contains("remix", StringComparison.OrdinalIgnoreCase));
        if (!publicServer && Environment.GetEnvironmentVariable("AMPLE_PLUGINS") == "1") Install();
    }

    /// <summary>Makes this program able to render plugin blocks.</summary>
    public static void Install()
    {
        PluginInstrumentRenderer.Host ??= new StandardHost();
        PluginLiveInstrument.Install();
        PluginEffectTwins.Install();
        TrackerPluginHosting.Install();
    }

    /// <inheritdoc/>
    public IBlockRenderer RendererFor(BlockNode block) => RendererFor(block, string.Empty);

    /// <inheritdoc/>
    public IBlockRenderer RendererFor(BlockNode block, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(block);
        string id = Value(block, "plugin"), wanted = Value(block, "version");
        IReadOnlyList<InstalledPlugin> plugins = Installable();
        bool legacy = Vst3Host.IsLegacy(block, AmpleVersions.Current);   // a built block is carried to the current version: an older song says it in the line
        (InstalledPlugin? plugin, StoredToolprint? stored, _) = PluginPick.For(plugins, block, projectRoot, legacy);
        if (plugin is null)
        {
            string why = Missing(plugins, id, wanted, legacy);
            return stored is null ? throw new AmpleException("AMP5001", why) : new StoredTakeRenderer(block.Type, stored, "AMP5001: MISSING. " + why);
        }

        if (plugin.Kind != (block.Type == PluginSchema.EffectType ? "effect" : "instrument"))
        {
            throw new AmpleException("AMP5351", $"{plugin.Name} is {(plugin.Kind == "effect" ? "an effect" : "an instrument")}, so it is not a {block.Type} block."
                + (Vst3Host.IsVst3(block) && !legacy
                    ? $" Up to ample 3 AMPLE took VST3 plugins for the other kind: change the block type, or write {Vst3Host.Parameter} {Vst3Host.Legacy} to keep that."
                    : string.Empty));
        }

        if (!PluginApprovals.Current.Allows(plugin))
        {
            string waiting = PluginApprovals.Current.Why(plugin);
            return stored is null ? throw new AmpleException("AMP5006", $"{plugin.Name}: {waiting}") : new StoredTakeRenderer(block.Type, stored, "AMP5006: UNAPPROVED. " + waiting);
        }

        if (PinMismatch(block, plugin) is { } pinned)
        {
            return stored is null ? throw new AmpleException("AMP5008", $"{plugin.Name}: {pinned}") : new StoredTakeRenderer(block.Type, stored, "AMP5008: OUTDATED. " + pinned);
        }

        IBlockRenderer current = block.Type == PluginSchema.EffectType ? new StandardEffectRenderer(plugin) : new StandardRenderer(plugin);
        // the binary is not the one the stored take was made with: the take is kept (OUTDATED) until the person asks for a render with the new one
        return stored is not null && stored.Toolprint != current.ToolprintJson
            ? new StoredTakeRenderer(block.Type, stored, "AMP5001: OUTDATED. " + Outdated(stored, plugin))
            : current;
    }

    /// <inheritdoc/>
    public PluginStatusInfo Status(BlockNode block, string projectRoot, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string id = Value(block, "plugin"), wanted = Value(block, "version");
        IReadOnlyList<InstalledPlugin> plugins = Installable();
        bool legacy = Vst3Host.IsLegacy(block, songVersion);
        (InstalledPlugin? plugin, StoredToolprint? stored, InstalledPlugin? newer) = PluginPick.For(plugins, block, projectRoot, legacy);
        if (plugin is null)
        {
            bool known = plugins.Any(p => p.Id == id);
            return new PluginStatusInfo(known ? "version" : "missing", Missing(plugins, id, wanted, legacy) + (stored is null ? " No take is stored." : " The stored take plays."));
        }

        if (!PluginApprovals.Current.Allows(plugin))
        {
            return new PluginStatusInfo("unapproved", PluginApprovals.Current.Why(plugin) + (stored is null ? " No take is stored." : " The stored take plays."));
        }

        if (PinMismatch(block, plugin) is { } pin)
        {
            return new PluginStatusInfo("outdated", pin + (stored is null ? " No take is stored." : " The stored take is kept."));
        }

        if (stored is not null && stored.Toolprint != (block.Type == PluginSchema.EffectType ? new StandardEffectRenderer(plugin).ToolprintJson : new StandardRenderer(plugin).ToolprintJson))
        {
            return new PluginStatusInfo("outdated", Outdated(stored, plugin));
        }

        if (newer is not null)
        {
            return new PluginStatusInfo("newer", $"Plays with {plugin.Name} {plugin.Version}, which made its take; {newer.Version} is installed too. Render again with this version to change it.");
        }

        PluginRule rule = PluginRules.For(plugin.Id, projectRoot);
        return PluginRules.Notice(rule, ReproCheck.Read(projectRoot, block.Name)) is { } notice ? new PluginStatusInfo("notice", notice) : new PluginStatusInfo("ok", string.Empty);
    }

    /// <summary>Says why the plugin file is not the one the block pins with its hash line, or null when there is no pin or it fits.</summary>
    /// <param name="block">The block.</param>
    /// <param name="plugin">The installed plugin.</param>
    /// <returns>A sentence, or null.</returns>
    public static string? PinMismatch(BlockNode block, InstalledPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(plugin);
        string pinned = Value(block, "hash");
        if (pinned.Length == 0 || plugin.BuiltIn) return null;
        string have = PluginApprovals.HashOf(plugin);
        return string.Equals(pinned, "sha256:" + have, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"The block pins {pinned}, the installed {plugin.Name} {plugin.Version} is sha256:{have}. It is not run; use the pinned file or change the hash line.";
    }

    // why there is no plugin for a block: not installed, or a VST3 file that could not be scanned with the host the block gets
    private static string Missing(IReadOnlyList<InstalledPlugin> plugins, string id, string wanted, bool legacy) =>
        StandardPlugins.Pick(plugins, id, wanted) is null
            ? StandardPlugins.Missing(plugins, id, wanted)
            : $"The plugin '{id}' is on this computer, but it is not scanned for a block with {Vst3Host.Parameter} {(legacy ? Vst3Host.Legacy : Vst3Host.Fixed)}: "
                + "scan the plugin folders again (Settings, Plugins).";

    private static string Outdated(StoredToolprint stored, InstalledPlugin plugin) =>
        $"Made with {stored.Name} {stored.VersionText}, here {plugin.Name} {plugin.Version}. The stored take is kept; render again with this version to change it.";

    // the plugins of the Standard in the folder of this host, and the foreign ones found in the scan folders (only for the default folder)
    private IReadOnlyList<InstalledPlugin> Installable() =>
        [.. StandardPlugins.Discover(root()).Plugins, .. (customRoot ? [] : PluginCatalog.Plugins.Where(p => p.Foreign is not null))];

    /// <summary>What a line of a block says, without quotes ("" when it is not written).</summary>
    public static string Value(BlockNode block, string name) =>
        (block.Parameters.LastOrDefault(p => p.Name == name) ?? FromSettings(block, name))?.Value.Trim().Trim('"') ?? string.Empty;

    // the settings { } section holds the parameters of the plugin; the lines of the block itself (plugin, version, preset ...) are never read from it
    private static Parameter? FromSettings(BlockNode block, string name) =>
        name is "plugin" or "version" or "hash" or Vst3Host.Parameter or "preset" or "settings" or "state" or "tail" or "gain" or "voice"
            ? null
            : block.Sections.FirstOrDefault(s => s.Kind == "settings")?.Parameters.LastOrDefault(p => p.Name == name || "param-" + p.Name == name);
}
