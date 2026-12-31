using System.Diagnostics;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Standard;

/// <summary>One running plugin (a plugin of the Standard, or a glue that hosts a foreign file): started, set up, and asked for blocks of audio.</summary>
public sealed class PluginProcess : IDisposable
{
    private readonly Process process;
    private readonly StandardSession session;
    private bool settles;   // the glue knows "settle"

    private PluginProcess(Process process, StandardSession session, int sampleRate, int latency, int tail, IReadOnlyList<(string Name, string Direction, int Channels)> buses)
    {
        this.process = process;
        this.session = session;
        session.Notice += notice =>
        {
            if (Text(notice, "type") == "latency") Latency = Math.Clamp(Int(notice, "latency"), 0, sampleRate);
        };
        Latency = latency;
        Tail = tail;
        Buses = buses;
    }

    // what runs, with the list that allowed it and the file: taking an approval back ends it
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<PluginProcess, (PluginApprovals List, string Format, string Hash)> Running = new();

    /// <summary>Ends the plugins that a list allowed when they started and does not allow any more.</summary>
    /// <param name="list">The list.</param>
    internal static void EndUnapproved(PluginApprovals list)
    {
        foreach ((PluginProcess running, (PluginApprovals by, string format, string hash)) in Running)
        {
            if (!ReferenceEquals(by, list) || list.Allows(format, hash)) continue;
            try
            {
                running.process.Kill(entireProcessTree: true);   // whoever waits for its answer hears that it stopped
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // it ended by itself
            }
        }
    }

    // from here on taking the approval back ends the plugin; one that was taken back while it started ends now
    private PluginProcess Watched(InstalledPlugin plugin)
    {
        PluginApprovals list = PluginApprovals.Current;
        if (plugin.BuiltIn || list.Everything) return this;
        (string format, string hash) = (PluginApprovals.FormatOf(plugin), PluginApprovals.HashOf(plugin));
        Running[this] = (list, format, hash);
        if (list.Allows(format, hash)) return this;
        Dispose();
        throw new AmpleException("AMP5006", $"{plugin.Name} is not approved on this computer: {list.Why(plugin)}");
    }

    /// <summary>Gets the frames the plugin's output is behind its input; cut from the start of a take. A plugin that plays live can get another one while it runs.</summary>
    public int Latency { get; private set; }

    /// <summary>Gets the frames of tail the plugin says it has (0: it does not say).</summary>
    public int Tail { get; }

    /// <summary>Gets whether the glue opens the plugin's window in this same process (<c>sharedEditor</c> in its hello answer); false: the window needs a process of its own.</summary>
    public bool SharedEditor { get; private init; }

    /// <summary>Gets the buses of the plugin.</summary>
    public IReadOnlyList<(string Name, string Direction, int Channels)> Buses { get; }

    /// <summary>Gets the session, for a caller that talks to the plugin itself.</summary>
    public StandardSession Session => session;

