using System.Collections.Concurrent;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>What of the Studio plays live notes besides an <see cref="ILiveInstrument"/>: the Fuse chain that plays and an open Delay Llama. Any thread.</summary>
public interface ILiveChain
{
    /// <summary>A note of the melody.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity, 1 to 127.</param>
    /// <returns>True when something played it: the note then has its destination.</returns>
    bool NoteOn(int pitch, int velocity);

    /// <summary>Lets go of a note.</summary>
    /// <param name="pitch">The pitch.</param>
    void NoteOff(int pitch);

    /// <summary>Bends the live notes.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="semitones">The bend.</param>
    void Bend(int channel, double semitones);

    /// <summary>Puts every bend back to the middle.</summary>
    void Rest();
}

/// <summary>
/// How the messages of one port are read. The defaults are for a keyboard with pads; a port whose channels mean something else (one channel per note) gets other
/// rules here, not in the router. The functions are asked on the thread of the driver: they answer at once and allocate nothing.
/// </summary>
public sealed record PortRules
{
    /// <summary>Gets the rules of a port nobody chose anything for.</summary>
    public static PortRules Default { get; } = new();

    /// <summary>Gets whether channel 10 plays the drums; off, it plays the chosen block as every channel.</summary>
    public bool Channel10IsDrums { get; init; } = true;

    /// <summary>Gets the channel of this port that is listened to (0 for all), or null for <see cref="RouterOptions.Channel"/>.</summary>
    public int? Channel { get; init; }

    /// <summary>Gets how hard a key of this port sounds, or null for <see cref="RouterOptions.KeysVelocity"/>.</summary>
    public string? KeysVelocity { get; init; }

    /// <summary>Gets how hard a pad of this port sounds, or null for <see cref="RouterOptions.PadsVelocity"/>.</summary>
    public string? PadsVelocity { get; init; }

    /// <summary>Gets whether the pedal on one channel (the first number) holds the notes of a channel (the second): its own only (B12).</summary>
    public Func<int, int, bool> PedalHolds { get; init; } = static (pedal, note) => pedal == note;

    /// <summary>Gets whether a message can be learned or tied to Perform; when not, it is music.</summary>
    public Func<LiveMidiMessage, bool> Learnable { get; init; } = static _ => true;
}

/// <summary>What the person chose for the router; it never changes, a new choice is a new one.</summary>
public sealed record RouterOptions
{
    /// <summary>Gets whether the notes of the ports are music (MIDI in is on). The keys of the Studio itself always are.</summary>
    public bool PortsPlay { get; init; } = true;

    /// <summary>Gets the channel that is listened to: 0 for all, 1 to 16 for one.</summary>
    public int Channel { get; init; }

    /// <summary>Gets the rules of the ports that have their own; the others have <see cref="PortRules.Default"/>.</summary>
    public IReadOnlyDictionary<string, PortRules> Rules { get; init; } = new Dictionary<string, PortRules>();

    /// <summary>Gets the drum of a pad, where it is another one than its own note.</summary>
    public IReadOnlyDictionary<int, int> Pads { get; init; } = new Dictionary<int, int>();

    /// <summary>Gets how hard a key sounds (<see cref="VelocityCurves"/>).</summary>
    public string KeysVelocity { get; init; } = VelocityCurves.Linear;

    /// <summary>Gets how hard a pad sounds.</summary>
    public string PadsVelocity { get; init; } = VelocityCurves.Linear;
}

/// <summary>
/// The one way from a key to a sound (B1, B2, B3): the keys on the screen, the computer keys and every MIDI port go through <see cref="Hear"/>. A message has one
/// destination: a control that is mapped goes to learn or Perform (<see cref="Capture"/>), a device profile sees the rest, a view that has the keyboard takes the notes
/// (<see cref="SetFront"/>), then it is music for the melody or the drums. The router remembers for every note that sounds where it went,
/// so its note off reaches the same instrument after a change of block, song or channel. The sustain pedal holds
/// notes of its own port only, by default those of its own channel (<see cref="PortRules"/>). <see cref="Hear"/> takes no lock and allocates nothing; the messages of one port come one after another.
/// </summary>
public sealed class InputRouter
{
    /// <summary>The channel of the pads.</summary>
    public const int PadChannel = 10;

