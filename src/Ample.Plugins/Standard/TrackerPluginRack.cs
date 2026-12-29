using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;
using AudioRack = Ample.Audio.Tracker.TrackerPluginRack;

namespace Ample.Plugins.Standard;

/// <summary>A plugin that was found for a slot of a tracker module.</summary>
/// <param name="Need">What the module asks for.</param>
/// <param name="Line">What the block says about the slot, or null.</param>
/// <param name="Plugin">The installed plugin, or null.</param>
/// <param name="Why">Why it cannot run, or empty.</param>
internal sealed record TrackerPluginMatch(TrackerPluginNeed Need, TrackerPluginLine? Line, InstalledPlugin? Plugin, string Why)
{
    /// <summary>Gets whether the block names the plugin itself (<c>plugin N { id }</c>).</summary>
    public bool Mapped => Line is { Id.Length: > 0 };

    /// <summary>Gets the name under which a project keeps which plugin a take was made with. The same on a computer that does not have the plugin.</summary>
    public string Key => Mapped ? "tracker." + Line!.Id : FormattableString.Invariant($"tracker.{Need.Format}.{Need.UniqueId:x8}");
}

/// <summary>
/// The plugins of tracker modules: finds the installed plugin of a slot, and starts the approved ones for a render. A module never names a program to run, it only gives the
/// number of a plugin; what runs is a plugin this computer has and its owner approved.
/// </summary>
internal sealed class TrackerPluginHosting(
    Func<IReadOnlyList<InstalledPlugin>> installed, Func<InstalledPlugin, PluginSetup, CancellationToken, IPluginEffectBlocks> start)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>Makes this program able to play the plugins of tracker modules.</summary>
    public static void Install()
    {
        TrackerPluginHosting hosting = new(
            () => PluginCatalog.Plugins, (plugin, setup, token) => new ProcessBlocks(PluginProcess.StartAsync(plugin, setup, Patience, token).GetAwaiter().GetResult()));
        TrackerPluginHost.Look = hosting.Look;
        TrackerPluginHost.Open = hosting.Open;
    }

    /// <summary>The plugin of every slot. It starts none: it reads the list of installed plugins, the files of the ones it finds, and the list of approvals.</summary>
    /// <param name="request">What the tracker asks.</param>
    /// <returns>The slots in their order.</returns>
    public IReadOnlyList<TrackerPluginMatch> Match(TrackerPluginRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        IReadOnlyList<InstalledPlugin> all = [.. installed().Where(p => !p.BuiltIn)];
        return [.. request.Needs.Select(need => Match(need, request.Lines.LastOrDefault(l => l.Slot == need.Slot), all))];
    }

    /// <summary>What is known without starting a plugin: the identity of the slots for the key of a take, and what is missing.</summary>
    /// <param name="request">What the tracker asks.</param>
    /// <returns>The facts.</returns>
    public TrackerPluginFacts Look(TrackerPluginRequest request)
    {
        StringBuilder identity = new();
        List<string> missing = [];
        foreach (TrackerPluginMatch match in Match(request))
        {
            string print = match.Why.Length == 0 ? PluginRender.Toolprint(match.Plugin!) : "none";
            if (match.Why.Length > 0)
            {
                missing.Add(match.Why);
                // the take that was made where the plugin is stands in here, as for a plugin block: with its key it is found, and a block that changed says what is missing
                if (!request.Silent && PluginToolprints.Read(request.ProjectRoot, match.Key) is { } stored) print = stored.Toolprint;
            }

            identity.Append(CultureInfo.InvariantCulture, $"{match.Need.Slot}={print};{match.Line?.State};{match.Line?.Mix}\n");
        }

        return new TrackerPluginFacts(identity.ToString(), missing);
    }

    /// <summary>Starts the plugins that are here and approved, each with its state.</summary>
    /// <param name="request">What the tracker asks.</param>
    /// <param name="token">Ends the wait for the plugins.</param>
    /// <returns>The running plugins.</returns>
    /// <exception cref="AmpleException">AMP5812: a plugin did not start, in a build. Live play goes on without it.</exception>
    public AudioRack Open(TrackerPluginRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        TrackerPluginClock clock = new(request.Module, request.Plan, request.SampleRate, token);
        TrackerPluginSlots slots = new(request, clock, token);
        try
        {
            foreach (TrackerPluginMatch match in Match(request))
            {
                if (match.Why.Length > 0) continue;   // it was said before this call: the block stops, or the slot is silent
                byte[]? state = StateOf(request.ProjectRoot, request.Module, match);
                PluginSetup setup = new(request.SampleRate, TrackerPluginSlots.Quantum, clock.FirstTempo, 0UL, new Dictionary<string, double>(StringComparer.Ordinal), state)
                {
                    Live = request.Live,
                    Offline = !request.Live && match.Plugin!.Foreign?.Format == "clap",   // a tracker is ample 4 only
                };
                try
                {
                    slots.Add(match, start(match.Plugin!, setup, token), state);
                }
                catch (AmpleException failed)
                {
                    string sentence = TrackerPluginSlots.Sentence(match.Need.Slot, match.Plugin!.Name, "did not start: " + failed.Message);
                    if (!request.Live) throw new AmpleException("AMP5812", sentence, failed);
                    slots.Say(sentence);
                }
            }
        }
        catch
        {
            slots.Dispose();
            throw;
        }

        return new AudioRack(slots, slots.Dispose) { Watch = slots.Watch, Place = slots.Place };
    }

    /// <summary>The state a slot starts from: the one the block names, else the one in the module when the slot has the plugin the module asks for.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="module">The module.</param>
    /// <param name="match">The slot.</param>
    /// <returns>The state, or null for the plugin's own start.</returns>
    /// <exception cref="AmpleException">AMP5351: the state that the block names is not there or not what its id says.</exception>
    public static byte[]? StateOf(string projectRoot, TrackerModule module, TrackerPluginMatch match)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(match);
        if (match.Line is { State.Length: > 0 } line)
        {
            string at = FormattableString.Invariant($"plugin {match.Need.Slot}: ");
            string hex = PluginState.HexOf(line.State) ?? throw new AmpleException("AMP5351", at + $"'{line.State}' is not a state id (sha256: and 64 hex characters).");
            byte[] bytes = PluginState.FromFile(projectRoot, hex) ?? throw new AmpleException("AMP5351", at + $"the state {hex[..12]}... is not in the project ({AmpleBin.PathOf(hex)}).");
            return PluginState.HexOf(PluginState.IdOf(bytes)) == hex ? bytes : throw new AmpleException("AMP5351", at + $"the state {hex[..12]}... is not what its id says.");
        }

        if (match.Plugin?.Foreign is not { } foreign || !IsAsked(match.Need, match.Plugin)) return null;
        return module.Plugins.FirstOrDefault(p => p.Slot == match.Need.Slot) is { } slot ? TrackerPluginState.ToHostState(slot, BackendOf(foreign.Format), out _) : null;
    }

    /// <summary>Keeps the state that the window of a plugin made: a file of the project for the line <c>state</c> of the section. The module file is not changed.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="plugin">The plugin.</param>
    /// <param name="state">The state.</param>
    /// <returns>What the line says.</returns>
    public static string KeepState(string projectRoot, InstalledPlugin plugin, byte[] state)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return PluginState.WriteFile(projectRoot, state, plugin.Id);
    }

    /// <summary>The word of the core for the format of a plugin file.</summary>
    /// <param name="format">clap, vst3 or legacy.</param>
    /// <returns>clap, vst3 or vst2.</returns>
    public static string BackendOf(string format) => format is "clap" or "vst3" ? format : "vst2";

    /// <summary>The number of a VST2 plugin as a scan writes it: four characters, the high byte first, with _ for one that cannot be shown.</summary>
    /// <param name="id">The number.</param>
    /// <returns>The text.</returns>
    public static string UniqueText(uint id)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, id);
        for (int i = 0; i < 4; i++) bytes[i] = bytes[i] is >= 32 and < 127 ? bytes[i] : (byte)'_';
        return Encoding.ASCII.GetString(bytes);
    }

    private static bool IsAsked(TrackerPluginNeed need, InstalledPlugin plugin) =>
        need.Format == "vst2" && plugin.Foreign is { Format: "legacy" } f && f.UniqueId == UniqueText(need.UniqueId);

    private static TrackerPluginMatch Match(TrackerPluginNeed need, TrackerPluginLine? line, IReadOnlyList<InstalledPlugin> all)
    {
        string wants = line is { Id.Length: > 0 }
            ? FormattableString.Invariant($"Slot {need.Slot} is mapped to the plugin '{line.Id}'")
            : FormattableString.Invariant($"Slot {need.Slot} wants the plugin \"{need.Name}\" ({need.Library}, {need.Format} {need.UniqueId:X8})");
        InstalledPlugin? found = line is { Id.Length: > 0 }
            ? StandardPlugins.Pick(all, line.Id, null)
            : all.Where(p => IsAsked(need, p)).OrderByDescending(p => Version.Parse(p.Version)).ThenBy(p => p.Id, StringComparer.Ordinal).FirstOrDefault();
        // a tracker is ample 4 only: it never gets a VST3 plugin in the way of older songs (Vst3Host)
        if (found?.With(legacy: false) is not { } plugin)
        {
            return new TrackerPluginMatch(need, line, null, wants + (found is null
                ? "; it is not installed on this computer."
                : "; it is on this computer, but AMPLE can only read it in the way that songs up to ample 3 use."));
        }

        return PluginApprovals.Current.Allows(plugin)
            ? new TrackerPluginMatch(need, line, plugin, string.Empty)
            : new TrackerPluginMatch(need, line, plugin, $"{wants}; {plugin.Name}: {PluginApprovals.Current.Why(plugin)}");
    }
}

