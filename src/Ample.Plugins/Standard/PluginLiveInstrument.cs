using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>
/// The live twin of a plugin instrument (Pulse and Fuse): a producer thread runs the glue a little ahead of the audio clock and fills a ring; the audio thread only
/// copies from the ring (and plays silence, counted, when the ring has run dry). It is an audition of the plugin: the take of the block stays the truth.
/// </summary>
public sealed class PluginLiveInstrument : IFloatInstrument, IPlacedInstrument, ILiveParameters, IDisposable, Ample.Audio.Live.ILateNotes, IPluginCounts
{
    private const int Block = 512;
    private const int LeadFrames = 8192;
    internal const int RingFrames = 1 << 16;

    private readonly string name;
    private readonly Func<CancellationToken, IPluginBlocks> open;
    // what is set while this one plays in no session: before its plugin runs, and after it stopped. The session can get a state meanwhile, from the keys or the window, so each value has
    // its place in the order. The copy for the keys has a plugin of its own that gets states; nobody sets a value of that one, it hears them from its follower
    private readonly PluginParamChanges changes = new();
    private readonly object lending = new();
    private PluginLiveSession? lent;   // the session this one plays in, under the lock: it knows whether a value or a state is newer
    private readonly ManualResetEventSlim wake = new(false);
    private readonly List<(int At, bool On, int Note, int Velocity)> events;
    private readonly long length;
    private readonly PluginTimeline? timeline;
    private readonly List<(int At, int Number, int Value)> controllers;
    private readonly float[] ring = new float[RingFrames * 2];
    private readonly ConcurrentQueue<(bool On, int Note, int Velocity)> live = new();
    private readonly CancellationTokenSource stop = new();
    private static int copies;
    private int disposed;
    private readonly HashSet<int> sounding = [];
    private long produced;
    private long position;
    private long noteLatency;
    private int generation;
    private long goTo = -1;   // where the pump begins again: a place of a jump, or -1 for the next lap; written before the generation, as the position is
    private long madeFrom;   // before it the ring holds what was played elsewhere; written before what is made
    private readonly HashSet<int> moved = [];   // the controllers the plugin was told of (the pump only)
    private int underruns;
    private volatile bool failed;
    private PluginRestartSchedule? restartSchedule;
    private string? message;
    private int restarts;
    private int waitTurns;
    private float fadeGain = 1f;   // the audio thread only: 1 plays the plugin, 0 is the end of the fade-out
    private bool floats;
    private readonly PluginBend? bend;   // the bend of the notes, worked out by the pump; null when nothing bends
    private readonly PluginFollower? follower;   // the copy of the keys: what changes in the plugin of the song
    private readonly Dictionary<string, double> followed = new(StringComparer.Ordinal);   // of it, what waits for the next block (the pump only)
    private PluginLead? lead;
    private int keysDevice;   // of the copy of the keys: the frames of a device buffer; 0 for a twin of the song and in Safe mode
    private readonly float[]?[] auxRing = new float[]?[PluginProcess.MaxAux];   // out2 to out5, made at the first block that has them; same index as ring
    private int auxBuses = -1;   // -1 until the plugin has run
    private int auxMisses;
    private int ownerShares;   // the main twins that hold a share of this driver (a reader made it first: the main twin joins it)

    /// <summary>Gets a value indicating whether a main twin owns this driver: only the owner's chain seeks and paces it, a reader never does.</summary>
    internal bool HasOwner => Volatile.Read(ref ownerShares) > 0;

    /// <summary>Counts a main twin that holds a share of this driver: each <see cref="Dispose"/> of a main twin lets go of one.</summary>
    internal void TakeOwnerShare() => Interlocked.Increment(ref ownerShares);

    private PluginLiveInstrument(
        string name, Func<CancellationToken, IPluginBlocks> open, List<(int At, bool On, int Note, int Velocity)> events, long length, PluginLead? adaptive = null,
        PluginTimeline? timeline = null, List<(int At, int Number, int Value)>? controllers = null, PluginFollower? follower = null, PluginBend? bend = null)
    {
        this.follower = follower;
        this.bend = bend;
        lead = adaptive;
        this.timeline = timeline;
        this.controllers = controllers ?? [];
        this.name = name;
        this.open = open;
        this.events = events;
        this.length = length;
        PluginAside.StartLong(() => Supervise(stop.Token), "live plugin " + name, stop.Token);
    }

    /// <summary>Gets the changes of parameters that wait for the next block that is sent (see <see cref="SetParam"/>).</summary>
    internal PluginParamChanges Changes => changes;

    /// <summary>Gets how many extra output buses (out2 and on) the running plugin sends; 0 until the plugin has run (see <see cref="AuxKnown"/>).</summary>
    internal int AuxBuses => Math.Max(0, Volatile.Read(ref auxBuses));

    /// <summary>Gets a value indicating whether the plugin has run, so that <see cref="AuxBuses"/> is what the plugin has.</summary>
    internal bool AuxKnown => Volatile.Read(ref auxBuses) >= 0;

    /// <summary>Gets how many frames a reader of an extra output asked for that were not there (a stopped plugin, a place the ring does not hold).</summary>
    internal int AuxMisses => Volatile.Read(ref auxMisses);

    /// <inheritdoc/>
    bool IPluginCounts.Ended => Volatile.Read(ref disposed) != 0;

    /// <inheritdoc/>
    PluginLiveCount IPluginCounts.CountsOf(string block) => new(block, Underruns, Restarts, AuxMisses, changes.Dropped);