    /// <summary>Starts the plugin and sets it up.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="setup">The set-up: rate, block size, tempo, seed, values by wire key, and the state (null: none).</param>
    /// <param name="patience">How long one answer may take.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The running plugin.</returns>
    public static async Task<PluginProcess> StartAsync(InstalledPlugin plugin, PluginSetup setup, TimeSpan patience, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(setup);
        // native code of another maker: only a file the person approved, read now, and kept as it is until the plugin is loaded (its ready answer)
        using IDisposable? held = PluginApprovals.Current.Hold(plugin);
        ProcessStartInfo info = new(plugin.Program)
        {
            WorkingDirectory = plugin.Folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in plugin.Arguments) info.ArgumentList.Add(argument);
        CleanEnvironment(info);
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new AmpleException("AMP5270", "The plugin did not start.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // a path that is gone, a file without the exec bit: a plugin that cannot start, like one that ends at once (callers catch AmpleException)
            throw new AmpleException("AMP5270", "The plugin did not start (" + plugin.Program + "): " + ex.Message, ex);
        }

        PluginErrorText errors = new(process.StandardError);
        try
        {
            StandardSession session = new(process.StandardInput.BaseStream, process.StandardOutput.BaseStream, patience);
            JsonObject greeting = await session.GreetAsync(cancellationToken).ConfigureAwait(false);
            // a glue that can open the plugin's own window in the process that renders says so; no answer means the window needs a process of its own
            bool shared = greeting["sharedEditor"] is JsonValue sharedValue && sharedValue.TryGetValue(out bool yes) && yes;
            bool settles = greeting["settles"] is JsonValue settlesValue && settlesValue.TryGetValue(out bool can) && can;
            JsonObject values = [];
            foreach ((string key, double value) in setup.Values) values[key] = value;
            JsonObject message = new()
            {
                ["type"] = "setup",
                ["sampleRate"] = setup.SampleRate,
                ["maxFrames"] = setup.MaxFrames,
                ["seed"] = setup.Seed & long.MaxValue,
                ["tempo"] = setup.Tempo,
                ["params"] = values,
            };
            if (setup.Live) message["live"] = true;
            else if (setup.Offline) message["offline"] = true;
            if (setup.Keyed) message["keyed"] = true;
            if (setup.State is { Length: > 0 }) message["state"] = Convert.ToBase64String(setup.State);
            await session.SendAsync(message, cancellationToken).ConfigureAwait(false);
            JsonObject ready = await session.ExpectAsync("ready", cancellationToken).ConfigureAwait(false);
            int latency = Int(ready, "latency"), tail = Int(ready, "tail");
            List<(string, string, int)> buses = [];
            if (ready["buses"] is JsonArray list)
            {
                foreach (JsonNode? node in list.Take(64))
                {
                    if (node is JsonObject b) buses.Add((Text(b, "name"), Text(b, "direction"), Math.Clamp(Int(b, "channels"), 1, 64)));
                }
            }

            int late = Math.Clamp(latency, 0, setup.SampleRate), rings = Math.Clamp(tail, 0, setup.SampleRate * 60);
            return new PluginProcess(process, session, setup.SampleRate, late, rings, buses) { SharedEditor = shared, settles = settles }.Watched(plugin);
        }
        catch (AmpleException failed) when (failed.DiagnosticCode == "AMP5270")
        {
            // a program that ended: add its exit code and what it wrote to the reason (a bad frame before the end is reported too)
            string why = StoppedBecause(process, errors, plugin);
            Kill(process);
            process.Dispose();
            if (why.Length == 0) throw;
            throw new AmpleException("AMP5270", failed.Message.TrimEnd('.') + why + ".", failed);
        }
        catch
        {
            Kill(process);
            process.Dispose();
            throw;
        }
    }

    // what is known when the program ended before it answered: its exit code, what it wrote, and the usual reason for a glue (a missing .NET runtime)
    private static string StoppedBecause(Process process, PluginErrorText errors, InstalledPlugin plugin)
    {
        int? code = null;
        try
        {
            if (process.WaitForExit(1500))
            {
                code = process.ExitCode;
                errors.WaitForEnd(TimeSpan.FromSeconds(1));   // not longer: a child can keep the pipe open
            }
        }
        catch (InvalidOperationException)
        {
            // no exit code to read
        }

        string said = errors.Text;
        if (said.Length > 300) said = said[..300];
        // 0x80008096 and 0x8000809C: the host of .NET found no runtime that fits (for the 32-bit glue: the x86 runtime is not installed)
        bool noRuntime = code is -2147450730 or -2147450724 || said.Contains(".NET", StringComparison.OrdinalIgnoreCase);
        string hint = plugin.Foreign is not null && noRuntime
            ? " The glue needs the .NET runtime of its bitness; build the glue self-contained with tools/build-plugin-glue.ps1."
            : string.Empty;
        return (code is { } c ? $" (exit code {c}" + (said.Length > 0 ? ": " + said : string.Empty) + ")" : said.Length > 0 ? " (" + said + ")" : string.Empty) + hint;
    }

    /// <summary>Renders one block.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="events">The events of the block, at frames inside it.</param>
    /// <param name="input">Interleaved stereo input of an effect, or null.</param>
    /// <param name="key">Interleaved stereo key (sidechain) input, or null.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Interleaved stereo audio.</returns>
    public async Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
    {
        int extra = Math.Min(Math.Max(0, Buses.Count(b => b.Direction == "out") - 1), MaxAux);
        // the plugin sends exactly this many extra output frames, so both sides stay in step whatever the plugin has
        JsonObject message = new() { ["type"] = "process", ["frames"] = frames, ["events"] = events, ["aux"] = extra };
        if (input is not null) message["input"] = true;
        if (key is not null) message["key"] = true;
        await session.SendAsync(message, cancellationToken).ConfigureAwait(false);
        if (input is not null) await session.SendAudioAsync(input, frames, cancellationToken).ConfigureAwait(false);
        if (key is not null) await session.SendAudioAsync(key, frames, cancellationToken).ConfigureAwait(false);
        float[] main = await session.AudioAsync(frames, cancellationToken).ConfigureAwait(false);
        List<float[]> aux = [];
        for (int i = 0; i < extra; i++) aux.Add(await session.AudioAsync(frames, cancellationToken).ConfigureAwait(false));
        LastAux = aux;
        return main;
    }