/// <summary>
/// The tempo and the place in the song that the plugins of a module are told, from the rows of its plan. A plugin reads them once per block; the frames are those of the player.
/// </summary>
internal sealed class TrackerPluginClock
{
    private readonly TrackerRowTime[] rows;
    private readonly double[] beats;
    private readonly int[] rowsPerBeat, rowsPerMeasure;
    private readonly int rate;

    /// <summary>Initializes a new instance of the <see cref="TrackerPluginClock"/> class.</summary>
    /// <param name="module">The module.</param>
    /// <param name="plan">The plan, or null: 120 beats per minute from frame 0.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="token">Ends the walk over the rows.</param>
    public TrackerPluginClock(TrackerModule module, TrackerPlan? plan, int rate, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(module);
        this.rate = rate;
        rows = plan is null ? [] : [.. TrackerTimeline.Rows(plan, token)];
        beats = new double[rows.Length];
        rowsPerBeat = new int[rows.Length];
        rowsPerMeasure = new int[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            TrackerPattern? pattern = rows[i].Pattern >= 0 && rows[i].Pattern < module.Patterns.Length ? module.Patterns[rows[i].Pattern] : null;
            rowsPerBeat[i] = pattern is { RowsPerBeat: > 0 } ? pattern.RowsPerBeat : Math.Max(1, module.Profile.RowsPerBeat);
            rowsPerMeasure[i] = pattern is { RowsPerMeasure: > 0 } ? pattern.RowsPerMeasure : Math.Max(1, module.Profile.RowsPerMeasure);
            if (i > 0) beats[i] = beats[i - 1] + (1.0 / rowsPerBeat[i - 1]);
        }

        FirstTempo = At(0).Tempo;
    }

