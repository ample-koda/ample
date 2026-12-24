using System.Diagnostics;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The one owner of the MIDI ports (B4): an input is opened once, however many parts of the Studio listen, and an output when something is first sent to it. A part
/// that needs ports asks for them with <see cref="Open"/> and gives them back; the ports are open while someone asked. The list is looked at every second: a device
/// that is plugged in is opened, one that is pulled out is closed (<see cref="Closed"/>), a port another program had is tried again. The messages come on the
/// threads of the driver; nothing here waits for a lock on that way.
/// </summary>
public sealed class MidiPorts : IMidiPorts, IDisposable
{
    /// <summary>How long closing waits for drivers that do not come back (milliseconds, for all of them together).</summary>
    public const int CloseMs = 250;

    /// <summary>The longest system exclusive message that is put together; a longer one is dropped.</summary>
    public const int LongestSysEx = 65_536;

    private readonly IMidiBackend backend;
    private readonly Func<string, MidiPortRole?> chosen;
    private readonly Func<long> now;
    private readonly bool watched;
    private readonly object structure = new();   // the list, opening and closing; never taken on a driver's thread
    private readonly bool aside;
    private readonly object outputGate = new();   // the list of the outputs; never held while a driver works
    private readonly List<string?> wanted = [];
    private readonly Dictionary<string, InPort> inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OutPort> outputs = new(StringComparer.Ordinal);
    private IReadOnlyList<string> rawInputs = [];
    private IReadOnlyList<string> rawOutputs = [];
    private Snapshot shown = new([], [], [], new Dictionary<string, MidiPortRole>(), new Dictionary<string, string>(), new Dictionary<string, InPort>());
    private IDeviceProfile[] profiles = [];
    private Timer? watch;
    private bool disposed;

    /// <summary>Initializes a new instance of the <see cref="MidiPorts"/> class. Nothing is opened yet.</summary>
    /// <param name="backend">The ports of the machine.</param>
    /// <param name="chosen">The role the person chose for a port, or null (read again at <see cref="Refresh"/>).</param>
    /// <param name="watched">Whether the list is looked at every second (a test calls <see cref="Refresh"/> itself).</param>
    /// <param name="now">The clock of the messages; null for <see cref="Stopwatch.GetTimestamp"/>.</param>
    /// <param name="aside">Whether every output has a thread of its own (the Studio); without it a message is sent by whoever sends it (a test that looks at once).</param>
    public MidiPorts(IMidiBackend backend, Func<string, MidiPortRole?>? chosen = null, bool watched = true, Func<long>? now = null, bool aside = false)
    {
        this.aside = aside;
        this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
        this.chosen = chosen ?? (_ => null);
        this.watched = watched;
        this.now = now ?? Stopwatch.GetTimestamp;
    }

    /// <inheritdoc/>
    public event Action<LiveMidiMessage>? Received;

    /// <inheritdoc/>
    public event Action<string, byte[]>? SysExReceived;

    /// <inheritdoc/>
    public event Action? Changed;

    /// <summary>Raised for every message that was sent, with the output, on the thread that sent it (the monitor). Without a listener it costs nothing.</summary>
    public event Action<string, byte[]>? Sent;

    /// <summary>Raised when an input that was open is closed (pulled out, switched off, nobody listens): what it holds down has to be let go.</summary>
    public event Action<string>? Closed;

    /// <inheritdoc/>
    public IReadOnlyList<MidiPortInfo> Ports => Volatile.Read(ref shown).Ports;

    /// <summary>Gets the names of the inputs of the machine.</summary>
    public IReadOnlyList<string> InputNames => Volatile.Read(ref shown).Inputs;

    /// <summary>Gets the names of the outputs of the machine.</summary>
    public IReadOnlyList<string> OutputNames => Volatile.Read(ref shown).Outputs;