    private const int Notes = 16 * 128;
    private const int Own = 1, Held = 2;   // the flags of a note: it went to the instrument of its route; its key is up and the pedal holds it
    private readonly ILiveChain? chain;
    private readonly ILiveTake? take;
    private readonly Func<string, MidiPortRole> roleOf;
    private readonly ConcurrentDictionary<string, Source> sources = new(StringComparer.Ordinal);
    private readonly object change = new();   // the setters only
    private Source[] all = [];   // the same sources, to walk over without an enumerator
    private Table table;
    private IDeviceProfile[] profiles = [];
    private Func<LiveMidiMessage, bool>[] captures = [];
    private Route? front;   // the view that has the keyboard and takes the notes itself, or null
    private double bendRange = 2;

    /// <summary>Initializes a new instance of the <see cref="InputRouter"/> class.</summary>
    /// <param name="chain">The Fuse chain and the Delay Llama, or null.</param>
    /// <param name="take">What records, or null.</param>
    /// <param name="roleOf">The role of a port; null when every port is a keyboard.</param>
    public InputRouter(ILiveChain? chain = null, ILiveTake? take = null, Func<string, MidiPortRole>? roleOf = null)
    {
        this.chain = chain;
        this.take = take;
        this.roleOf = roleOf ?? (_ => MidiPortRole.Keyboard);
        table = Table.Of(new RouterOptions(), null, null, null, null);
    }

    /// <summary>Raised when a note starts or stops to sound: the port, the pitch and whether it sounds (the keys on the screen light). On the thread of the message.</summary>
    public event Action<string, int, bool>? Sounded;

    /// <summary>Raised for the clock, start, continue, stop and the song position of a port. On the thread of the message.</summary>
    public event Action<LiveMidiMessage>? Transport;

    /// <summary>Gets or sets how far the pitch wheel bends, in semitones.</summary>
    public double BendRange
    {
        get => Volatile.Read(ref bendRange);
        set => Volatile.Write(ref bendRange, double.IsFinite(value) ? Math.Clamp(value, 0, 24) : 2);
    }

    /// <summary>Gets the options.</summary>
    public RouterOptions Options => Volatile.Read(ref table).Options;

    /// <summary>Gets the block that the melody keys play, or null for the own sound.</summary>
    internal string? MelodyBlock => Volatile.Read(ref table).Melody.Block;

    /// <summary>Gets how many notes sound now (the ones the pedal holds too).</summary>
    public int Sounding => Volatile.Read(ref all).Sum(s => s.Routes.Count(r => r is not null));

    /// <summary>Changes the options. A note that sounds keeps its instrument and its pitch.</summary>
    /// <param name="options">The options.</param>
    public void SetOptions(RouterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (change) Volatile.Write(ref table, Table.Of(options, table.Melody.Instrument, table.Melody.Block, table.Drums.Instrument, table.Drums.Block));
    }

    /// <summary>Changes the sounds. The notes that sound end on the sound they started on; a sound that is not used any more is put back to rest.</summary>
    /// <param name="melody">The sound of the chosen block, or the own sound; null when there is none.</param>
    /// <param name="melodyBlock">The chosen block, or null for the own sound.</param>
    /// <param name="drums">The sound of the drums; null when there is none.</param>
    /// <param name="drumsBlock">The drums block, or null for the General MIDI kit.</param>
    public void SetSounds(ILiveInstrument? melody, string? melodyBlock, ILiveInstrument? drums, string? drumsBlock)
    {
        ILiveInstrument? oldMelody, oldDrums;
        lock (change)
        {
            (oldMelody, oldDrums) = (table.Melody.Instrument, table.Drums.Instrument);
            Volatile.Write(ref table, Table.Of(table.Options, melody, melodyBlock, drums, drumsBlock));
        }

        Retire(oldMelody);
        Retire(oldDrums);
    }

    /// <summary>Gives the notes of the devices and of the keys on the screen to a view that has the keyboard, before the melody and the drums. A note ends where it began.</summary>
    /// <param name="view">The view, or null when it let go.</param>
    public void SetFront(ILiveFront? view) => Volatile.Write(ref front, view is null ? null : Table.FrontOf(view));

    /// <summary>A view lets go of the notes; another one that took them meanwhile keeps them.</summary>
    /// <param name="view">The view.</param>
    public void DropFront(ILiveFront view)
    {
        if (Volatile.Read(ref front) is { } now && ReferenceEquals(now.Instrument, view)) Interlocked.CompareExchange(ref front, null, now);
    }

