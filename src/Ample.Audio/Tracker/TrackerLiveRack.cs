using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The running plugins of the tracker blocks of one live play (plan/tracker/PRODUCT-ENGINE.md section 9). The one who plays the song owns it and disposes it at a stop or another
/// song; the trees and the tables it makes meanwhile share it, so a jump or an edit starts no second process. Nothing that is made with it is exact: it is never a take, a state
/// or a segment.
/// </summary>
public sealed class TrackerLiveRacks : IDisposable
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, TrackerLiveRack> racks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Key, string Why)> stopped = new(StringComparer.Ordinal);
    private bool closed;

    /// <summary>Raised on a worker when a plugin did not start or stopped: the block and the sentence. The block then plays its take in the next tree.</summary>
    public event Action<string, string>? Stopped;

    /// <summary>Gets what says whether a block may be an approximation (a setting of the person), or null: every block may.</summary>
    public Func<string, bool>? Allows { get; init; }

    /// <summary>Gets the running plugins of the plugin blocks of the song (<c>plugin-instrument</c>, <c>plugin-effect</c>), which quick plays with instead of their takes.</summary>
    public Ample.Audio.Engine.ContinuousRuns Blocks { get; } = new();

    /// <summary>Gets how many blocks have a set of plugins (a test).</summary>
    public int Count
    {
        get
        {
            lock (gate) return racks.Count;
        }
    }

    /// <summary>Why a block plays its take in this play although its plugins are here: one of them stopped.</summary>
    /// <param name="block">The name of the block.</param>
    /// <returns>The reason, or null.</returns>
    public string? WhyTake(string block)
    {
        lock (gate) return stopped.TryGetValue(block, out (string Key, string Why) at) ? at.Why : null;
    }

    /// <summary>
    /// Stops every plugin. A player that still has one plays on without it. Called on the UI thread of the Studio (Stop, another song), so it does not wait: a plugin that does not
    /// end takes more than a second.
    /// </summary>
    public void Dispose()
    {
        TrackerLiveRack[] all;
        lock (gate)
        {
            if (closed) return;
            closed = true;
            all = [.. racks.Values];
            racks.Clear();
        }

        foreach (TrackerLiveRack rack in all) _ = Task.Run(rack.Dispose);
        Blocks.Dispose();
    }

    /// <summary>The plugins of a block; they start in the background. Another plugin, state or mix is another set, and the one before it stops when the new one is played.</summary>
    /// <param name="block">The name of the block.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="prepared">The block.</param>
    /// <returns>The plugins, or null when the block must play its take.</returns>
    internal TrackerLiveRack? Of(string block, string projectRoot, TrackerPrepared prepared)
    {
        string key = TrackerLiveRack.KeyOf(prepared);
        if (Allows?.Invoke(block) == false) return null;
        lock (gate)
        {
            // asked for every twin: what runs is not looked up again
            if (!closed && !stopped.ContainsKey(block) && racks.TryGetValue(block, out TrackerLiveRack? running) && running.Key == key) return running;
        }

        if (TrackerLive.WhyNotLive(projectRoot, prepared.Loaded, prepared.Settings) is not null) return null;
        TrackerLiveRack fresh;
        lock (gate)
        {
            if (closed || (stopped.TryGetValue(block, out (string Key, string Why) no) && no.Key == key)) return null;
            if (racks.TryGetValue(block, out TrackerLiveRack? there) && there.Key == key) return there;
            stopped.Remove(block);
            fresh = new TrackerLiveRack(key, projectRoot, prepared, sentence => Tell(block, key, sentence), there);
            racks[block] = fresh;
        }

        fresh.Start();
        return fresh;
    }

    /// <summary>The plugins that a changed block would have, for a comparison with what plays: it starts none.</summary>
    /// <param name="block">The name of the block.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="prepared">The block.</param>
    /// <returns>The set that runs when it is the same, else one that is never started, or null when the block would play its take.</returns>
    internal TrackerLiveRack? Draft(string block, string projectRoot, TrackerPrepared prepared)
    {
        string key = TrackerLiveRack.KeyOf(prepared);
        lock (gate)
        {
            if (racks.TryGetValue(block, out TrackerLiveRack? there) && there.Key == key) return there;
        }

        return TrackerLive.WhyNotLive(projectRoot, prepared.Loaded, prepared.Settings) is null ? new TrackerLiveRack(key, projectRoot, prepared, static _ => { }, null) : null;
    }

    private void Tell(string block, string key, string sentence)
    {
        lock (gate)
        {
            if (closed || !stopped.TryAdd(block, (key, sentence))) return;   // the first plugin that stops says it
        }

        Stopped?.Invoke(block, sentence);
    }
}