    /// <summary>Gets the tempo of the first row.</summary>
    public double FirstTempo { get; }

    /// <summary>The place at a frame.</summary>
    /// <param name="frame">The frame of the module.</param>
    /// <returns>Beats per minute, the beats of a bar, and the beats since the start.</returns>
    public (double Tempo, int BeatsPerBar, double Beats) At(long frame)
    {
        if (rows.Length == 0) return (120, 4, frame / (double)rate * 2);
        int low = 0, high = rows.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (rows[middle].Frame <= frame) low = middle;
            else high = middle - 1;
        }

        long length = low + 1 < rows.Length ? rows[low + 1].Frame - rows[low].Frame : low > 0 ? rows[low].Frame - rows[low - 1].Frame : rate / 8;
        length = Math.Max(1, length);
        double tempo = Math.Clamp(60.0 * rate / ((double)length * rowsPerBeat[low]), 1, 2000);
        double place = beats[low] + ((frame - rows[low].Frame) / (double)length / rowsPerBeat[low]);
        return (tempo, Math.Clamp((int)Math.Round(rowsPerMeasure[low] / (double)rowsPerBeat[low]), 1, 32), Math.Max(0, place));
    }

    /// <summary>The message a plugin gets with a block.</summary>
    /// <param name="frame">The first frame of the block.</param>
    /// <returns>The transport event.</returns>
    public JsonObject Event(long frame)
    {
        (double tempo, int beatsPerBar, double place) = At(frame);
        return new JsonObject { ["at"] = 0, ["type"] = "transport", ["tempo"] = tempo, ["num"] = beatsPerBar, ["den"] = 4, ["frame"] = frame, ["beats"] = place, ["playing"] = 1 };
    }
}