    /// <summary>Gets how many times <see cref="Restart"/> was asked (a test seam).</summary>
    internal int RestartsAsked => Volatile.Read(ref generation);

    /// <summary>Gets the take frames the pump has made so far (a test waits on it).</summary>
    internal long ProducedFrames => Volatile.Read(ref produced);

    /// <summary>Gets the length of the block in frames.</summary>
    internal long Length => length;

    /// <summary>Gets or sets the hub entry that counts the users of this driver (null: nobody shares it).</summary>
    internal PluginLiveInstrumentHub.Entry? Entry { get; set; }

    /// <summary>
    /// Reads frames of an extra output at take frames <paramref name="from"/> and on (stereo, interleaved). A frame the ring does not hold, or any frame while the plugin has
    /// stopped, is silence and counted in <see cref="AuxMisses"/>. The pump alone writes the ring; nothing here runs the plugin or sends notes.
    /// </summary>
    /// <param name="interleaved">Gets two floats per frame.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="bus">0 for out2 to 3 for out5.</param>
    /// <param name="from">The first take frame.</param>
    internal void ReadAux(Span<float> interleaved, int frames, int bus, long from)
    {
        float[]? rings = bus >= 0 && bus < auxRing.Length ? Volatile.Read(ref auxRing[bus]) : null;
        long have = Volatile.Read(ref produced), first = Math.Max(Volatile.Read(ref madeFrom), have - RingFrames + Block);
        int missed = 0;
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            bool there = rings is not null && !failed && frame < have && frame >= first;
            if (there)
            {
                int at = (int)(frame % RingFrames) * 2;
                interleaved[i * 2] = rings![at];
                interleaved[(i * 2) + 1] = rings[at + 1];
            }
            else
            {
                interleaved[i * 2] = 0;
                interleaved[(i * 2) + 1] = 0;
                if (frame < length) missed++;
            }
        }