    /// <summary>Tells the plugin to forget what rings (a seek, a stop). A glue that does not know the message ignores it.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public Task ResetAsync(CancellationToken cancellationToken) => session.SendAsync(new JsonObject { ["type"] = "reset" }, cancellationToken);

    /// <summary>Gives the plugin other values and asks the latency it has with them.</summary>
    /// <param name="given">The values by wire key.</param>
    /// <param name="unplayed">Whether it made no block yet: these are then all its values, instead of the ones it was started with.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The latency in frames, negative when it does not know it now, null when the glue does not know the question.</returns>
    public async Task<int?> SettleAsync(IReadOnlyDictionary<string, double> given, bool unplayed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(given);
        if (!settles) return null;
        JsonObject values = [];
        foreach ((string key, double value) in given) values[key] = value;
        await session.SendAsync(new JsonObject { ["type"] = "settle", ["params"] = values, ["unplayed"] = unplayed }, cancellationToken).ConfigureAwait(false);
        return Int(await session.ExpectAsync("settled", cancellationToken).ConfigureAwait(false), "latency");
    }

    /// <summary>Raised for what the plugin says between its answers (an edit of its window, its size, its close), once each, in order. Not on the audio thread.</summary>
    public event Action<JsonObject>? Notice
    {
        add => session.Notice += value;
        remove => session.Notice -= value;
    }