/// <summary>
/// The running plugins of one tracker player. Every call waits for the answer of the plugin, so a build is exact in its order; a live player calls it on a thread that may wait
/// (never the audio thread) or plays the take. The core mixes the plugins, bypasses them and applies the dry part; this class only applies the <c>mix</c> of the block.
/// </summary>
internal sealed class TrackerPluginSlots(TrackerPluginRequest request, TrackerPluginClock clock, CancellationToken token) : ITrackerPlugins, IDisposable
{
    /// <summary>The frames of every block.</summary>
    public const int Quantum = 512;

    private const int MostMessage = 4096;
    private readonly Dictionary<int, Slot> slots = [];
    private readonly List<string> said = [];
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(2);   // live: a plugin that gives nothing for this long is given up, as a plugin block's
    private TrackerPluginClock clock = clock;
    private (TrackerModule Module, TrackerPlan Plan)? placed;
    private bool failed;
    private bool closed;

    /// <summary>Gets what a person should know: every sentence once.</summary>
    public IReadOnlyList<string> Said
    {
        get
        {
            lock (said) return [.. said];
        }
    }

    /// <summary>Raised for every new sentence (a plugin that stopped while it played).</summary>
    public event Action<string>? Trouble;

    /// <inheritdoc/>
    public bool Exact => false;

    /// <summary>The sentence about a slot.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="name">The plugin.</param>
    /// <param name="what">What happened.</param>
    /// <returns>The sentence.</returns>
    public static string Sentence(int slot, string name, string what) => FormattableString.Invariant($"Slot {slot}: the plugin {name} {what.TrimEnd('.')}.");

    /// <summary>Puts a running plugin in its slot.</summary>
    /// <param name="match">The slot.</param>
    /// <param name="blocks">The running plugin.</param>
    /// <param name="state">The state it was started with, or null.</param>
    public void Add(TrackerPluginMatch match, IPluginEffectBlocks blocks, byte[]? state = null)
    {
        ArgumentNullException.ThrowIfNull(match);
        slots.Add(match.Need.Slot, new Slot(match, match.Plugin!, blocks, state));
    }

    /// <summary>Tells every sentence to a listener, also the ones from before.</summary>
    /// <param name="listener">Gets each sentence once.</param>
    public void Watch(Action<string> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        string[] before;
        lock (said)
        {
            before = [.. said];
            Trouble += listener;
        }

        foreach (string sentence in before) listener(sentence);
    }

    /// <summary>Puts the next block of every slot at a frame of a plan: the plugins are told the tempo and the beat there.</summary>
    /// <param name="module">The module.</param>
    /// <param name="plan">The plan that is played now.</param>
    /// <param name="frame">The frame of the plan.</param>
    public void Place(TrackerModule module, TrackerPlan plan, long frame)
    {
        if (placed is not { } known || !ReferenceEquals(known.Plan, plan))
        {
            clock = new TrackerPluginClock(module, plan, request.SampleRate, token);
            placed = (module, plan);
        }

        foreach (Slot s in slots.Values) s.Frame = frame;
    }

    /// <summary>Tells a sentence, once.</summary>
    /// <param name="sentence">The sentence.</param>
    public void Say(string sentence)
    {
        lock (said)
        {
            if (said.Contains(sentence)) return;
            said.Add(sentence);
        }

        Trouble?.Invoke(sentence);
    }

    /// <inheritdoc/>
    public bool Has(int slot) => slots.TryGetValue(slot, out Slot? s) && !s.Dead;

    /// <inheritdoc/>
    /// <remarks>What the plugin said when it was scanned (its own flag, category or features), so a build and a live play give the same answer. A slot without a plugin says nothing.</remarks>
    public bool? IsInstrument(int slot) => slots.TryGetValue(slot, out Slot? s) ? s.Plugin.Kind != "effect" : null;

