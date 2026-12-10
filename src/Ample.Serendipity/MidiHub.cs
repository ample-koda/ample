using NAudio.Midi;

namespace Ample.Serendipity;

/// <summary>What a MIDI message is for the Studio.</summary>
public enum MidiInKind
{
    /// <summary>A key went down (velocity 1 to 127).</summary>
    NoteOn,

    /// <summary>A key went up (also a note on with velocity 0).</summary>
    NoteOff,

    /// <summary>The sustain pedal (controller 64): Value 127 down, 0 up.</summary>
    Sustain,

    /// <summary>The pitch wheel: Value is the wheel, 0 to 16383 (8192 is the middle; <c>LiveBends.FromWheel</c> makes semitones).</summary>
    Bend,

    /// <summary>Any other controller (a knob, a slider): Number is the controller, Value 0 to 127.</summary>
    Control,
}

/// <summary>One message from a MIDI input, as the Studio uses it.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Number">The pitch (notes) or the controller number.</param>
/// <param name="Value">The velocity, the controller value (0 to 127) or the wheel (0 to 16383).</param>
/// <param name="Channel">The channel, 1 to 16.</param>
public readonly record struct MidiInEvent(MidiInKind Kind, int Number, int Value, int Channel);

/// <summary>What the person chose for MIDI in (kept in the Studio's own settings).</summary>
public sealed class MidiSettings
{
    /// <summary>Gets or sets whether MIDI in is on (it comes back on at the next start).</summary>
    public bool On { get; set; }

    /// <summary>Gets or sets the channel that is listened to: 0 for all, 1 to 16 for one.</summary>
    public int Channel { get; set; }

    /// <summary>Gets or sets the MIDI-learn bindings of each project (K3): the project folder and the bindings as JSON text (<see cref="KnobLearnState.Serialize"/>).</summary>
    public Dictionary<string, string> Learn { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Holds the values to their ranges (the file is text from disk).</summary>
    public void Normalize()
    {
        Channel = Math.Clamp(Channel, 0, 16);
        Learn ??= new(StringComparer.OrdinalIgnoreCase);
        if (Learn.Comparer != StringComparer.OrdinalIgnoreCase) Learn = new Dictionary<string, string>(Learn, StringComparer.OrdinalIgnoreCase);
        foreach (string key in Learn.Where(p => p.Value is null || p.Value.Length > 64_000).Select(p => p.Key).ToList()) Learn.Remove(key);   // a text from disk: bounded
        while (Learn.Count > 64) Learn.Remove(Learn.Keys.First());
    }
}

/// <summary>
/// K2: one MIDI in for the whole Studio (the web's <c>midi-hub.js</c> and <c>midi-in.js</c>): every MIDI input of the machine at once (a keyboard, a virtual
/// cable), a channel filter, note on and off (a note on with velocity 0 is an off), the sustain pedal that holds the offs until it is let go, the pitch wheel, and
/// every other controller for MIDI learn. Devices that are plugged in or out are followed (the list is looked at every two seconds). Messages arrive on the
/// threads of the devices; listeners must hand work to their own thread. Nothing is named by a project: the devices come from the machine.
/// </summary>
public sealed class MidiHub : IDisposable
{
    private readonly object gate = new();
    private readonly List<MidiIn> open = [];
    private readonly HashSet<(int Channel, int Pitch)> held = [];
    private Timer? watch;
    private string devicesKey = string.Empty;
    private bool sustain;

    /// <summary>Gets the one hub of the Studio.</summary>
    public static MidiHub Shared { get; } = new();

    /// <summary>Raised for every message that passed the channel filter (after the sustain rule).</summary>
    public event Action<MidiInEvent>? Received;

    /// <summary>Raised when the hub starts, stops or the devices change: whether it runs, and the device names.</summary>
    public event Action<bool, IReadOnlyList<string>>? StateChanged;

    /// <summary>Gets or sets the channel: 0 for all, 1 to 16 for one.</summary>
    public int Channel { get; set; }

    /// <summary>Gets whether the hub listens.</summary>
    public bool Running { get; private set; }

    /// <summary>Gets the names of the devices it listens to.</summary>
    public IReadOnlyList<string> Names { get; private set; } = [];