    /// <summary>Asks the glue to open the plugin's own window in this process (only when <see cref="SharedEditor"/>).</summary>
    /// <param name="title">The title.</param>
    /// <param name="owner">The owner window, or the parent of an embedded window.</param>
    /// <param name="embedded">Whether the window is a child of the owner.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>False when the glue does not do windows here.</returns>
    public async Task<bool> OpenEditorAsync(string title, long owner, bool embedded, CancellationToken cancellationToken)
    {
        if (!SharedEditor) return false;
        await session.StartListeningAsync(cancellationToken).ConfigureAwait(false);   // before the window opens: its first notices are read
        await session.SendAsync(new JsonObject { ["type"] = "gui.open", ["title"] = title, ["owner"] = owner, ["embed"] = embedded ? 1 : 0 }, cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    /// <summary>Closes the window of this process.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public Task CloseEditorAsync(CancellationToken cancellationToken) => session.SendAsync(new JsonObject { ["type"] = "gui.close" }, cancellationToken);

    /// <summary>The most extra output buses that are rendered (out2 to out5).</summary>
    public const int MaxAux = 4;

    /// <summary>Gets the audio of the extra output buses of the last block (interleaved stereo each).</summary>
    public IReadOnlyList<float[]> LastAux { get; private set; } = [];

    /// <summary>Asks the plugin for its state.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The state, or null when the plugin has none.</returns>
    public async Task<byte[]?> GetStateAsync(CancellationToken cancellationToken)
    {
        await session.SendAsync(new JsonObject { ["type"] = "state.get" }, cancellationToken).ConfigureAwait(false);
        JsonObject answer = await session.ExpectAsync("state", cancellationToken).ConfigureAwait(false);
        StateBusy = IsBusy(answer);
        LastValues = ValuesOf(answer);
        LastUntaken = answer["untaken"] is JsonArray keys ? [.. keys.OfType<JsonValue>().Select(k => k.TryGetValue(out string? key) ? key : null).OfType<string>()] : [];
        return PluginState.DecodeFromPlugin(answer["data"] is JsonValue v && v.TryGetValue(out string? text) ? text : null);
    }

    /// <summary>Gives the plugin a value outside a block.</summary>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public Task SetParamAsync(string key, double value, CancellationToken cancellationToken) =>
        session.SendAsync(new JsonObject { ["type"] = "param", ["id"] = key, ["value"] = value }, cancellationToken);

    /// <summary>Gets what every knob said with the last state, by its key; none from a plugin that does not say.</summary>
    public IReadOnlyDictionary<string, double> LastValues { get; private set; } = NoValues;

    /// <summary>Gets the keys whose value the plugin had not taken when it gave its last state.</summary>
    public IReadOnlyCollection<string> LastUntaken { get; private set; } = [];

    private static readonly Dictionary<string, double> NoValues = [];

    /// <summary>The values that came with a state.</summary>
    /// <param name="answer">The answer to state.get.</param>
    /// <returns>The values by key.</returns>
    internal static IReadOnlyDictionary<string, double> ValuesOf(JsonObject answer)
    {
        if (answer["values"] is not JsonObject values) return NoValues;
        Dictionary<string, double> read = new(StringComparer.Ordinal);
        foreach ((string key, JsonNode? node) in values.Take(StandardPlugins.MaxParams))
        {
            if (node is JsonValue v && v.TryGetValue(out double value) && double.IsFinite(value)) read[key] = value;
        }

        return read;
    }

    /// <summary>Gets a value indicating whether the last question for the state found the plugin busy: ask again later.</summary>
    public bool StateBusy { get; private set; }

    /// <summary>Whether an answer to state.get says that the plugin was busy (a menu of it is open).</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>True when the question is asked again later.</returns>
    internal static bool IsBusy(JsonObject answer) => answer["busy"] is JsonValue v && v.TryGetValue(out bool busy) && busy;

    /// <summary>Loads a state into the running plugin. A glue that does not know the message ignores it (and the answer is still true: there is no reply to wait for).</summary>
    /// <param name="state">The state.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>True when it was sent.</returns>
    public async Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        await session.SendAsync(new JsonObject { ["type"] = "state.set", ["data"] = Convert.ToBase64String(state) }, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Ends the plugin politely, then for good.</summary>
    public void Dispose()
    {
        Running.TryRemove(this, out _);
        try
        {
            session.SendAsync(new JsonObject { ["type"] = "end" }, CancellationToken.None).Wait(500);
        }
        catch (Exception ex) when (ex is AggregateException or AmpleException or ObjectDisposedException or IOException)
        {
            // it ended by itself
        }

        Kill(process);
        process.Dispose();
        session.Dispose();
    }

    // a plugin gets what a program needs to start, and nothing that may hold a secret
    private static void CleanEnvironment(ProcessStartInfo info)
    {
        // the places a plugin looks for its own data (user and machine folders) and nothing that can hold a secret
        string[] keep =
        [
            "SystemRoot", "SystemDrive", "windir", "TEMP", "TMP", "PATH", "PATHEXT", "DOTNET_ROOT", "DOTNET_ROOT(x86)", "ProgramFiles", "ProgramFiles(x86)",
            "ProgramW6432", "CommonProgramFiles", "CommonProgramFiles(x86)", "ProgramData", "ALLUSERSPROFILE", "PUBLIC", "APPDATA", "LOCALAPPDATA", "USERPROFILE",
            "HOMEDRIVE", "HOMEPATH", "USERNAME", "COMPUTERNAME", "OS", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS", "HOME", "LANG",
        ];
        Dictionary<string, string?> kept = keep.Where(info.Environment.ContainsKey).ToDictionary(k => k, k => info.Environment[k]);
        info.Environment.Clear();
        foreach ((string key, string? value) in kept) info.Environment[key] = value;
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.WaitForExit(1000)) process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // it ended by itself
        }
    }

    private static int Int(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out int i) ? i : 0;

    private static string Text(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;
}

/// <summary>What a plugin is set up with.</summary>
/// <param name="SampleRate">The rate.</param>
/// <param name="MaxFrames">The most frames of one block.</param>
/// <param name="Tempo">Beats per minute.</param>
/// <param name="Seed">The seed of the block.</param>
/// <param name="Values">The values by the key the plugin knows them by.</param>
/// <param name="State">The state to load first, or null.</param>
public sealed record PluginSetup(int SampleRate, int MaxFrames, double Tempo, ulong Seed, IReadOnlyDictionary<string, double> Values, byte[]? State)
{
    /// <summary>Gets a value indicating whether the plugin plays live: a plugin may then take less work for its sound than in a build, where it takes the time it needs.</summary>
    public bool Live { get; init; }

    /// <summary>Gets a value indicating whether a CLAP plugin is told that it renders a build (<see cref="Ample.Language.ClapRender"/>); another format needs no word for it.</summary>
    public bool Offline { get; init; }

    /// <summary>Gets a value indicating whether a key is connected: the input for it is off in a VST3 plugin that gets none.</summary>
    public bool Keyed { get; init; }
}