/// <summary>
/// The plugins of one tracker block, shared by the players that follow each other. One player at a time holds them (<see cref="TrackerGrip"/>); the others hear what the plugins gave
/// the holder in the last blocks, so a change of player is not a gap. Only a worker calls it: it waits for the plugins.
/// </summary>
internal sealed class TrackerLiveRack : IDisposable
{
    private const int Quantum = 512;
    private readonly Lock gate = new();
    private readonly string projectRoot;
    private readonly TrackerPrepared prepared;
    private readonly Action<string> tell;
    private readonly CancellationTokenSource stop = new();
    private readonly Dictionary<int, Tape> tapes = [];
    private readonly HashSet<int> instruments;
    private TrackerLiveRack? before;
    private TrackerPluginRack? rack;
    private TrackerGrip? holder;
    private Task? starting;
    private bool closed;
    private int lag;

    public TrackerLiveRack(string key, string projectRoot, TrackerPrepared prepared, Action<string> tell, TrackerLiveRack? before)
    {
        Key = key;
        this.projectRoot = projectRoot;
        this.prepared = prepared;
        this.tell = tell;
        this.before = before;
        Slots = [.. TrackerPluginHost.Needs(prepared.Loaded, prepared.Settings).Select(n => n.Slot)];
        instruments = [.. TrackerPluginHost.Needs(prepared.Loaded, prepared.Settings).Where(n => n.IsInstrument).Select(n => n.Slot)];
    }

    /// <summary>Gets what decides which plugins run and how they start.</summary>
    public string Key { get; }

    /// <summary>Gets the slots that want a plugin of this machine.</summary>
    public IReadOnlyList<int> Slots { get; }

    /// <summary>Gets the frames a player that takes over plays behind the holder first, so that every delay line of the core holds what the plugins gave.</summary>
    public int Lag => Volatile.Read(ref lag);

    /// <summary>The key of the plugins of a block, or empty when it wants none: the slots, what the block says about them, their data in the module, and the rate.</summary>
    /// <param name="prepared">The block.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(TrackerPrepared prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        IReadOnlyList<TrackerPluginNeed> needs = TrackerPluginHost.Needs(prepared.Loaded, prepared.Settings);
        if (needs.Count == 0) return string.Empty;
        StringBuilder key = new();
        key.Append(CultureInfo.InvariantCulture, $"{prepared.Settings.Options.SampleRate} {prepared.Settings.SilentWhenMissing}\n");
        foreach (TrackerPluginNeed need in needs)
        {
            key.Append(CultureInfo.InvariantCulture, $"{need.Slot} {need.Format} {need.UniqueId:x8} {need.IsInstrument}");
            if (prepared.Settings.Plugins.LastOrDefault(p => p.Slot == need.Slot) is { } line) key.Append(CultureInfo.InvariantCulture, $" {line.Id} {line.State} {line.Mix}");
            if (prepared.Loaded.Module.Plugins.FirstOrDefault(p => p.Slot == need.Slot) is { } slot) key.Append(' ').Append(Convert.ToHexString(SHA256.HashData(slot.Data.ToArray())));
            key.Append('\n');
        }