    /// <summary>Reads a short MIDI message (status in the low byte, then two data bytes), or null when the Studio has no use for it or it is on another channel.</summary>
    /// <param name="raw">The message as NAudio gives it.</param>
    /// <param name="channel">The channel listened to: 0 for all, 1 to 16 for one.</param>
    /// <returns>The event, or null.</returns>
    public static MidiInEvent? Decode(int raw, int channel)
    {
        int status = raw & 0xFF, a = (raw >> 8) & 0x7F, b = (raw >> 16) & 0x7F;
        if (status < 0x80 || status >= 0xF0) return null;   // data bytes and system messages
        int on = (status & 0x0F) + 1;
        if (channel is >= 1 and <= 16 && on != channel) return null;
        return (status & 0xF0) switch
        {
            0x90 when b > 0 => new MidiInEvent(MidiInKind.NoteOn, a, b, on),
            0x90 or 0x80 => new MidiInEvent(MidiInKind.NoteOff, a, 0, on),
            0xB0 when a == 64 => new MidiInEvent(MidiInKind.Sustain, 64, b >= 64 ? 127 : 0, on),
            0xB0 => new MidiInEvent(MidiInKind.Control, a, b, on),
            0xE0 => new MidiInEvent(MidiInKind.Bend, 0, (b << 7) | a, on),
            _ => null,
        };
    }

    /// <summary>Starts listening to every input of the machine; false when there is none (or all are in use).</summary>
    /// <returns>Whether at least one device is open.</returns>
    public bool Start()
    {
        lock (gate)
        {
            Running = true;
            OpenAll();
            watch ??= new Timer(_ => Watch(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        }

        StateChanged?.Invoke(true, Names);
        return open.Count > 0;
    }

    /// <summary>Stops listening (held notes are let go).</summary>
    public void Stop()
    {
        List<(int Channel, int Pitch)> release;
        lock (gate)
        {
            Running = false;
            watch?.Dispose();
            watch = null;
            CloseAll();
            release = [.. held];
            held.Clear();
            sustain = false;
        }

        foreach ((int channel, int pitch) in release) Received?.Invoke(new MidiInEvent(MidiInKind.NoteOff, pitch, 0, channel));
        StateChanged?.Invoke(false, []);
    }

    /// <summary>Hands one message to the listeners with the sustain rule: while the pedal is down a note off is kept, and the pedal going up lets them all go.</summary>
    /// <param name="message">The message.</param>
    public void Deliver(MidiInEvent message)
    {
        List<MidiInEvent> outgoing = [];
        lock (gate)
        {
            switch (message.Kind)
            {
                case MidiInKind.NoteOn:
                    held.Remove((message.Channel, message.Number));
                    outgoing.Add(message);
                    break;
                case MidiInKind.NoteOff when sustain:
                    held.Add((message.Channel, message.Number));   // it sounds on until the pedal goes up
                    break;
                case MidiInKind.Sustain:
                    sustain = message.Value > 0;
                    outgoing.Add(message);
                    if (!sustain)
                    {
                        foreach ((int channel, int pitch) in held) outgoing.Add(new MidiInEvent(MidiInKind.NoteOff, pitch, 0, channel));
                        held.Clear();
                    }

                    break;
                default:
                    outgoing.Add(message);
                    break;
            }
        }

        foreach (MidiInEvent e in outgoing) Received?.Invoke(e);
    }

    /// <inheritdoc/>
    public void Dispose() => Stop();

    private static string Key() => string.Join('|', Enumerable.Range(0, MidiIn.NumberOfDevices).Select(i => MidiIn.DeviceInfo(i).ProductName));

    // a device plugged in or out: the inputs are opened again
    private void Watch()
    {
        bool changed;
        lock (gate)
        {
            if (!Running) return;
            changed = Key() != devicesKey;
            if (changed)
            {
                CloseAll();
                OpenAll();
            }
        }

        if (changed) StateChanged?.Invoke(true, Names);
    }

    private void OpenAll()
    {
        devicesKey = Key();
        List<string> names = [];
        for (int i = 0; i < MidiIn.NumberOfDevices; i++)
        {
            try
            {
                MidiIn device = new(i);
                device.MessageReceived += (_, e) => { if (Decode(e.RawMessage, Channel) is { } message) Deliver(message); };
                device.Start();
                open.Add(device);
                names.Add(MidiIn.DeviceInfo(i).ProductName);
            }
            catch (NAudio.MmException)
            {
                // in use by another program: the others still play
            }
        }

        Names = names;
    }

    private void CloseAll()
    {
        foreach (MidiIn device in open)
        {
            try
            {
                device.Stop();
                device.Dispose();
            }
            catch (NAudio.MmException)
            {
                // the device went away
            }
        }

        open.Clear();
        Names = [];
    }
}