    /// <inheritdoc/>
    public int Latency(int slot) => Has(slot) ? slots[slot].Blocks.Latency : 0;

    /// <inheritdoc/>
    public void Send(int slot, in TrackerPluginEvent e)
    {
        if (!Has(slot)) return;
        Slot s = slots[slot];
        int at = Math.Clamp(e.Frame, 0, Quantum - 1), channel = Math.Clamp(e.Channel, 1, 16) - 1;
        switch (e.Kind)
        {
            case TrackerPluginEventKind.NoteOn:
                s.Events.Add(Event(at, "on", channel, e.A, ("velocity", Math.Clamp(e.B, 1, 127))));
                break;
            case TrackerPluginEventKind.NoteOff:
                s.Events.Add(Event(at, "off", channel, e.A));
                break;
            case TrackerPluginEventKind.Parameter:
                if (e.A < 0 || e.A >= s.Plugin.Params.Count) return;   // the module was made with another version of the plugin, or with another plugin
                PluginParam parameter = s.Plugin.Params[e.A];
                double value = parameter.Min + (Math.Clamp((double)e.Value, 0, 1) * (parameter.Max - parameter.Min));
                s.Events.Add(Parameter(at, parameter, value));
                s.Parameters.Add(e.A);
                break;
            case TrackerPluginEventKind.ProgramChange:
                if (e.B >= 0)
                {
                    s.Events.Add(Event(at, "cc", channel, 0, ("value", (e.B >> 7) & 127)));
                    s.Events.Add(Event(at, "cc", channel, 32, ("value", e.B & 127)));
                }

                s.Events.Add(Event(at, "program", channel, Math.Clamp(e.A, 0, 127)));
                s.Programs.Add(channel);
                break;
            case TrackerPluginEventKind.Bend:
                s.Events.Add(Bend(at, channel, e.A));
                s.Bends.Add(channel);
                break;
            case TrackerPluginEventKind.Controller:
                s.Controllers.Add((channel, e.A & 127));
                s.Events.Add(Event(at, "cc", channel, e.A & 127, ("value", Math.Clamp(e.B, 0, 127))));
                break;
            case TrackerPluginEventKind.RawMidi:
                Raw(s, at, e);
                break;
            default:
                break;   // bypass and the dry part are the core's: it mixes
        }
    }

    /// <inheritdoc/>
    /// <exception cref="AmpleException">AMP5812: the plugin stopped, in a build.</exception>
    public void Process(int slot, ReadOnlySpan<float> inputStereo, Span<float> outputStereo, int frames)
    {
        if (!Has(slot))
        {
            Without(slot, inputStereo, outputStereo);
            return;
        }

        Slot s = slots[slot];
        JsonArray events = [clock.Event(s.Frame)];
        foreach (JsonObject e in s.Events) events.Add(e);
        s.Events.Clear();
        s.Frame += frames;
        bool effect = s.Plugin.Kind == "effect";
        try
        {
            using CancellationTokenSource? patience = Patience();

            // live, a jump puts the plugin back to how it began: what it is before the song changes anything is asked once, and only when the song does
            if (request.Live && !s.Asked && s.Changes)
            {
                s.Asked = true;
                s.Start = s.Blocks.GetStateAsync(patience?.Token ?? token).GetAwaiter().GetResult() ?? s.Start;
            }

            float[] made = s.Blocks.ProcessAsync(frames, events, effect ? inputStereo[..(2 * frames)].ToArray() : null, null, patience?.Token ?? token).GetAwaiter().GetResult();
            Mix(s, effect, inputStereo, made, outputStereo[..(2 * frames)]);
        }
        catch (Exception ex) when (Fails(ex))
        {
            Stopped(s, ex);
            Without(slot, inputStereo, outputStereo);
        }
    }

    /// <inheritdoc/>
    public void Reset(int slot)
    {
        if (!Has(slot)) return;
        Slot s = slots[slot];
        s.Events.Clear();
        s.Message.Clear();
        s.Frame = 0;
        try
        {
            using CancellationTokenSource? patience = Patience();
            s.Blocks.ResetAsync(patience?.Token ?? token).GetAwaiter().GetResult();
            if (s.Asked && s.Changes) Return(s, patience?.Token ?? token);
        }
        catch (Exception ex) when (Fails(ex))
        {
            Stopped(s, ex);
        }
    }