    /// <summary>Sets the devices that are more than a keyboard; they see every message of a port first.</summary>
    /// <param name="devices">The profiles.</param>
    public void SetProfiles(IReadOnlyList<IDeviceProfile> devices) => Volatile.Write(ref profiles, [.. devices]);

    /// <summary>
    /// Lets something take messages of the ports before they are music (learn, Perform). It is asked on the thread of the driver: it answers at once whether it
    /// takes the message and does its work on its own thread.
    /// </summary>
    /// <param name="wants">Whether it takes a message.</param>
    /// <returns>What ends it.</returns>
    public IDisposable Capture(Func<LiveMidiMessage, bool> wants)
    {
        ArgumentNullException.ThrowIfNull(wants);
        lock (change) Volatile.Write(ref captures, [.. captures, wants]);
        return new Ending(() =>
        {
            lock (change) Volatile.Write(ref captures, [.. captures.Where(c => c != wants)]);
        });
    }

    /// <summary>A message of a port, the screen or the computer keys.</summary>
    /// <param name="message">The message.</param>
    /// <returns>True when it was used: played, taken by a profile or learned, or the end of a note that sounded.</returns>
    public bool Hear(LiveMidiMessage message)
    {
        Table now = Volatile.Read(ref table);
        Source source = SourceOf(message.Port);
        bool used = false;
        // a control of a profile that is mapped, or that something waits for, is given up by the profile; without the mapping it is the profile's again
        if (source.IsPort && LaunchkeyProtocol.CanLearn(message) && roleOf(message.Port) == MidiPortRole.Control)
        {
            foreach (Func<LiveMidiMessage, bool> wants in Volatile.Read(ref captures)) if (wants(message)) return true;
        }

        if (source.IsPort)
        {
            foreach (IDeviceProfile profile in Volatile.Read(ref profiles))
            {
                if (!profile.Handle(message)) continue;
                used = true;
                break;
            }
        }

        // what sounds is let go whatever was chosen in the meantime: a note off and the pedal going up belong to the notes that started
        if (message.Kind == LiveMidiKind.NoteOff && KeyUp(source, message)) return true;
        if (message is { Kind: LiveMidiKind.Control, Number: MidiDecoder.Sustain, Value: < 64 } && PedalUp(source, message)) return true;
        if (used) return true;
        if (source.IsPort)
        {
            if (now.RulesOf(message.Port).Learnable(message))
            {
                foreach (Func<LiveMidiMessage, bool> wants in Volatile.Read(ref captures)) if (wants(message)) return true;
            }

            if (!now.Options.PortsPlay) return false;
            if (message.Channel == 0)
            {
                Transport?.Invoke(message);
                return true;
            }

            if (roleOf(message.Port) != MidiPortRole.Keyboard || !MidiDecoder.OnChannel(message, now.RulesOf(message.Port).Channel ?? now.Options.Channel)) return false;
        }

        return message.Channel is >= 1 and <= 16 && Music(now, source, message);
    }

    /// <summary>
    /// The sound struck a note again by itself (a pressure roll): the take hears it as a note of the pad that is down, so it is kept as it sounded. Called on the
    /// audio thread: no lock, no allocation. A stroke of a note that ended meanwhile is left out.
    /// </summary>
    /// <param name="target">Melody or drums.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch that sounds.</param>
    /// <param name="velocity">The velocity, 1 to 127.</param>
    /// <param name="ticks">The moment.</param>
    public void Restruck(LiveTarget target, int channel, int pitch, int velocity, long ticks)
    {
        if (take is null || channel is < 1 or > 16) return;
        foreach (Source source in Volatile.Read(ref all))
        {
            for (int slot = (channel - 1) * 128; slot < channel * 128; slot++)
            {
                if (Volatile.Read(ref source.Routes[slot]) is not { IsFront: false } route || route.Target != target || route.Pitches[slot % 128] != pitch) continue;
                if ((source.Flags[slot] & Held) != 0) continue;   // its key is up already
                take.Hear(new RoutedMidi(new LiveMidiMessage(source.Port, LiveMidiKind.NoteOn, channel, pitch, velocity, ticks), target, route.Block));
                return;
            }
        }
    }