    /// <summary>The role of an input.</summary>
    /// <param name="port">The name.</param>
    /// <returns>The role; off for a port that is not there.</returns>
    public MidiPortRole RoleOf(string port) => Volatile.Read(ref shown).Roles.TryGetValue(port, out MidiPortRole role) ? role : MidiPortRole.Off;

    /// <summary>The output a name sends to: the output itself, or the one that belongs to an input.</summary>
    /// <param name="port">The name of an input or an output.</param>
    /// <returns>The name of the output, or null.</returns>
    public string? OutputOf(string port) => Volatile.Read(ref shown).OutputOf.GetValueOrDefault(port);

    /// <summary>When the last message was sent to an output; the clock does not count.</summary>
    /// <param name="output">The name.</param>
    /// <returns>The time, 0 for none.</returns>
    public long LastSent(string output)
    {
        lock (outputGate) return outputs.TryGetValue(output, out OutPort? port) ? Volatile.Read(ref port.Activity) : 0;
    }

    /// <summary>How long the driver of an output has not come back from one message.</summary>
    /// <param name="port">The name of an input or an output.</param>
    /// <returns>Milliseconds; 0 when it is free.</returns>
    public long StuckMs(string port)
    {
        if (OutputOf(port) is not { } name) return 0;
        lock (outputGate) return outputs.GetValueOrDefault(name)?.Sender?.StuckMs ?? 0;
    }

    /// <inheritdoc/>
    public bool IsBusy(string port)
    {
        if (!Volatile.Read(ref shown).OutputOf.TryGetValue(port, out string? name)) return false;
        lock (outputGate) return outputs.GetValueOrDefault(name)?.Sender?.IsBusy == true;
    }

    /// <summary>Whether a message of a slot (<see cref="SendLatest"/>) still waits or is with the driver: its bytes are in use.</summary>
    /// <param name="port">The name of an input or an output.</param>
    /// <param name="slot">The slot.</param>
    /// <returns>True when it does.</returns>
    public bool IsWaiting(string port, int slot)
    {
        if (OutputOf(port) is not { } name) return false;
        lock (outputGate) return outputs.GetValueOrDefault(name)?.Sender?.IsWaiting(slot) == true;
    }

    /// <summary>When the last message of a port came in; the clock does not count.</summary>
    /// <param name="port">The name.</param>
    /// <returns>The time, 0 for none.</returns>
    public long LastActivity(string port) => Volatile.Read(ref shown).Open.TryGetValue(port, out InPort? open) ? Volatile.Read(ref open.Activity) : 0;

    /// <summary>Whether an input is open now.</summary>
    /// <param name="port">The name.</param>
    /// <returns>True when it is.</returns>
    public bool IsOpen(string port) => Volatile.Read(ref shown).Open.TryGetValue(port, out InPort? open) && open.Device is not null;

    /// <summary>Sets the devices that are more than a keyboard: they tell the role of their ports.</summary>
    /// <param name="devices">The profiles.</param>
    public void SetProfiles(IReadOnlyList<IDeviceProfile> devices)
    {
        Volatile.Write(ref profiles, [.. devices]);
        Refresh();
    }