    /// <inheritdoc/>
    /// <remarks>Always null: what a plugin gives is its settings, not the notes that sound and the echoes that ring, so nothing can go on from it exactly.</remarks>
    public byte[]? SaveState(int slot) => null;

    /// <inheritdoc/>
    public bool RestoreState(int slot, byte[] state) => false;

    /// <summary>Stops the plugins. After a build in which all of them played to the end the project remembers which ones they were, so the take is found without them.</summary>
    public void Dispose()
    {
        if (closed) return;
        closed = true;
        foreach (Slot s in slots.Values)
        {
            if (!request.Live && !failed && !token.IsCancellationRequested && s.Frame > 0) Remember(s);
            s.Blocks.Dispose();
        }
    }

    // Back to how the plugin began: a reset ends what rings and leaves the parameters where the song put them. The values of the new place come after this.
    private static void Return(Slot s, CancellationToken token)
    {
        bool whole = s.Start is { } start && s.Blocks.SetStateAsync(start, token).GetAwaiter().GetResult();
        if (!whole)
        {
            foreach (int number in s.Parameters) s.Events.Add(Parameter(0, s.Plugin.Params[number], s.Plugin.Params[number].Default));
            foreach (int channel in s.Programs) s.Events.Add(Event(0, "program", channel, 0));
        }

        foreach ((int channel, int number) in s.Controllers) s.Events.Add(Event(0, "cc", channel, number, ("value", ControllerAtRest(number))));
        foreach (int channel in s.Bends) s.Events.Add(Bend(0, channel, 8192));
        foreach (int channel in s.Pressed) s.Events.Add(new JsonObject { ["at"] = 0, ["type"] = "pressure", ["channel"] = channel, ["value"] = 0.0 });
        s.Forget();
    }

    // the value a controller has before anybody moves it (the General MIDI and RP-015 defaults)
    internal static int ControllerAtRest(int number) => number switch
    {
        7 => 100,
        8 or 10 or (>= 70 and <= 79) => 64,
        11 or (>= 98 and <= 101) => 127,
        _ => 0,
    };

    private static JsonObject Parameter(int at, PluginParam parameter, double value) => new() { ["at"] = at, ["type"] = "param", ["id"] = parameter.WireKey, ["value"] = value };

    private static JsonObject Event(int at, string type, int channel, int note, (string Name, int Value)? more = null)
    {
        JsonObject e = new() { ["at"] = at, ["type"] = type, ["channel"] = channel, ["note"] = note };
        if (more is { } m) e[m.Name] = m.Value;
        return e;
    }

    // 8192 is the middle; the glue makes the same fourteen bits of it again
    private static JsonObject Bend(int at, int channel, int value) =>
        new() { ["at"] = at, ["type"] = "bend", ["channel"] = channel, ["value"] = (Math.Clamp(value, 0, 16383) / 8192.0) - 1 };

    // a message comes in pieces of four bytes; what a plugin has an event for is sent as that event, so it also reaches a format without MIDI
    private static void Raw(Slot s, int at, in TrackerPluginEvent e)
    {
        for (int i = 0; i < Math.Clamp(e.B, 0, 4); i++)
        {
            if (s.Message.Count <= MostMessage) s.Message.Add((byte)(e.A >> (8 * i)));
        }

        if (e.Value < 1) return;
        byte[] m = [.. s.Message];
        s.Message.Clear();
        if (m.Length == 0 || m.Length > MostMessage || m[0] < 0x80) return;
        int channel = m[0] & 15, first = m.Length > 1 ? m[1] & 127 : 0, second = m.Length > 2 ? m[2] & 127 : 0;
        JsonObject? made = (m[0] & 0xF0) switch
        {
            0x80 => Event(at, "off", channel, first),
            0x90 => second == 0 ? Event(at, "off", channel, first) : Event(at, "on", channel, first, ("velocity", second)),
            0xA0 => new JsonObject { ["at"] = at, ["type"] = "poly", ["channel"] = channel, ["note"] = first, ["value"] = second / 127.0 },
            0xB0 => Event(at, "cc", channel, first, ("value", second)),
            0xC0 => Event(at, "program", channel, first),
            0xD0 => new JsonObject { ["at"] = at, ["type"] = "pressure", ["channel"] = channel, ["value"] = first / 127.0 },
            0xE0 => Bend(at, channel, first | (second << 7)),
            _ => m.Length <= 3 || m[^1] == 0xF7 ? new JsonObject { ["at"] = at, ["type"] = "midi", ["id"] = Convert.ToHexString(m) } : null,
        };
        if (made is null) return;
        s.Events.Add(made);
        if ((m[0] & 0xF0) == 0xD0) s.Pressed.Add(channel);
    }