    /// <summary>Plays a note of a take that is listened to before it is kept: on the sound of now, and nothing records it. The pitch is the one that sounds.</summary>
    /// <param name="target">Melody or drums.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity, 1 to 127; 0 lets go.</param>
    public void Audition(LiveTarget target, int pitch, int velocity)
    {
        Table now = Volatile.Read(ref table);
        (ILiveInstrument? sound, int channel) = target == LiveTarget.Drums ? (now.Drums.Instrument, PadChannel) : (now.Melody.Instrument, 16);   // 16: not the bend of the keys
        long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
        if (velocity > 0) sound?.NoteOn(channel, pitch, velocity, ticks);
        else sound?.NoteOff(channel, pitch, ticks);
    }

    /// <summary>A port is gone or closed: its notes, its pedal, its bend and its modulation are let go.</summary>
    /// <param name="port">The name of the port.</param>
    public void PortGone(string port)
    {
        if (!sources.TryGetValue(port, out Source? source)) return;
        long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
        Release(source, 0, Notes, ticks);
        Table now = Volatile.Read(ref table);
        for (int channel = 1; channel <= 16; channel++)
        {
            LetPedalGo(source, channel, ticks);
            Route route = now.RouteOf(source, channel);
            if (Interlocked.Exchange(ref source.Bend[channel - 1], 0) != 0)
            {
                if (route.Target == LiveTarget.Melody) chain?.Bend(channel, 0);
                route.Instrument?.Bend(channel, 0);
            }

            if (Interlocked.Exchange(ref source.Modulation[channel - 1], 0) != 0) route.Instrument?.Control(channel, 1, 0);
            if (Interlocked.Exchange(ref source.Pressure[channel - 1], 0) != 0) route.Instrument?.Pressure(channel, -1, 0);
        }
    }

    /// <summary>All notes off: every note of every port and of the screen ends, the pedals are up and every bend is back (Play > All notes off, Stop, another song).</summary>
    public void AllNotesOff() => AllOff(false);

    /// <summary>All notes off of the person (the panic button): as <see cref="AllNotesOff"/>, and what still rings is silent at once.</summary>
    public void AllSoundOff() => AllOff(true);

    private void AllOff(bool cut)
    {
        long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (Source source in Volatile.Read(ref all))
        {
            for (int channel = 0; channel < 16; channel++)
            {
                LetPedalGo(source, channel + 1, ticks);
                source.Bend[channel] = source.Modulation[channel] = source.Pressure[channel] = 0;
            }

            Release(source, 0, Notes, ticks);
        }

        Table now = Volatile.Read(ref table);
        Rest(now.Melody.Instrument);
        if (!ReferenceEquals(now.Drums.Instrument, now.Melody.Instrument)) Rest(now.Drums.Instrument);
        chain?.Rest();

        void Rest(ILiveInstrument? instrument)
        {
            if (cut) instrument?.AllSoundOff();
            else instrument?.AllNotesOff();
        }
    }

    private static int SlotOf(LiveMidiMessage message) => ((message.Channel - 1) * 128) + (message.Number & 0x7F);

    private Source SourceOf(string port) => sources.TryGetValue(port, out Source? source) ? source : NewSource(port);

    // the first message of a port
    private Source NewSource(string port)
    {
        lock (change)
        {
            if (sources.TryGetValue(port, out Source? there)) return there;
            Source made = new(port);
            Volatile.Write(ref all, [.. all, made]);
            return sources[port] = made;
        }
    }