        return key.ToString();
    }

    /// <summary>Starts the plugins on another thread; once.</summary>
    public void Start()
    {
        lock (gate)
        {
            if (closed) return;
            starting ??= Task.Run(Open);
        }
    }

    /// <summary>Waits until the plugins run, or until it is known that they do not.</summary>
    /// <param name="letGo">Whether the one that waits has gone.</param>
    /// <returns>False when it has gone.</returns>
    public bool Wait(Func<bool> letGo)
    {
        Start();
        while (true)
        {
            Task? work;
            lock (gate)
            {
                if (closed) return true;   // stopped: its players go on without plugins
                work = starting;
            }

            if (work is null || work.Wait(20)) return true;
            if (letGo()) return false;
        }
    }

    /// <summary>A player's hold on the plugins; it does not have them yet.</summary>
    /// <param name="whole">The block.</param>
    /// <param name="origin">The frame of the module that is the first frame of the player.</param>
    /// <returns>The hold.</returns>
    public TrackerGrip Grip(TrackerPrepared whole, long origin) => new(this, whole, origin);

    /// <summary>
    /// Gives the plugins to a player that begins at its place: they forget every note, echo and value, and get the values that the player was given for that place (the
    /// parameters, programs and controllers that the rows before it set).
    /// </summary>
    /// <param name="grip">The hold of the player.</param>
    /// <param name="begins">Whether the player begins its module anew at its first frame: the core then sends those values itself.</param>
    public void Take(TrackerGrip grip, bool begins)
    {
        lock (gate)
        {
            if (holder is { } was) was.Way = TrackerGripWay.Follows;
            holder = grip;
            grip.Way = TrackerGripWay.Holds;
            foreach (int slot in Slots) Empty(grip, slot);
            if (!begins && rack is { } live && !closed)
            {
                foreach ((int slot, TrackerPluginEvent value) in grip.InOrder()) live.Plugins.Send(slot, value with { Frame = 0 });
            }
        }

        // the plugins of the settings before these were heard until now
        Interlocked.Exchange(ref before, null)?.Dispose();
    }

    /// <summary>
    /// Gives the plugins from a player to the one that goes on in its place, between two blocks. They run on: notes that the new music does not hold end, and values that it
    /// set otherwise are set.
    /// </summary>
    /// <param name="from">The hold of the player that stops.</param>
    /// <param name="to">The hold of the one that goes on.</param>
    public void Hand(TrackerGrip from, TrackerGrip to)
    {
        lock (gate)
        {
            if (!ReferenceEquals(holder, from)) return;   // a newer player has them already
            holder = to;
            from.Way = TrackerGripWay.Follows;
            to.Way = TrackerGripWay.Holds;
            if (rack is not { } live || closed) return;
            foreach ((int slot, int channel, int note) in from.Notes)
            {
                if (!to.Notes.Contains((slot, channel, note))) live.Plugins.Send(slot, new TrackerPluginEvent(0, TrackerPluginEventKind.NoteOff, channel, note, 0, 0));
            }

            foreach ((int slot, TrackerPluginEvent value) in to.InOrder())
            {
                if (from.ValueOf(slot, value) is not { } had || had with { Frame = 0 } != value with { Frame = 0 }) live.Plugins.Send(slot, value with { Frame = 0 });
            }

            live.Place?.Invoke(to.Whole.Loaded.Module, to.Plan, to.Frame);
        }
    }

    /// <summary>Whether a slot has a plugin that runs.</summary>
    public bool Has(int slot)
    {
        lock (gate) return !closed && rack is { } live && live.Plugins.Has(slot);
    }

    /// <summary>What the plugin of a slot says it is, or null when none runs.</summary>
    public bool? IsInstrument(int slot)
    {
        lock (gate) return !closed && rack is { } live ? live.Plugins.IsInstrument(slot) : null;
    }

    /// <summary>The delay of a slot.</summary>
    public int Latency(int slot)
    {
        lock (gate) return !closed && rack is { } live ? live.Plugins.Latency(slot) : 0;
    }

    /// <summary>An event of the holder.</summary>
    public void Send(TrackerGrip grip, int slot, in TrackerPluginEvent e)
    {
        lock (gate)
        {
            if (!closed && ReferenceEquals(holder, grip) && rack is { } live) live.Plugins.Send(slot, e);
        }
    }

    /// <summary>Stops the notes of a slot when the holder begins again.</summary>
    public void Reset(TrackerGrip grip, int slot)
    {
        lock (gate)
        {
            if (ReferenceEquals(holder, grip)) Empty(grip, slot);
        }
    }

    /// <summary>A block: the holder gets it from the plugin, another player what the plugin gave the holder at that frame.</summary>
    public void Process(TrackerGrip grip, int slot, long frame, ReadOnlySpan<float> input, Span<float> output, int frames)
    {
        lock (gate)
        {
            if (!closed && rack is { } live && grip.Way != TrackerGripWay.Alone)
            {
                if (ReferenceEquals(holder, grip))
                {
                    live.Plugins.Process(slot, input, output, frames);
                    tapes[slot].Keep(frame, output[..(2 * frames)]);
                    return;
                }

                if (tapes.TryGetValue(slot, out Tape? tape) && tape.Play(frame, output[..(2 * frames)])) return;
            }
        }

        // without the plugin an effect lets its sound through and an instrument is silent
        if (instruments.Contains(slot)) output[..(2 * frames)].Clear();
        else input[..(2 * frames)].CopyTo(output);
    }

    /// <summary>Stops the plugins; a block that is being made is waited for (a plugin that hangs is given up by then).</summary>
    public void Dispose()
    {
        stop.Cancel();
        TrackerPluginRack? was;
        lock (gate)
        {
            if (closed) return;
            closed = true;
            holder = null;
            was = rack;
            rack = null;
        }

        was?.Dispose();
        Interlocked.Exchange(ref before, null)?.Dispose();
    }

    private void Empty(TrackerGrip grip, int slot)
    {
        if (closed || rack is not { } live) return;
        live.Plugins.Reset(slot);
        live.Place?.Invoke(grip.Whole.Loaded.Module, grip.Plan, grip.Origin);
        if (tapes.TryGetValue(slot, out Tape? tape)) tape.Clear();
    }

    private void Open()
    {
        List<string> warnings = [];
        TrackerPluginRack? made = null;
        try
        {
            made = TrackerPluginHost.Start(projectRoot, prepared.Loaded, prepared.Settings, live: true, prepared.Plan, warnings, stop.Token);
            lock (gate)
            {
                if (!closed && made is not null)
                {
                    int whole = 0;
                    foreach (int slot in Slots) whole = (int)Math.Min(10L * prepared.Settings.Clock.Rate, (long)whole + Math.Max(0, made.Plugins.Latency(slot)));
                    Volatile.Write(ref lag, (((whole + Quantum - 1) / Quantum) + 2) * Quantum);
                    // the player that takes over reads from its delay on, one delay ahead of the frame it gives
                    foreach (int slot in Slots) tapes[slot] = new Tape((2 * lag / Quantum) + 4, 2 * Quantum);
                    rack = made;
                    made = null;
                }
            }

            rack?.Watch?.Invoke(tell);
        }
        catch (Exception e) when (e is AmpleException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            tell(e.Message);
        }
        catch (OperationCanceledException)
        {
            // it was stopped before the plugins ran
        }
        finally
        {
            made?.Dispose();   // stopped meanwhile: nobody plays them
        }
    }

    // the last blocks that a plugin gave
    private sealed class Tape(int blocks, int samples)
    {
        private readonly float[][] made = [.. Enumerable.Range(0, blocks).Select(_ => new float[samples])];
        private readonly long[] frames = [.. Enumerable.Repeat(-1L, blocks)];
        private int next;

        public void Keep(long frame, ReadOnlySpan<float> block)
        {
            block.CopyTo(made[next]);
            frames[next] = frame;
            next = (next + 1) % frames.Length;
        }

        public bool Play(long frame, Span<float> block)
        {
            int at = Array.IndexOf(frames, frame);
            if (at < 0) return false;
            made[at].AsSpan(0, block.Length).CopyTo(block);
            return true;
        }

        public void Clear() => Array.Fill(frames, -1L);
    }
}