    private static void Mix(Slot s, bool effect, ReadOnlySpan<float> input, float[] made, Span<float> output)
    {
        int mix = Math.Clamp(s.Match.Line?.Mix ?? 10000, 0, 10000);
        if (mix == 10000)
        {
            made.AsSpan(0, output.Length).CopyTo(output);
            return;
        }

        float part = mix / 10000f;
        for (int i = 0; i < output.Length; i++) output[i] = effect ? input[i] + ((made[i] - input[i]) * part) : made[i] * part;
    }

    // a slot without a plugin: an effect lets its sound through, an instrument is silent
    private void Without(int slot, ReadOnlySpan<float> input, Span<float> output)
    {
        if (request.Needs.FirstOrDefault(n => n.Slot == slot) is { IsInstrument: true }) output.Clear();
        else input[..Math.Min(input.Length, output.Length)].CopyTo(output);
    }

    private CancellationTokenSource? Patience()
    {
        if (!request.Live) return null;
        CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(Hang);
        return limit;
    }

    // a build that is ended stays ended; live, a call that is given up is the plugin's fault or the end of the play, and neither may stop the worker
    private bool Fails(Exception e) => e is AmpleException or IOException or ObjectDisposedException or InvalidOperationException || (request.Live && e is OperationCanceledException);

    private void Stopped(Slot s, Exception why)
    {
        s.Dead = true;
        failed = true;
        if (why is OperationCanceledException && token.IsCancellationRequested) return;   // the play ended: nothing is wrong with the plugin
        string what = why is OperationCanceledException ? "gave no sound for 2 seconds" : why.Message;
        string sentence = Sentence(s.Match.Need.Slot, s.Plugin.Name, "stopped while it played: " + what);
        if (!request.Live) throw new AmpleException("AMP5812", sentence, why);
        Say(sentence);
    }

    private void Remember(Slot s) => PluginToolprints.Write(request.ProjectRoot, s.Match.Key, new StoredToolprint(
        s.Plugin.Id, "tracker", s.Plugin.Version, "unverified", PluginRender.Toolprint(s.Plugin), s.Plugin.Name,
        s.Plugin.Foreign?.VersionText is { Length: > 0 } text ? text : s.Plugin.Version));

    private sealed class Slot(TrackerPluginMatch match, InstalledPlugin plugin, IPluginEffectBlocks blocks, byte[]? state)
    {
        public TrackerPluginMatch Match { get; } = match;

        public InstalledPlugin Plugin { get; } = plugin;

        public IPluginEffectBlocks Blocks { get; } = blocks;

        public List<JsonObject> Events { get; } = [];

        public List<byte> Message { get; } = [];

        public long Frame { get; set; }

        public bool Dead { get; set; }

        /// <summary>Gets or sets the state the plugin had before the song changed anything, as far as it is known.</summary>
        public byte[]? Start { get; set; } = state;

        /// <summary>Gets or sets whether the plugin was asked for that state (live only).</summary>
        public bool Asked { get; set; }

        // what the song moved since the plugin was as it began
        public HashSet<int> Parameters { get; } = [];

        public HashSet<int> Programs { get; } = [];

        public HashSet<int> Bends { get; } = [];

        public HashSet<int> Pressed { get; } = [];

        public HashSet<(int Channel, int Number)> Controllers { get; } = [];

        public bool Changes => Parameters.Count + Programs.Count + Bends.Count + Pressed.Count + Controllers.Count > 0;

        public void Forget()
        {
            Parameters.Clear();
            Programs.Clear();
            Bends.Clear();
            Pressed.Clear();
            Controllers.Clear();
        }
    }
}