    private bool Music(Table now, Source source, LiveMidiMessage message)
    {
        Route route = now.RouteOf(source, message.Channel);
        int channel = message.Channel, at = channel - 1;
        if (message.Kind is LiveMidiKind.NoteOn or LiveMidiKind.Program && source.ToFront && Volatile.Read(ref front) is { } view)
        {
            // its own pitch, also of a pad; as hard as the keys or the pads of this port are played
            if (message.Kind == LiveMidiKind.NoteOn) return Strike(view, source, message, route.Velocities);
            ((ILiveFront)view.Instrument!).Program(channel, message.Value);
            return true;
        }

        switch (message.Kind)
        {
            case LiveMidiKind.NoteOn:
                return Strike(route, source, message);
            case LiveMidiKind.NoteOff:
                return false;   // nothing sounded on this key
            case LiveMidiKind.Bend:
                source.Bend[at] = message.Value - MidiDecoder.BendMiddle;
                double semitones = LiveBends.FromWheel(message.Value, BendRange);
                if (route.Target == LiveTarget.Melody) chain?.Bend(channel, semitones);
                route.Instrument?.Bend(channel, semitones);
                foreach (Route older in new Older(source, channel, route)) older.Instrument!.Bend(channel, semitones);
                if (source.Port == LivePorts.Screen) BendKeys(now, semitones);
                break;
            case LiveMidiKind.PolyPressure:
                if (Volatile.Read(ref source.Routes[SlotOf(message)]) is not { } sounds) return false;
                message = message with { Number = sounds.Pitches[message.Number & 0x7F] };
                if (sounds.IsFront) return true;
                sounds.Instrument?.Pressure(channel, message.Number, message.Value);
                route = sounds;
                break;
            case LiveMidiKind.ChannelPressure:
                source.Pressure[at] = message.Value;
                route.Instrument?.Pressure(channel, -1, message.Value);
                foreach (Route older in new Older(source, channel, route)) older.Instrument!.Pressure(channel, -1, message.Value);
                break;
            case LiveMidiKind.Control when message.Number is MidiDecoder.AllNotesOff or MidiDecoder.AllSoundOff:
                LetPedalGo(source, channel, message.Ticks);
                Release(source, at * 128, 128, message.Ticks);
                return true;
            case LiveMidiKind.Control when message.Number == MidiDecoder.Sustain:
                // the router holds the notes itself; the instrument does not hear the pedal, the take does
                if (message.Value >= 64) Volatile.Write(ref source.Pedal[at], true);
                break;
            case LiveMidiKind.Control:
                if (message.Number == 1) source.Modulation[at] = message.Value;
                route.Instrument?.Control(channel, message.Number, message.Value);
                foreach (Route older in new Older(source, channel, route)) older.Instrument!.Control(channel, message.Number, message.Value);
                break;
            default:
                return false;   // a program change chooses nothing: the sound is the chosen block's
        }

        take?.Hear(new RoutedMidi(message, route.Target, route.Block));
        return true;
    }

    // the wheel on the screen belongs to no device: it bends what the keys of every device play, on whatever channel they send. Not the drums, and not a take that
    // is listened to (channel 16), unless keys are down there
    private void BendKeys(Table now, double semitones)
    {
        for (int channel = 2; channel < 16; channel++) now.Melody.Instrument?.Bend(channel, semitones);
        foreach (Source source in Volatile.Read(ref all))
        {
            for (int slot = 0; slot < Notes; slot++)
            {
                if (Volatile.Read(ref source.Routes[slot]) is not { IsFront: false, Target: LiveTarget.Melody, Instrument: { } sounds }) continue;
                int channel = (slot / 128) + 1;
                if (channel == 16 || !ReferenceEquals(sounds, now.Melody.Instrument)) sounds.Bend(channel, semitones);   // also a sound from before another block was chosen
            }
        }
    }

    private bool Strike(Route route, Source source, LiveMidiMessage message, byte[]? touch = null)
    {
        int slot = SlotOf(message);
        End(source, slot, message.Ticks);   // the same key again: what still sounds (the pedal, a lost note off) ends first
        int pitch = route.Pitches[message.Number & 0x7F], velocity = (touch ?? route.Velocities)[message.Value & 0x7F];
        bool played = !route.IsFront && route.Target == LiveTarget.Melody && chain is not null && chain.NoteOn(pitch, velocity);
        int flags = 0;
        LiveSound? sound = (route.Instrument as ILiveSounding)?.Sounding;
        if (!played && route.Instrument is { } instrument)
        {
            instrument.NoteOn(message.Channel, pitch, velocity, message.Ticks);
            flags = Own;
            played = true;
        }

        source.Flags[slot] = flags;
        Volatile.Write(ref source.Routes[slot], route);
        if (route.IsFront) return true;
        take?.Hear(new RoutedMidi(message with { Number = pitch, Value = velocity }, route.Target, route.Block) { Sound = sound });
        Sounded?.Invoke(source.Port, pitch, true);
        return played;
    }