/// <summary>What a player does with the plugins of its block.</summary>
internal enum TrackerGripWay
{
    /// <summary>It hears what the plugins gave the holder: a player on its way to the place, or one that fades out.</summary>
    Follows,

    /// <summary>It plays them.</summary>
    Holds,

    /// <summary>It has none: only keys sound on in it.</summary>
    Alone,
}

/// <summary>The plugins of a block as one player sees them. It belongs to the thread of the player.</summary>
/// <param name="rack">The plugins.</param>
/// <param name="whole">The block from its start.</param>
/// <param name="origin">The frame of the module that is frame 0 of the player.</param>
internal sealed class TrackerGrip(TrackerLiveRack rack, TrackerPrepared whole, long origin) : ITrackerPlugins
{
    private readonly long[] at = [.. Enumerable.Repeat(origin, 256)];

    // the last value of every parameter, controller, program, bend and pressure that the player set, and when
    private readonly Dictionary<(int Slot, TrackerPluginEventKind Kind, int Channel, int Number), (long Turn, TrackerPluginEvent Event)> values = [];
    private long turns;

    /// <summary>Gets the block from its start: the tempo and the place that the plugins are told.</summary>
    public TrackerPrepared Whole => whole;

    /// <summary>Gets or sets the plan that is played: that of the placement, when the placements have several.</summary>
    public TrackerPlan Plan { get; set; } = whole.Plan;