    /// <summary>Asks for ports: they are open until the answer is disposed.</summary>
    /// <param name="port">One input, whatever its role; null for every input that is not switched off.</param>
    /// <returns>What gives them back.</returns>
    public IDisposable Open(string? port = null)
    {
        lock (structure)
        {
            wanted.Add(port);
            if (watched && !disposed) watch ??= new Timer(_ => Refresh(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        Refresh();
        return new Lease(() => GiveBack(port));
    }

    /// <summary>Follows the list of ports without opening an input (something is sent to an output): an output that was refused is tried again.</summary>
    /// <returns>What ends it.</returns>
    public IDisposable Follow() => Open(string.Empty);   // no port has an empty name

    /// <summary>Looks at the machine and the choices again: opens and closes what changed. Not to be called on a driver's thread.</summary>
    public void Refresh()
    {
        List<string> closed = [];
        bool changed;
        lock (structure)
        {
            IReadOnlyList<string> nextIn = disposed ? [] : backend.Inputs(), nextOut = disposed ? [] : backend.Outputs();
            HashSet<string> shifted = Shifted(rawInputs, nextIn);
            IReadOnlyList<string> names = MidiPortNames.Unique(nextIn), outs = MidiPortNames.Unique(nextOut);
            Dictionary<string, MidiPortRole> roles = new(StringComparer.Ordinal);
            foreach (string name in names) roles[name] = Role(name);
            foreach ((string name, InPort port) in inputs.ToList())
            {
                int at = IndexOf(names, name);
                if (at >= 0 && Wanted(name, roles[name]) && !shifted.Contains(nextIn[at])) continue;
                if (port.Close()) closed.Add(name);
                inputs.Remove(name);
            }

            for (int i = 0; i < names.Count; i++)
            {
                if (!Wanted(names[i], roles[names[i]])) continue;
                if (!inputs.TryGetValue(names[i], out InPort? port)) inputs[names[i]] = port = new InPort(this, names[i]);
                if (port.Device is null) port.Open(i);
            }

            CloseOutputs(nextOut, outs);
            rawInputs = nextIn;
            Snapshot next = Show(names, outs, roles);
            changed = !shown.Says(next);
            Volatile.Write(ref shown, next);
        }

        foreach (string name in closed) Closed?.Invoke(name);
        if (changed) Changed?.Invoke();
    }

    /// <inheritdoc/>
    public bool Send(string port, ReadOnlySpan<byte> message)
    {
        if (!IsWhole(message)) return false;
        Snapshot list = Volatile.Read(ref shown);
        if (!list.OutputOf.TryGetValue(port, out string? name)) return false;
        return SendTo(list, name, message.ToArray(), null);
    }

    /// <summary>Sends a message that only counts when it is the newest: one of the same slot that still waits is replaced and keeps its place in the queue.</summary>
    /// <param name="port">The name of an input or an output.</param>
    /// <param name="slot">The slot, chosen by the sender.</param>
    /// <param name="message">One whole message. It is not copied: do not write in it until <see cref="IsWaiting"/> is false.</param>
    /// <returns>False when the port is not there, failed before, or has too much to do.</returns>
    public bool SendLatest(string port, int slot, byte[] message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Snapshot list = Volatile.Read(ref shown);
        return IsWhole(message) && list.OutputOf.TryGetValue(port, out string? name) && SendTo(list, name, message, slot);
    }

    // true: the message was sent, or it is with the thread of the output; that the driver refuses it is known at the next one
    private bool SendTo(Snapshot list, string name, byte[] message, int? slot)
    {
        OutPort? output;
        lock (outputGate)
        {
            if (disposed) return false;
            if (!outputs.TryGetValue(name, out output)) outputs[name] = output = new OutPort();
            if (output.Refused || output.Sender?.Refused == true) return false;   // tried again at the next look at the list
            if (aside)
            {
                output.Sender ??= new OutputSender(name, () => backend.OpenOutput(IndexOf(list.Outputs, name)), done => Went(output, name, done));
                return output.Sender.Post(message, slot);
            }
        }

        lock (output)
        {
            try
            {
                output.Device ??= backend.OpenOutput(IndexOf(list.Outputs, name));
                if (message[0] == 0xF0) output.Device.Send(message);
                else output.Device.Send(message[0] | (message.Length > 1 ? message[1] << 8 : 0) | (message.Length > 2 ? message[2] << 16 : 0));
            }
            catch (MidiPortException)
            {
                output.Device?.Dispose();
                output.Device = null;
                output.Refused = true;
                return false;
            }
        }

        Went(output, name, message);
        return true;
    }

    private void Went(OutPort output, string name, byte[] message)
    {
        if (message[0] != 0xF8) Volatile.Write(ref output.Activity, now());
        Sent?.Invoke(name, message);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (structure)
        {
            lock (outputGate) disposed = true;
            watch?.Dispose();
            watch = null;
        }

        Refresh();   // the list is empty now: everything is closed
    }

    // one whole message: a status with its data bytes, or F0 to F7
    private static bool IsWhole(ReadOnlySpan<byte> message)
    {
        if (message.Length == 0 || message[0] < 0x80) return false;
        if (message[0] == 0xF0) return message.Length is >= 2 and <= LongestSysEx && message[^1] == 0xF7 && !message[1..^1].ContainsAnyInRange((byte)0x80, (byte)0xFF);
        int length = message[0] switch
        {
            0xF2 => 3,
            0xF1 or 0xF3 => 2,
            >= 0xF0 => 1,
            >= 0xC0 and < 0xE0 => 2,
            _ => 3,
        };
        return message.Length == length && !message[1..].ContainsAnyInRange((byte)0x80, (byte)0xFF);
    }

    // names that more than one device has, of which one came or went: which of them it was cannot be seen, so all of them are opened again
    private static HashSet<string> Shifted(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        HashSet<string> shifted = new(StringComparer.Ordinal);
        foreach (string name in after.Distinct())
        {
            int was = before.Count(n => n == name);
            if (was > 0 && was != after.Count(n => n == name)) shifted.Add(name);
        }

        return shifted;
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++) if (names[i] == name) return i;
        return -1;
    }

    private void GiveBack(string? port)
    {
        lock (structure)
        {
            wanted.Remove(port);
            if (wanted.Count == 0)
            {
                watch?.Dispose();
                watch = null;
            }
        }

        Refresh();
    }

    // what the device says about its port goes before the choice: the port of the buttons and lights of a Launchkey can be off, never a keyboard (B5)
    private MidiPortRole Role(string name)
    {
        MidiPortRole? device = null, choice = chosen(name);
        foreach (IDeviceProfile profile in Volatile.Read(ref profiles)) device ??= profile.RoleOf(name);
        if (choice == MidiPortRole.Off || device == MidiPortRole.Off) return MidiPortRole.Off;
        return MidiPortNames.IsControlPort(name) || device == MidiPortRole.Control ? MidiPortRole.Control : choice ?? MidiPortRole.Keyboard;
    }

    private bool Wanted(string name, MidiPortRole role) => wanted.Contains(name) || (role != MidiPortRole.Off && wanted.Contains(null));

    private void CloseOutputs(IReadOnlyList<string> raw, IReadOnlyList<string> names)
    {
        List<OutPort> ended = [];
        lock (outputGate)
        {
            HashSet<string> shifted = Shifted(rawOutputs, raw);
            foreach ((string name, OutPort output) in outputs.ToList())
            {
                int at = IndexOf(names, name);
                if (at >= 0 && !shifted.Contains(raw[at]) && !output.Refused && output.Sender?.Refused != true) continue;
                output.Sender?.End(gone: !disposed);   // the Studio closes: the last messages still go out
                ended.Add(output);
                outputs.Remove(name);
            }

            rawOutputs = raw;
        }

        // all of them have one moment together; a driver that does not come back is left behind
        long until = Environment.TickCount64 + CloseMs;
        foreach (OutPort output in ended)
        {
            output.Sender?.Ended((int)Math.Max(0, until - Environment.TickCount64));
            output.Device?.Dispose();
        }
    }

    private Snapshot Show(IReadOnlyList<string> names, IReadOnlyList<string> outs, Dictionary<string, MidiPortRole> roles)
    {
        Dictionary<string, string> outputOf = new(StringComparer.Ordinal);
        foreach (string name in outs) outputOf[name] = name;
        foreach (string name in names) if (MidiPortNames.OutputOf(name, outs) is { } output) outputOf[name] = output;
        List<MidiPortInfo> ports =
            [.. names.Select(n => new MidiPortInfo(n, roles[n], outputOf.ContainsKey(n), inputs.TryGetValue(n, out InPort? open) ? open.Error : null))];
        HashSet<string> paired = [.. names.Where(outputOf.ContainsKey).Select(n => outputOf[n])];
        ports.AddRange(outs.Where(o => !paired.Contains(o)).Select(o => new MidiPortInfo(o, MidiPortRole.Off, true, null)));
        return new Snapshot(ports, names, outs, roles, outputOf, new Dictionary<string, InPort>(inputs, StringComparer.Ordinal));
    }

    private sealed class Snapshot(
        IReadOnlyList<MidiPortInfo> ports,
        IReadOnlyList<string> inputs,
        IReadOnlyList<string> outputs,
        IReadOnlyDictionary<string, MidiPortRole> roles,
        IReadOnlyDictionary<string, string> outputOf,
        IReadOnlyDictionary<string, InPort> open)
    {
        private readonly HashSet<string> live = [.. open.Where(p => p.Value.Device is not null).Select(p => p.Key)];

        public IReadOnlyList<MidiPortInfo> Ports => ports;

        public IReadOnlyList<string> Inputs => inputs;

        public IReadOnlyList<string> Outputs => outputs;

        public IReadOnlyDictionary<string, MidiPortRole> Roles => roles;

        public IReadOnlyDictionary<string, string> OutputOf => outputOf;

        public IReadOnlyDictionary<string, InPort> Open => open;

        public bool Says(Snapshot other) => ports.SequenceEqual(other.Ports) && outputs.SequenceEqual(other.Outputs) && live.SetEquals(other.live);
    }

    private sealed class OutPort
    {
        public IMidiOutput? Device { get; set; }

        public OutputSender? Sender { get; set; }

        public bool Refused { get; set; }

        public long Activity;
    }

    private sealed class Lease(Action end) : IDisposable
    {
        private Action? ending = end;

        public void Dispose() => Interlocked.Exchange(ref ending, null)?.Invoke();
    }

    private sealed class InPort(MidiPorts owner, string name)
    {
        public long Activity;
        private readonly List<byte> pieces = [];
        private volatile bool closed;
        private bool skipping;

        public IDisposable? Device { get; private set; }

        public string? Error { get; private set; }

        public void Open(int index)
        {
            try
            {
                Device = owner.backend.OpenInput(index, Message, SysEx);
                Error = null;
            }
            catch (MidiPortException ex)
            {
                Error = ex.Message;
            }
        }

        // true when it was open
        public bool Close()
        {
            closed = true;
            if (Device is not { } device) return false;
            Device = null;
            if (!owner.aside) device.Dispose();
            else if (!Task.Run(device.Dispose).Wait(CloseMs)) return true;   // the driver does not come back: it is left behind
            return true;
        }

        private void Message(int raw)
        {
            if (closed) return;
            long at = owner.now();
            if (MidiDecoder.Read(name, raw, at) is not { } message) return;
            if (message.Kind != LiveMidiKind.Clock) Volatile.Write(ref Activity, at);
            owner.Received?.Invoke(message);
        }

        private void SysEx(byte[] bytes)
        {
            if (closed || bytes.Length == 0) return;
            if (bytes[0] == 0xF0)
            {
                pieces.Clear();
                skipping = false;
            }
            else if (pieces.Count == 0)
            {
                return;   // the rest of a message whose start was not heard
            }

            if (pieces.Count + bytes.Length > LongestSysEx) skipping = true;
            if (!skipping) pieces.AddRange(bytes);
            if (bytes[^1] != 0xF7 && !LaunchkeyProtocol.IsBitmapAnswer([.. pieces])) return;   // that one is printed without its end (p20)
            byte[] whole = [.. pieces];
            pieces.Clear();
            if (skipping) return;
            Volatile.Write(ref Activity, owner.now());
            owner.SysExReceived?.Invoke(name, whole);
        }
    }
}