    // a key goes up; false when nothing of it sounds
    private bool KeyUp(Source source, LiveMidiMessage message)
    {
        if (message.Channel is < 1 or > 16) return false;
        int slot = SlotOf(message);
        if (Volatile.Read(ref source.Routes[slot]) is not { } route) return false;
        if (!IsHeld(source, message.Channel))
        {
            End(source, slot, message.Ticks);
            return true;
        }

        if ((source.Flags[slot] & Held) != 0) return true;
        source.Flags[slot] |= Held;
        if (route.IsFront) return true;
        take?.Hear(new RoutedMidi(message with { Number = route.Pitches[message.Number & 0x7F] }, route.Target, route.Block));   // the key is up, the pedal is a controller of its own
        return true;
    }

    // whether a pedal that is down holds the notes of a channel
    private bool IsHeld(Source source, int channel)
    {
        Func<int, int, bool> holds = Volatile.Read(ref table).RulesOf(source.Port).PedalHolds;
        for (int pedal = 1; pedal <= 16; pedal++) if (Volatile.Read(ref source.Pedal[pedal - 1]) && holds(pedal, channel)) return true;
        return false;
    }

    // the pedal goes up; false when it was not down
    private bool PedalUp(Source source, LiveMidiMessage message)
    {
        if (message.Channel is < 1 or > 16 || !Volatile.Read(ref source.Pedal[message.Channel - 1])) return false;
        Volatile.Write(ref source.Pedal[message.Channel - 1], false);
        for (int channel = 1; channel <= 16; channel++)
        {
            if (IsHeld(source, channel)) continue;
            int first = (channel - 1) * 128;
            for (int slot = first; slot < first + 128; slot++) if ((source.Flags[slot] & Held) != 0) End(source, slot, message.Ticks);
        }

        Route route = Volatile.Read(ref table).RouteOf(source, message.Channel);
        take?.Hear(new RoutedMidi(message, route.Target, route.Block));
        return true;
    }

    private void Release(Source source, int first, int count, long ticks)
    {
        for (int slot = first; slot < first + count; slot++) End(source, slot, ticks);
    }

    // the pedal goes up without a word of the device (it is gone, or all notes end): the take hears it, or the notes it held would last to the end of the take
    private void LetPedalGo(Source source, int channel, long ticks)
    {
        if (!Volatile.Read(ref source.Pedal[channel - 1])) return;
        Volatile.Write(ref source.Pedal[channel - 1], false);
        Route route = Volatile.Read(ref table).RouteOf(source, channel);
        take?.Hear(new RoutedMidi(new LiveMidiMessage(source.Port, LiveMidiKind.Control, channel, MidiDecoder.Sustain, 0, ticks), route.Target, route.Block));
    }

    // the end of a note, on the instrument it started on; whoever takes it out of its place ends it, so it ends once
    private void End(Source source, int slot, long ticks)
    {
        if (Interlocked.Exchange(ref source.Routes[slot], null) is not { } route) return;
        int flags = source.Flags[slot], channel = (slot / 128) + 1, pitch = route.Pitches[slot % 128];
        source.Flags[slot] = 0;
        if (route.IsFront)
        {
            route.Instrument!.NoteOff(channel, pitch, ticks);
            return;
        }

        if (route.Target == LiveTarget.Melody) chain?.NoteOff(pitch);
        if ((flags & Own) != 0) route.Instrument?.NoteOff(channel, pitch, ticks);
        if ((flags & Held) == 0) take?.Hear(new RoutedMidi(new LiveMidiMessage(source.Port, LiveMidiKind.NoteOff, channel, pitch, 0, ticks), route.Target, route.Block));
        Sounded?.Invoke(source.Port, pitch, false);
        Retire(route.Instrument);
    }

    // a sound that was replaced and has no notes any more: its bend and controllers go back, or it would start out of tune the next time
    private void Retire(ILiveInstrument? instrument)
    {
        if (instrument is null) return;
        Table now = Volatile.Read(ref table);
        if (ReferenceEquals(instrument, now.Melody.Instrument) || ReferenceEquals(instrument, now.Drums.Instrument)) return;
        foreach (Source source in Volatile.Read(ref all))
        {
            Route?[] routes = source.Routes;
            for (int slot = 0; slot < routes.Length; slot++) if (ReferenceEquals(Volatile.Read(ref routes[slot])?.Instrument, instrument)) return;
        }

        instrument.AllNotesOff();
    }