        if (missed > 0) Interlocked.Add(ref auxMisses, missed);
    }

    /// <summary>Raises the place the pump works ahead of to <paramref name="frame"/> when it is lower, and wakes it: a driver no main twin renders still gets its lead.</summary>
    /// <param name="frame">The take frame a reader has reached.</param>
    internal void Follow(long frame)
    {
        long seen = Volatile.Read(ref position);
        while (frame > seen)
        {
            long was = Interlocked.CompareExchange(ref position, Math.Min(length, frame), seen);
            if (was == seen) break;
            seen = was;
        }

        Wake();
    }

    /// <summary>This twin is the copy of the keys: it follows <see cref="PluginSharedKeys.ShortDelay"/>.</summary>
    /// <param name="deviceBufferFrames">The frames of the device buffer; 0 in Safe mode, which keeps its long buffer.</param>
    internal void PlaysKeys(int deviceBufferFrames)
    {
        Volatile.Write(ref keysDevice, deviceBufferFrames);
        Wake();
    }

    /// <summary>Gets the blocks of lead of the adaptive path, or 0 while the fixed lead is used.</summary>
    internal int LeadBlocks => lead?.Blocks ?? 0;

    /// <summary>Makes a twin over a given transport (tests).</summary>
    /// <param name="name">The plugin name.</param>
    /// <param name="open">Opens the transport on the pump thread.</param>
    /// <param name="events">The notes.</param>
    /// <param name="length">The frames of the block.</param>
    /// <param name="deviceBufferFrames">The frames of the device buffer when the adaptive lead is on from the start, else 0.</param>
    /// <param name="clock">The clock of the adaptive lead.</param>
    /// <param name="timeline">The tempo, meter and song position sent with every block, or null for none.</param>
    /// <param name="controllers">The controller changes of the clip (frame, controller, value), or null.</param>
    /// <param name="follower">What changes in the plugin this one is a copy of, or null.</param>
    /// <param name="bend">The bend of the notes, or null when nothing bends.</param>
    /// <returns>The twin.</returns>
    internal static PluginLiveInstrument Over(
        string name, Func<CancellationToken, IPluginBlocks> open, List<(int At, bool On, int Note, int Velocity)> events, long length,
        int deviceBufferFrames = 0, TimeProvider? clock = null, PluginTimeline? timeline = null, List<(int At, int Number, int Value)>? controllers = null,
        PluginFollower? follower = null, PluginBend? bend = null) =>
        new(
            name, open, events, length, deviceBufferFrames > 0 ? new PluginLead(PluginLead.BlockFor(deviceBufferFrames), clock ?? TimeProvider.System) : null,
            timeline, controllers, follower, bend);

    /// <summary>Queues the new value of a parameter from any thread; the pump sends it as a <c>param</c> event in the next block it sends, in the same plugin process.</summary>
    /// <param name="key">The key the plugin knows the parameter by (the wire key of <see cref="PluginValues"/>).</param>
    /// <param name="value">The value.</param>
    /// <returns>True: the newest value of a parameter is never dropped.</returns>
    public bool SetParam(string key, double value)
    {
        lock (lending)
        {
            if (lent is { } session) session.SetParam(key, value);
            else changes.Write(key, value, PluginLiveSession.NextPlace());
        }

        Wake();
        return true;
    }

    /// <summary>
    /// Switches to the adaptive lead (B3): blocks of 128 or 256 frames, a lead of two to sixteen blocks that grows
    /// after an underrun, and a pump that waits for the audio thread instead of sleeping.
    /// </summary>
    /// <param name="deviceBufferFrames">The frames of one buffer of the output device.</param>
    /// <param name="clock">The clock (null: the system clock).</param>
    public void UseAdaptiveLead(int deviceBufferFrames, TimeProvider? clock = null) =>
        Volatile.Write(ref lead, new PluginLead(PluginLead.BlockFor(deviceBufferFrames), clock ?? TimeProvider.System));

    /// <inheritdoc/>
    public string BlockType => "plugin-instrument";

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position => Volatile.Read(ref position);

    /// <summary>Gets a value indicating whether the take of the block is a float take (ample 3): the ring floats are given as they are.</summary>
    public bool GivesFloat => floats;

    /// <summary>Gets how many times the audio thread found the ring empty.</summary>
    public int Underruns => Volatile.Read(ref underruns);

    /// <summary>Gets a value indicating whether the plugin stopped (it crashed or did not answer): the block is silent live and its take plays.</summary>
    public bool Failed => failed;

    /// <summary>Gets the one line that says why the plugin stopped ("plugin stopped: ..."), or null while it runs.</summary>
    public string? Message => Volatile.Read(ref message);

    /// <summary>Gets how many times the plugin was started again.</summary>
    public int Restarts => Volatile.Read(ref restarts);

    /// <summary>Gets or sets the clock of the restart pauses (a test gives its own; read when the plugin first stops).</summary>
    internal TimeProvider RestartClock { get; set; } = TimeProvider.System;

    /// <summary>Gets how many times the supervisor looked at the clock while the plugin was stopped (a test seam: a test waits for turns, not for time).</summary>
    internal int WaitTurns => Volatile.Read(ref waitTurns);

    /// <summary>Gets how many restarts were planned (a test seam).</summary>
    internal int Planned => restartSchedule?.Attempts ?? 0;

    /// <summary>Makes the twin of a block, or null when the plugin is not here or has no notes to play.</summary>
    /// <param name="plugin">The installed plugin.</param>
    /// <param name="request">What Build would be asked: the notes input, the timing, the seed and the project.</param>
    /// <param name="deviceBufferFrames">The frames of one buffer of the output device when the adaptive lead is wanted, else 0 (the fixed lead).</param>
    /// <returns>The twin.</returns>
    public static PluginLiveInstrument? Create(InstalledPlugin plugin, RenderRequest request, int deviceBufferFrames = 0)
        => Create(plugin, request, deviceBufferFrames, null);

    /// <summary>Makes the twin of a block that borrows a running plugin of the project.</summary>
    /// <param name="plugin">The installed plugin.</param>
    /// <param name="request">What Build would be asked.</param>
    /// <param name="deviceBufferFrames">The frames of one device buffer, or 0 (the fixed lead).</param>
    /// <param name="sessions">The running plugins of the project: the twin borrows the one of its block (the window and an effect twin share it), or null to start its own.</param>
    /// <param name="follower">What changes in the plugin of the song, for the copy of the keys; the twin ends it.</param>
    /// <param name="floats">Whether the take of the block is a float take.</param>
    /// <returns>The twin.</returns>
    internal static PluginLiveInstrument? Create(
        InstalledPlugin plugin, RenderRequest request, int deviceBufferFrames, PluginLiveSessions? sessions, PluginFollower? follower = null, bool floats = false)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(request);
        if (plugin.Kind != "instrument" || !request.Inputs.ContainsKey("notes")) return null;
        int length = checked(request.BarCount * request.SamplesPerBar);
        HashSet<string> written = [];
        Dictionary<string, double> values = PluginValues.Resolve(plugin, name => StandardHost.Value(request.Block, name), null, written);
        byte[]? state = PluginState.Read(request.ProjectRoot, request.Block);
        long made = PluginLiveSession.NextPlace();
        double tempo = request.Span is { } span ? span.Clock.TempoAt(0) : 60.0 * request.SampleRate * request.BeatsPerBar / request.SamplesPerBar;
        Dictionary<string, double> sent = PluginValues.Sent(plugin, values, written, state is not null);
        PluginSetup setup = new(request.SampleRate, Block, tempo, request.Seed & long.MaxValue, sent, state) { Live = true };
        return new PluginLiveInstrument(
            plugin.Id,
            sessions is null
                ? token => new ProcessBlocks(PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), token).GetAwaiter().GetResult())
                : token => Borrow(sessions, plugin, request, setup, sent, made, token),
            NoteEvents.Of(request, length),
            length,
            deviceBufferFrames > 0 ? new PluginLead(PluginLead.BlockFor(deviceBufferFrames), TimeProvider.System) : null,
            PluginTimeline.Of(request),
            PluginExpression.Of(request, length),
            follower,
            PluginBend.Of(request, floats))
        {
            floats = floats,
        };
    }

    // the running plugin of the block, shared with its window and with whoever else plays it
    // (one twin pumps it at a time: the newest, see SessionBlocks); a plugin that already ran has its notes cleared and the values of this
    // twin put on it (a new twin starts a new play)
    private static SessionBlocks Borrow(
        PluginLiveSessions sessions, InstalledPlugin plugin, RenderRequest request, PluginSetup setup, IReadOnlyDictionary<string, double> sent, long since, CancellationToken token)
    {
        bool made = false;
        PluginSessionKey key = PluginSessionKey.OfInstrument(request.ProjectRoot, request.Block.Name, plugin);
        PluginLiveSession session = sessions.Acquire(key, () =>
        {
            made = true;
            return new ProcessBlocks(PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), token).GetAwaiter().GetResult());
        });
        session.Notes.Rate = request.SampleRate;
        SessionBlocks blocks = new(session);   // the claim: from here on this twin is the one that pumps the session, an older one ends
        if (!made)
        {
            session.SongStartsAsync(token).GetAwaiter().GetResult();
            foreach ((string id, double value) in sent) session.SetEarlier(id, value, since);   // they are of when the twin was made
        }

        return blocks;
    }

    /// <summary>The running plugin of a block for whoever comes before the song: the keys, or the window. It is started as the song would start it, and the song takes it over.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="block">The block.</param>
    /// <param name="root">The project.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="seed">The seed the build gives the block.</param>
    /// <param name="token">Cancels the start.</param>
    /// <returns>The session.</returns>
    internal static PluginLiveSession SessionOf(InstalledPlugin plugin, BlockNode block, string root, int rate, double tempo, ulong seed, CancellationToken token)
    {
        long from = PluginLiveSession.NextPlace();
        bool made = false;
        HashSet<string> written = [];
        Dictionary<string, double> values = PluginValues.Resolve(plugin, name => StandardHost.Value(block, name), null, written);
        byte[]? state = PluginState.Read(root, block);
        PluginSetup setup = new(rate, Block, tempo, seed & long.MaxValue, PluginValues.Sent(plugin, values, written, state is not null), state) { Live = true };
        PluginLiveSession session = PluginLiveSessions.For(root).Acquire(
            PluginSessionKey.OfInstrument(root, block.Name, plugin),
            () =>
            {
                made = true;
                return new ProcessBlocks(PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), token).GetAwaiter().GetResult());
            });
        if (made) session.StartedFrom(from);
        session.Notes.Rate = rate;
        return session;
    }

    /// <summary>Gets or sets the frames of one buffer of the output device, when the host knows them (the adaptive lead sizes its blocks from it); 256 until then.</summary>
    public static int DeviceBufferFrames { get; set; } = 256;

    /// <summary>
    /// The device buffer a live twin of a project is made with: the adaptive lead (<see cref="DeviceBufferFrames"/>)
    /// unless the project is in Safe mode (<c>safePluginMode</c>), which keeps the fixed lead of blocks of 512 and
    /// 8192 frames ahead. Read once where the twin is made.
    /// </summary>
    /// <param name="projectRoot">The project folder of the block.</param>
    /// <returns>The frames, or 0 for the fixed lead.</returns>
    internal static int LeadFramesFor(string projectRoot) =>
        Ample.Engine.Modules.ModuleService.ProjectSafePluginModeAt(projectRoot) ? 0 : Math.Max(1, DeviceBufferFrames);

    /// <summary>Installs this twin as the live instrument of plugin blocks in this program.</summary>
    public static void Install()
    {
        StreamingInstruments.Extend(new Dictionary<string, string>
        {
            ["plugin-instrument"] = "plays through the plugin a little ahead of the clock; an audition, the take of the block is the truth",
        });
        StreamingInstruments.ExtendedTwin = MakeTwin;
        StreamingInstruments.ExtendedAuxTwin = MakeAuxTwin;
    }

    // the main twin is the owner of the plugin of its block: readers of out2 to out5 share its driver and never run the plugin themselves
    private static PluginLiveInstrument? MakeTwin(BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string root)
    {
        PluginLiveInstrumentHub.Key? key = KeyOf(block, root, notes, timing);
        // a reader of an extra output made the driver first (the same notes): the main twin is that driver, so the plugin has one pump
        if (key is { } wanted && PluginLiveInstrumentHub.JoinAsOwner(wanted) is { } shared) return shared;
        PluginLiveInstrument? made = MakeDriver(block, template, notes, timing, bars, seed, root);
        if (made is not null && key is { } own)
        {
            made.Entry = PluginLiveInstrumentHub.Register(own, made);
        }

        return made;
    }

    // the reader of one extra output: it joins the driver of the block (made like the main twin when none is there yet) and reads its aux ring
    private static PluginLiveInstrumentAux? MakeAuxTwin(
        BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string root, string output)
    {
        if (PluginLiveEffect.BusOf(output) is not { } bus || bus == 0 || KeyOf(block, root, notes, timing) is not { } key) return null;
        PluginLiveInstrumentHub.Entry? entry = PluginLiveInstrumentHub.Acquire(key, () => MakeDriver(block, template, notes, timing, bars, seed, root));
        if (entry is null) return null;
        if (entry.Driver.AuxKnown && entry.Driver.AuxBuses < bus)
        {
            entry.Release();   // the plugin has no such output: its link plays the take
            return null;
        }

        return new PluginLiveInstrumentAux(entry, bus - 1);
    }

    // the notes are part of the key: a driver made for other notes (the song changed) is not shared with a twin of the new ones
    private static PluginLiveInstrumentHub.Key? KeyOf(BlockNode block, string root, byte[]? notes, StreamTiming timing) =>
        PluginCatalog.Find(block, timing.AmpleVersion, root) is { } plugin
            ? new PluginLiveInstrumentHub.Key(root, block.Name, plugin.PrintName, notes is null ? string.Empty : Convert.ToHexString(SHA256.HashData(notes)))
            : null;

    /// <summary>
    /// The start of the name of a block that runs its own copy of the plugin (no name in a song starts so): the keys play it beside the song. A running plugin has one
    /// twin that pumps it, the newest, so a shared one would leave the song without its part.
    /// </summary>
    public const string OwnCopy = "~";

    /// <summary>The name of a copy of a block, another one each time.</summary>
    /// <param name="block">The name in the song.</param>
    /// <returns>The name.</returns>
    public static string OwnNameOf(string block) =>
        OwnCopy + Interlocked.Increment(ref copies).ToString(System.Globalization.CultureInfo.InvariantCulture) + OwnCopy + block;

    /// <summary>The name in the song of a block that is a copy.</summary>
    /// <param name="copy">The name <see cref="OwnNameOf"/> gave.</param>
    /// <returns>The name.</returns>
    internal static string OriginalOf(string copy) => copy[(copy.IndexOf(OwnCopy, OwnCopy.Length, StringComparison.Ordinal) + OwnCopy.Length)..];

    // the block of the song, also for the copy that the keys play
    private static string OriginalOrOwn(string block) => block.StartsWith(OwnCopy, StringComparison.Ordinal) ? OriginalOf(block) : block;

    // the running plugins a twin of this block borrows from, or null when it starts its own and ends it with itself
    internal static PluginLiveSessions? SessionsFor(string block, string root) =>
        block.StartsWith(OwnCopy, StringComparison.Ordinal) ? null : PluginLiveSessions.For(root);

    private static PluginLiveInstrument? MakeDriver(BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string root)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_PLUGIN_LIVE") == "0" || notes is null) return null;
        InstalledPlugin? plugin = PluginCatalog.Find(block, timing.AmpleVersion, root);
        if (plugin is null) return null;
        int rate = timing.DeviceRate;
        int perBar = rate == timing.SongRate ? timing.SamplesPerBar : (int)((long)timing.SamplesPerBar * rate / timing.SongRate);
        int count = Math.Max(1, bars);
        RenderRequest request = new(
            block, template, rate, perBar, timing.FirstBar, count, new HashSet<int>(Enumerable.Range(timing.FirstBar, count)),
            new Dictionary<string, byte[]> { ["notes"] = notes }, seed, root)
        {
            BeatsPerBar = timing.BeatsPerBar,
            AmpleVersion = timing.AmpleVersion,
        };
        try
        {
            PluginFollower? follower = block.Name.StartsWith(OwnCopy, StringComparison.Ordinal)
                ? PluginFollow.Start(root, OriginalOf(block.Name), PluginFollow.ValuesOf(plugin, block, []), StandardHost.Value(block, "state"))
                : null;
            PluginLiveInstrument? made = null;
            try
            {
                made = Create(plugin, request, LeadFramesFor(root), SessionsFor(block.Name, root), follower, TakePrecision.Makes("plugin-instrument", false, timing.FloatMode));
            }
            finally
            {
                if (made is null) follower?.Dispose();
            }

            if (made is null) return null;
            if (block.Name.StartsWith(OwnCopy, StringComparison.Ordinal)) made.PlaysKeys(LeadFramesFor(root));
            PluginLiveCounts.Add(OriginalOrOwn(block.Name), made);
            return made;
        }
        catch (AmpleException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        long from = Volatile.Read(ref position);
        long have = Volatile.Read(ref produced), first = Math.Max(Volatile.Read(ref madeFrom), have - RingFrames + Block);
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            bool there = frame < have && frame >= first;
            float left = 0, right = 0;
            if (there)
            {
                int at = (int)(frame % RingFrames) * 2;
                left = ring[at];
                right = ring[at + 1];
            }

            // a plugin that stopped is faded out over a few milliseconds (the take of the block plays after it), and faded in when it is back
            if (failed) fadeGain = Math.Max(0f, fadeGain - (1f / PluginLiveEffectCore.CrossfadeFrames));
            else if (fadeGain < 1f) fadeGain = Math.Min(1f, fadeGain + (1f / PluginLiveEffectCore.CrossfadeFrames));
            if (fadeGain < 1f)
            {
                left *= fadeGain;
                right *= fadeGain;
            }

            // a float take read as 16 bits is the step FloatTake.Round gives; the 16-bit take has its own x32767 rounding
            int l = floats ? FloatTake.Round(left) : (int)Math.Clamp(Math.Round(left * 32767), -32768, 32767);
            int r = floats ? FloatTake.Round(right) : (int)Math.Clamp(Math.Round(right * 32767), -32768, 32767);
            if (channels == 1)
            {
                interleaved[i] = (l + r) / 2;
            }
            else
            {
                interleaved[i * channels] = l;
                interleaved[(i * channels) + 1] = r;
                for (int c = 2; c < channels; c++) interleaved[(i * channels) + c] = 0;
            }
        }

        if (from + frames > have && from < length) Interlocked.Increment(ref underruns);
        Volatile.Write(ref position, Math.Min(length, from + frames));
        if (Volatile.Read(ref lead) is not null) Wake();
    }

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        long from = Volatile.Read(ref position);
        long have = Volatile.Read(ref produced), first = Math.Max(Volatile.Read(ref madeFrom), have - RingFrames + Block);
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            bool there = frame < have && frame >= first;
            float left = 0, right = 0;
            if (there)
            {
                int at = (int)(frame % RingFrames) * 2;
                left = ring[at];
                right = ring[at + 1];
            }

            // a plugin that stopped is faded out over a few milliseconds (the take of the block plays after it), and faded in when it is back
            if (failed) fadeGain = Math.Max(0f, fadeGain - (1f / PluginLiveEffectCore.CrossfadeFrames));
            else if (fadeGain < 1f) fadeGain = Math.Min(1f, fadeGain + (1f / PluginLiveEffectCore.CrossfadeFrames));
            if (fadeGain < 1f)
            {
                left *= fadeGain;
                right *= fadeGain;
            }

            if (channels == 1)
            {
                interleaved[i] = (left + right) * 0.5f;
            }
            else
            {
                interleaved[i * channels] = left;
                interleaved[(i * channels) + 1] = right;
                for (int c = 2; c < channels; c++) interleaved[(i * channels) + c] = 0;
            }
        }

        if (from + frames > have && from < length) Interlocked.Increment(ref underruns);
        Volatile.Write(ref position, Math.Min(length, from + frames));
        if (Volatile.Read(ref lead) is not null) Wake();
    }

    /// <inheritdoc/>
    public void Restart()
    {
        Volatile.Write(ref goTo, -1);
        Volatile.Write(ref position, 0);
        Interlocked.Increment(ref generation);
    }

    /// <inheritdoc/>
    public bool BeginAt(long frame)
    {
        long to = Math.Clamp(frame, 0, length);
        Volatile.Write(ref goTo, to);
        Volatile.Write(ref position, to);
        Interlocked.Increment(ref generation);
        Wake();
        return true;
    }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        LiveLog.Add(Volatile.Read(ref position), true, pitch, velocity);
        live.Enqueue((true, pitch, velocity));
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
        LiveLog.Add(Volatile.Read(ref position), false, pitch, 0);
        live.Enqueue((false, pitch, 0));
    }

    /// <summary>Gets the notes played on this instrument, kept as a clip while <see cref="LiveNoteLog.Recording"/> is on.</summary>
    public LiveNoteLog LiveLog { get; } = new();

    /// <summary>Starts or stops keeping the notes played on this instrument; starting forgets an earlier take.</summary>
    /// <param name="on">True to record.</param>
    public void RecordLiveNotes(bool on) => LiveLog.SetRecording(on);

    /// <summary>Gets what was played as the text of a notes parameter, with a key that is still down ended at the heard place.</summary>
    /// <param name="samplesPerBar">The frames of a bar of the song.</param>
    /// <param name="beatsPerBar">The quarter notes in a bar.</param>
    /// <returns>The entries (<c>bar:beat:length:pitch:velocity</c>), empty when nothing was kept.</returns>
    public string LiveClipText(int samplesPerBar, double beatsPerBar) => LiveLog.ClipText(samplesPerBar, beatsPerBar, Volatile.Read(ref position));

    /// <summary>
    /// Gets how many frames the last note that was played came after the key went down: how far ahead of the audio clock the block that holds it was rendered
    /// (the plugin renders ahead into the ring; a live note is heard when the audio clock reaches it). 0 until a note was played.
    /// </summary>
    public long NoteLatencyFrames => Volatile.Read(ref noteLatency);

    /// <summary>Ends the producer and the plugin.</summary>
    public void Dispose()
    {
        // the main twin lets go of its share; the pump ends with the last reader when the readers outlive it
        if (Entry is { } shared)
        {
            int n;
            do
            {
                n = Volatile.Read(ref ownerShares);
                if (n <= 0) return;   // no main share left: a second Dispose is nothing
            }
            while (Interlocked.CompareExchange(ref ownerShares, n - 1, n) != n);
            shared.Release();
            return;
        }

        DisposeNow();
    }

    /// <summary>Ends the pump and the plugin now (the hub calls it when the last user let go).</summary>
    internal void DisposeNow()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;   // a second Dispose is nothing
        follower?.Dispose();
        stop.Cancel();
        Wake();
        stop.Dispose();
        wake.Dispose();
    }

    // the audio thread (or a writer) tells the pump that something changed; after Dispose it is nothing
    private void Wake()
    {
        try
        {
            wake.Set();
        }
        catch (ObjectDisposedException)
        {
            // the twin ended
        }
    }

    // the extra outputs of the last block and how many the plugin has: a process or a borrowed session says so, a plain transport has none
    private static (IReadOnlyList<float[]> Aux, int Buses) AuxOf(IPluginBlocks running) => running switch
    {
        IPluginEffectBlocks e => (e.LastAux, e.AuxBuses),
        SessionBlocks s => (s.LastAux, s.Session.AuxBuses),
        _ => (Array.Empty<float[]>(), 0),
    };

    // runs the plugin; when it stops (a crash, no answer, a value that is not a number) the live signal fades out, the take of the block plays, and the plugin is started
    // again after a growing pause, from the place the clock has reached
    private void Supervise(CancellationToken token)
    {
        long startAt = 0;
        int seen = 0;
        while (!token.IsCancellationRequested)
        {
            Produce(startAt, seen, token);
            if (token.IsCancellationRequested || !failed) return;
            restartSchedule ??= new PluginRestartSchedule(RestartClock);
            restartSchedule.Stopped();
            while (!token.IsCancellationRequested && !restartSchedule.Due)
            {
                Interlocked.Increment(ref waitTurns);
                Thread.Sleep(20);
            }

            // the generation first: a jump after it, also while the program opens, is then seen as one
            seen = Volatile.Read(ref generation);
            startAt = Volatile.Read(ref position);
        }
    }

    // what a plugin that starts in the middle of the song must be told first: a note on for every note still held at this frame (it was on before and not yet off)
    // and the last value of every controller written before it; also the first controller event that is still to come
    private List<JsonObject> StateAt(long frame, int firstEvent, out int firstController)
    {
        Dictionary<int, int> held = [];
        for (int i = 0; i < firstEvent; i++)
        {
            if (events[i].On) held[events[i].Note] = events[i].Velocity;
            else held.Remove(events[i].Note);
        }

        firstController = controllers.FindIndex(c => c.At >= frame);
        if (firstController < 0) firstController = controllers.Count;
        Dictionary<int, int> values = [];
        // a poly pressure belongs to one note and is not a state that carries on: only the controllers are put back
        for (int i = 0; i < firstController; i++)
        {
            if (controllers[i].Number < PluginExpression.PolyBase) values[controllers[i].Number] = controllers[i].Value;
        }
        // one that was moved elsewhere in the song and not yet at this place is at rest here
        foreach (int number in moved) values.TryAdd(number, TrackerPluginSlots.ControllerAtRest(number));
        moved.Clear();
        moved.UnionWith(values.Keys);
        List<JsonObject> told = [];
        foreach ((int number, int value) in values.OrderBy(v => v.Key)) told.Add(PluginExpression.Event(0, number, value));
        foreach ((int note, int velocity) in held.OrderBy(h => h.Key))
        {
            sounding.Add(note);
            told.Add(new JsonObject { ["at"] = 0, ["type"] = "on", ["note"] = note, ["velocity"] = velocity });
        }

        return told;
    }

    // before a jump: the plugin forgets what it plays, so nothing of the old place rings on at the new one. False: it cannot, and its notes are let go one by one. The copy
    // for the keys is never cleared, as a key can be down in it
    private bool Cleared(IPluginBlocks running, CancellationToken token)
    {
        if (follower is not null) return false;
        if (running is SessionBlocks shared) shared.Session.SongStartsAsync(token).GetAwaiter().GetResult();   // a key that is down plays on
        else if (running is IPluginEffectBlocks own) own.ResetAsync(token).GetAwaiter().GetResult();
        else return false;
        return true;
    }

    // what waited goes first, so a value that comes now is not overtaken by an older one
    private void Lend(PluginLiveSession? session)
    {
        lock (lending)
        {
            while (session is not null && changes.TryReadAny(out string key, out double value, out long place)) session.SetEarlier(key, value, place);
            lent = session;
        }
    }

    // seen: the generation from before the plugin opens, which can take seconds
    private void Produce(long startAt, int seen, CancellationToken token)
    {
        IPluginBlocks? current = null;
        try
        {
            using IPluginBlocks running = open(token);
            current = running;
            Lend((running as SessionBlocks)?.Session);
            follower?.Again();
            if (failed)
            {
                // the plugin is back: the live signal fades in again
                restartSchedule?.Started();
                Volatile.Write(ref message, null);
                Interlocked.Increment(ref restarts);
                failed = false;
            }

            int latency = running.Latency, next, heardUnderruns = 0;
            long plugFrame = startAt / Block * Block, validFrom = Math.Max(0, plugFrame - latency);   // before it lies what was never made while the plugin was gone
            // every start sets all of it, also one at the start of the song: after a crash it still stands at the old place
            next = events.FindIndex(e => e.At >= plugFrame);
            if (next < 0) next = events.Count;
            sounding.Clear();
            Volatile.Write(ref madeFrom, validFrom);
            Volatile.Write(ref produced, validFrom);
            bend?.StartAt(validFrom, false);
            List<JsonObject> resend = StateAt(plugFrame, next, out int nextController);

            while (!token.IsCancellationRequested)
            {
                // the fixed path (block 512, a lead of 8192 frames, a sleep of 2 ms) until the adaptive lead is switched on
                PluginLead? adaptive = Volatile.Read(ref lead);
                if (Volatile.Read(ref keysDevice) is > 0 and int device && adaptive is not null && adaptive.IsShort != PluginSharedKeys.ShortDelay)
                {
                    adaptive = PluginLead.OfKeys(device, PluginSharedKeys.ShortDelay, TimeProvider.System);
                    Volatile.Write(ref lead, adaptive);
                }

                int blockNow = adaptive?.BlockFrames ?? Block, ahead = adaptive?.LeadFrames ?? LeadFrames;
                if (adaptive is not null)
                {
                    int now = Underruns;
                    if (now != heardUnderruns)
                    {
                        heardUnderruns = now;
                        adaptive.Underrun();
                    }

                    adaptive.Tick();
                    ahead = adaptive.LeadFrames;
                }

                follower?.Take(running, followed, token);   // also while no key is down: the first key then has the sound of now
                bool restart = seen != Volatile.Read(ref generation);
                JsonArray list = [];
                if (restart)
                {
                    seen = Volatile.Read(ref generation);
                    long to = Volatile.Read(ref goTo), made = Volatile.Read(ref produced);
                    // a jump into what was made ahead already: it is there, and the plugin plays on
                    restart = to < Math.Max(validFrom, made - RingFrames + (2 * Block)) || to >= made;
                    if (restart)
                    {
                        if (to < 0 || !Cleared(running, token)) foreach (int note in sounding) list.Add(new JsonObject { ["at"] = 0, ["type"] = "off", ["note"] = note });
                        sounding.Clear();
                        plugFrame = validFrom = Math.Max(0, to) / Block * Block;
                        next = events.FindIndex(e => e.At >= plugFrame);
                        if (next < 0) next = events.Count;
                        resend = StateAt(plugFrame, next, out nextController);
                        bend?.StartAt(plugFrame, false);
                        Volatile.Write(ref madeFrom, plugFrame);
                        Volatile.Write(ref produced, plugFrame);
                    }
                }

                // keep a lead ahead of the audio clock, and wait when there is enough
                if (Volatile.Read(ref produced) >= Volatile.Read(ref position) + ahead || plugFrame >= length + latency)
                {
                    if (adaptive is null)
                    {
                        Thread.Sleep(2);
                    }
                    else
                    {
                        // wait for the audio thread (every buffer it takes sets the event); reset first, look again, so a buffer taken in between is not lost
                        wake.Reset();
                        if (Volatile.Read(ref produced) >= Volatile.Read(ref position) + ahead || plugFrame >= length + latency) wake.Wait(50, token);
                    }

                    if (list.Count == 0 && live.IsEmpty) continue;
                }

                // the keys had the plugin while the song was paused: the notes the song holds here are said again, and it goes on where its ring ends
                if (running is SessionBlocks shared && shared.Session.SongInAsync(token).GetAwaiter().GetResult() && !restart)
                {
                    plugFrame = validFrom = Volatile.Read(ref produced);
                    bend?.StartAt(plugFrame, true);
                    next = events.FindIndex(e => e.At >= plugFrame);
                    if (next < 0) next = events.Count;
                    sounding.Clear();
                    resend = StateAt(plugFrame, next, out nextController);
                }

                // after a restart in the middle of the song: the notes still held at this place and the controllers as they stand are sent first
                foreach (JsonObject again in resend) list.Add(again);
                resend.Clear();
                foreach ((string key, double value) in followed) list.Add(new JsonObject { ["at"] = 0, ["type"] = "param", ["id"] = key, ["value"] = value });
                followed.Clear();
                while (live.TryDequeue(out (bool On, int Note, int Velocity) played))
                {
                    list.Add(played.On ? new JsonObject { ["at"] = 0, ["type"] = "on", ["note"] = played.Note, ["velocity"] = played.Velocity }
                        : new JsonObject { ["at"] = 0, ["type"] = "off", ["note"] = played.Note });
                    if (played.On)
                    {
                        sounding.Add(played.Note);
                        // heard when the audio clock reaches the frame this block makes audible: the distance is the latency of the note
                        Volatile.Write(ref noteLatency, Math.Max(0, plugFrame - latency - Volatile.Read(ref position)));
                    }
                    else
                    {
                        sounding.Remove(played.Note);
                    }
                }

                // the changes of parameters that wait go in front of the block that is sent now (at frame 0 of it), in the order they came
                while (changes.TryRead(out string key, out double value))
                {
                    list.Add(new JsonObject { ["at"] = 0, ["type"] = "param", ["id"] = key, ["value"] = value });
                }

                for (; next < events.Count && events[next].At < plugFrame + blockNow; next++)
                {
                    (int when, bool on, int note, int velocity) = events[next];
                    JsonObject e = new() { ["at"] = Math.Max(0, (int)(when - plugFrame)), ["type"] = on ? "on" : "off", ["note"] = note };
                    if (on)
                    {
                        e["velocity"] = velocity;
                        sounding.Add(note);
                    }
                    else
                    {
                        sounding.Remove(note);
                    }

                    list.Add(e);
                }

                for (; nextController < controllers.Count && controllers[nextController].At < plugFrame + blockNow; nextController++)
                {
                    (int when, int number, int value) = controllers[nextController];
                    if (number < PluginExpression.PolyBase) moved.Add(number);
                    list.Add(PluginExpression.Event(Math.Max(0, (int)(when - plugFrame)), number, value));
                }

                if (timeline is not null) list.Insert(0, timeline.At(plugFrame));
                float[] audio = running.ProcessAsync(blockNow, list, token).GetAwaiter().GetResult();
                (IReadOnlyList<float[]> aux, int buses) = AuxOf(running);
                buses = Math.Min(buses, PluginProcess.MaxAux);
                Volatile.Write(ref auxBuses, buses);
                for (int bus = 0; bus < buses; bus++) auxRing[bus] ??= new float[RingFrames * 2];
                for (int i = 0; i < blockNow; i++)
                {
                    long take = plugFrame + i - latency;
                    if (take < validFrom) continue;
                    if (bend is not null)
                    {
                        bend.Write(0, take, audio[i * 2], audio[(i * 2) + 1]);
                        for (int bus = 0; bus < buses; bus++)
                        {
                            bool has = bus < aux.Count && aux[bus].Length >= (i * 2) + 2;
                            bend.Write(bus + 1, take, has ? aux[bus][i * 2] : 0f, has ? aux[bus][(i * 2) + 1] : 0f);
                        }

                        continue;
                    }

                    int at = (int)(take % RingFrames) * 2;
                    ring[at] = audio[i * 2];
                    ring[at + 1] = audio[(i * 2) + 1];
                    // the same index as the main ring; a bus the plugin did not send in this block is zeros
                    for (int bus = 0; bus < buses; bus++)
                    {
                        float[] to = auxRing[bus]!;
                        bool sent = bus < aux.Count && aux[bus].Length >= (i * 2) + 2;
                        to[at] = sent ? aux[bus][i * 2] : 0f;
                        to[at + 1] = sent ? aux[bus][(i * 2) + 1] : 0f;
                    }
                }

                plugFrame += blockNow;
                bend?.Move(Volatile.Read(ref position), length, [ring, .. auxRing]);
                if (seen == Volatile.Read(ref generation)) Volatile.Write(ref produced, bend?.Done ?? Math.Max(validFrom, plugFrame - latency));
            }
        }
        catch (Exception ex)
        {
            // the known faults and the unexpected ones alike: the twin is failed (its take plays), the thread never ends in an exception nobody catches
            if (token.IsCancellationRequested) return;
            if (current is SessionBlocks { Retired: true }) return;   // a newer twin pumps the plugin now: this one ends quietly, it did not fail
            Volatile.Write(ref message, ex.Message.StartsWith("plugin stopped:", StringComparison.Ordinal) ? ex.Message : "plugin stopped: " + ex.Message);
            failed = true;
        }
        finally
        {
            Lend(null);
        }
    }
}