    /// <summary>Gets the frame of the module that the player began at.</summary>
    public long Origin => origin;

    /// <summary>Gets the frame of the module of the next block.</summary>
    public long Frame => rack.Slots.Count == 0 ? origin : rack.Slots.Max(s => at[s & 255]);

    /// <summary>Gets or sets what the player does with them (under the lock of the plugins).</summary>
    public TrackerGripWay Way { get; set; }

    /// <summary>Gets the notes the player holds: slot, channel, note.</summary>
    public HashSet<(int Slot, int Channel, int Note)> Notes { get; } = [];

    /// <summary>The last value of every parameter, controller, program, bend and pressure that the player set, the oldest first: a program that was chosen after a parameter comes
    /// after it.</summary>
    /// <returns>The slots and the events.</returns>
    public IReadOnlyList<(int Slot, TrackerPluginEvent Event)> InOrder() => [.. values.OrderBy(v => v.Value.Turn).Select(v => (v.Key.Slot, v.Value.Event))];

    /// <summary>What the player set last where an event sets a value.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="e">The event.</param>
    /// <returns>The event, or null when it set nothing there.</returns>
    public TrackerPluginEvent? ValueOf(int slot, in TrackerPluginEvent e) =>
        NumberOf(e) is { } number && values.TryGetValue((slot, e.Kind, e.Channel, number), out (long Turn, TrackerPluginEvent Event) had) ? had.Event : null;

    /// <inheritdoc/>
    public bool Exact => false;

    /// <inheritdoc/>
    public bool Has(int slot) => rack.Has(slot);

    /// <inheritdoc/>
    public bool? IsInstrument(int slot) => rack.IsInstrument(slot);

    /// <inheritdoc/>
    public int Latency(int slot) => rack.Latency(slot);

    /// <inheritdoc/>
    public void Send(int slot, in TrackerPluginEvent e)
    {
        switch (e.Kind)
        {
            case TrackerPluginEventKind.NoteOn:
                Notes.Add((slot, e.Channel, e.A));
                break;
            case TrackerPluginEventKind.NoteOff:
                Notes.Remove((slot, e.Channel, e.A));
                break;
            default:
                if (NumberOf(e) is not { } number) break;   // a message as it is, and the mix, which the core does itself
                (int, TrackerPluginEventKind, int, int) key = (slot, e.Kind, e.Channel, number);

                // a program without a bank stays in the bank that was chosen before it
                bool stays = e.Kind == TrackerPluginEventKind.ProgramChange && e.B < 0 && values.ContainsKey(key);
                values[key] = (turns++, stays ? e with { B = values[key].Event.B } : e);
                break;
        }

        rack.Send(this, slot, e);
    }

    /// <inheritdoc/>
    public void Process(int slot, ReadOnlySpan<float> inputStereo, Span<float> outputStereo, int frames)
    {
        long frame = at[slot & 255];
        at[slot & 255] = frame + frames;
        rack.Process(this, slot, frame, inputStereo, outputStereo, frames);
    }

    /// <inheritdoc/>
    public void Reset(int slot)
    {
        at[slot & 255] = origin;
        Notes.RemoveWhere(n => n.Slot == slot);
        foreach ((int, TrackerPluginEventKind, int, int) value in values.Keys.Where(v => v.Slot == slot).ToArray()) values.Remove(value);
        rack.Reset(this, slot);
    }

    /// <inheritdoc/>
    /// <remarks>Always null: a player with plugins has no states, so nothing of it can be taken for exact.</remarks>
    public byte[]? SaveState(int slot) => null;

    /// <inheritdoc/>
    public bool RestoreState(int slot, byte[] state) => false;

    // which value of its kind an event sets, or null when it sets none; the same choice as the core makes for a song that starts in the middle
    private static int? NumberOf(in TrackerPluginEvent e) => e.Kind switch
    {
        TrackerPluginEventKind.Parameter or TrackerPluginEventKind.Controller => e.A,
        TrackerPluginEventKind.ProgramChange or TrackerPluginEventKind.Bend => 0,
        TrackerPluginEventKind.RawMidi when e.B == 2 && e.Value == 1 && (e.A & 0xF0) == 0xD0 => e.A & 15,
        _ => null,
    };
}