    // where notes go: the sound, the block and the tables for pitch and velocity; it never changes, so a note that holds one ends where it began
    private sealed record Route(LiveTarget Target, ILiveInstrument? Instrument, string? Block, byte[] Pitches, byte[] Velocities)
    {
        // a view that plays and writes the note itself: no chain, no take and no light on the keys hears it
        public bool IsFront { get; init; }
    }

    private sealed record Table(RouterOptions Options, Route Melody, Route Drums)
    {
        private static readonly byte[] Same = [.. Enumerable.Range(0, 128).Select(i => (byte)i)];

        // the ports whose touch is another one than that of the options: made here, so the note path only looks it up
        private readonly Dictionary<string, (Route Melody, Route Drums)> own = Options.Rules
            .Where(r => r.Value.KeysVelocity is not null || r.Value.PadsVelocity is not null)
            .ToDictionary(
                r => r.Key,
                r => (
                    r.Value.KeysVelocity is { } keys ? Melody with { Velocities = VelocityCurves.Table(keys) } : Melody,
                    r.Value.PadsVelocity is { } pads ? Drums with { Velocities = VelocityCurves.Table(pads) } : Drums),
                StringComparer.Ordinal);

        public static Route FrontOf(ILiveFront view) => new(LiveTarget.Melody, view, null, Same, Same) { IsFront = true };

        public static Table Of(RouterOptions options, ILiveInstrument? melody, string? melodyBlock, ILiveInstrument? drums, string? drumsBlock)
        {
            byte[] pads = [.. Same];
            foreach ((int pad, int drum) in options.Pads) if (pad is >= 0 and <= 127 && drum is >= 0 and <= 127) pads[pad] = (byte)drum;
            return new Table(
                options,
                new Route(LiveTarget.Melody, melody, melodyBlock, Same, VelocityCurves.Table(options.KeysVelocity)),
                new Route(LiveTarget.Drums, drums, drumsBlock, pads, VelocityCurves.Table(options.PadsVelocity)));
        }

        public PortRules RulesOf(string port) => Options.Rules.TryGetValue(port, out PortRules? rules) ? rules : PortRules.Default;

        public Route RouteOf(Source source, int channel)
        {
            bool drums = channel == PadChannel && (source.IsPads || (source.IsPort && RulesOf(source.Port).Channel10IsDrums));
            if (source.IsPort && own.TryGetValue(source.Port, out (Route Melody, Route Drums) port)) return drums ? port.Drums : port.Melody;
            return drums ? Drums : Melody;
        }
    }

    // what one port (or the screen, or the computer keys) holds down
    private sealed class Source(string port)
    {
        public string Port => port;

        public bool IsPort { get; } = port is not (LivePorts.Screen or LivePorts.Computer or LivePorts.Pads);

        public bool IsPads { get; } = port == LivePorts.Pads;

        public bool ToFront { get; } = port is not (LivePorts.Pads or LivePorts.Computer);   // what is listened to in a panel, and the letters, are not for a view

        public Route?[] Routes { get; } = new Route?[Notes];

        public int[] Flags { get; } = new int[Notes];

        public bool[] Pedal { get; } = new bool[16];

        public int[] Bend { get; } = new int[16];

        public int[] Modulation { get; } = new int[16];

        public int[] Pressure { get; } = new int[16];
    }

    private sealed class Ending(Action end) : IDisposable
    {
        private Action? ending = end;

        public void Dispose() => Interlocked.Exchange(ref ending, null)?.Invoke();
    }

    // the other sounds that notes of a channel still sound on (they started before the block changed); a struct, so the note path makes no garbage
    private ref struct Older(Source source, int channel, Route now)
    {
        private readonly ILiveInstrument? playing = now.Instrument;
        private int slot = ((channel - 1) * 128) - 1;
        private ILiveInstrument? last;

        public Route Current { get; private set; } = now;

        public readonly Older GetEnumerator() => this;

        public bool MoveNext()
        {
            while (++slot < channel * 128)
            {
                if (Volatile.Read(ref source.Routes[slot]) is not { Instrument: { } sounds } route) continue;
                if (ReferenceEquals(sounds, last) || ReferenceEquals(sounds, playing)) continue;
                last = sounds;
                Current = route;
                return true;
            }

            return false;
        }
    }
}
