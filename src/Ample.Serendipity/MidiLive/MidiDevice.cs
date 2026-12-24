using System.Globalization;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.MidiLive;

/// <summary>One device as the person sees it, whatever ports Windows makes of it.</summary>
/// <param name="Name">The name, without what Windows puts around it.</param>
/// <param name="Inputs">Its inputs, the keys first.</param>
/// <param name="Outputs">The names of its outputs, the first port first.</param>
/// <param name="Profile">The special profile that fits it ("Launchkey"), or null.</param>
/// <param name="There">Whether it is connected to the machine now.</param>
public sealed record MidiDevice(string Name, IReadOnlyList<MidiPortInfo> Inputs, IReadOnlyList<string> Outputs, string? Profile, bool There)
{
    /// <summary>Gets the port that plays notes, or null for a device that only takes them.</summary>
    public MidiPortInfo? Keys => Inputs.Count > 0 ? Inputs[0] : null;

    /// <summary>Gets the name the choices of the device are kept under.</summary>
    public string Key => Inputs.Count > 0 ? Inputs[0].Name : Outputs.Count > 0 ? Outputs[0] : Name;

    /// <summary>Gets the output that takes notes and a clock, or null: never the one for the buttons and lights.</summary>
    public string? MusicOutput => Outputs.FirstOrDefault(o => !MidiPortNames.IsControlPort(o));
}

/// <summary>What is known of a device when its status is worked out.</summary>
/// <param name="On">Whether MIDI in is on.</param>
/// <param name="Active">Whether a message came in or went out just now.</param>
/// <param name="Sends">Whether the Studio sends it notes or a clock.</param>
/// <param name="ProfileFault">What is wrong with its profile, or null.</param>
public readonly record struct DeviceFacts(bool On, bool Active = false, bool Sends = false, string? ProfileFault = null);

/// <summary>Makes devices of ports, and says how they are. Pure.</summary>
public static class MidiDevices
{
    /// <summary>The most devices in the list.</summary>
    public const int Most = 64;

    /// <summary>The devices of the ports: the ones that are there in the order of the machine, then the ones that were used before.</summary>
    /// <param name="ports">The ports as they are now.</param>
    /// <param name="inputs">The names of the inputs.</param>
    /// <param name="outputs">The names of the outputs.</param>
    /// <param name="known">The names of the ports that are kept in the settings.</param>
    /// <param name="profiled">Whether a port is of a device with a profile, by its name or by what the person chose; null for the name alone.</param>
    /// <returns>The devices.</returns>
    public static IReadOnlyList<MidiDevice> Group(
        IReadOnlyList<MidiPortInfo> ports, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs, IEnumerable<string>? known = null,
        Func<string, bool>? profiled = null)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(outputs);
        profiled ??= name => LaunchkeyProtocol.PortOf(name) is not null;
        List<Made> devices = [];
        foreach (string name in inputs)
        {
            Find(devices, name, there: true).Inputs.Add(ports.FirstOrDefault(p => p.Name == name) ?? new MidiPortInfo(name, MidiPortRole.Off, false, null));
        }

        foreach (string name in outputs) Find(devices, name, there: true).Outputs.Add(name);
        foreach (string name in known ?? [])
        {
            if (devices.Count >= Most) break;
            Made made = Find(devices, name, there: false);
            if (!made.There) made.Inputs.Add(new MidiPortInfo(name, MidiPortRole.Off, false, null));
        }

        HashSet<string> names = [.. devices.Select(d => d.Name)];
        return
        [
            .. devices.Take(Most).Select(d => new MidiDevice(
                Shown(d.Name, names),
                [.. d.Inputs.OrderBy(p => MidiPortNames.PortNumber(p.Name))],
                [.. d.Outputs.OrderBy(MidiPortNames.PortNumber)],
                profiled(d.Port) ? "Launchkey" : null,
                d.There)),
        ];
    }

    /// <summary>The status of a device: that of its worst port. A port that is off is no fault.</summary>
    /// <param name="device">The device.</param>
    /// <param name="facts">What is known.</param>
    /// <returns>The status.</returns>
    public static DeviceStatus StatusOf(MidiDevice device, DeviceFacts facts)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!device.There) return DeviceStatus.NotConnected;
        if (device.Keys is null) return facts.Active ? DeviceStatus.Active : facts.Sends ? DeviceStatus.Connected : DeviceStatus.Ready;
        List<MidiPortInfo> used = [.. device.Inputs.Where(p => p.Role != MidiPortRole.Off)];
        if (used.Count == 0) return facts.Sends ? DeviceStatus.Connected : DeviceStatus.Off;
        if (!facts.On) return DeviceStatus.Ready;
        if (used[0].Error is not null) return DeviceStatus.Busy;
        if (used.Exists(p => p.Error is not null)) return DeviceStatus.Partial;
        if (facts.ProfileFault is not null) return DeviceStatus.Failed;
        return facts.Active ? DeviceStatus.Active : DeviceStatus.Connected;
    }

    /// <summary>What is wrong and what to do, or null when nothing is.</summary>
    /// <param name="device">The device.</param>
    /// <param name="status">Its status.</param>
    /// <returns>The sentence.</returns>
    public static string? Fault(MidiDevice device, DeviceStatus status)
    {
        ArgumentNullException.ThrowIfNull(device);
        switch (status)
        {
            case DeviceStatus.NotConnected:
                return "Not connected. It is used again when it is back.";
            case DeviceStatus.Busy:
                string why = device.Inputs.FirstOrDefault(p => p.Error is not null)?.Error ?? string.Empty;
                return why.Contains("another program", StringComparison.OrdinalIgnoreCase)
                    ? $"{device.Name} is in use by another program. Close that program, then try again."
                    : $"{device.Name} could not be opened: {why}";
            case DeviceStatus.Partial:
                return device.Profile is not null ? "The keys play. Lights, buttons and display are in use by another program."
                    : "The keys play. Another port of this device could not be opened.";
            case DeviceStatus.Failed:
                return $"The {device.Profile ?? "device"} stopped answering. It plays as a plain keyboard.";
            default:
                return null;
        }
    }

    /// <summary>The name of a control as it is printed on the device, or null when that is not known.</summary>
    /// <param name="device">The name of the device, or null.</param>
    /// <param name="key">The control (<see cref="ControlKeys"/>).</param>
    /// <returns>For example "Knob 1" or "Pad 5".</returns>
    public static string? ControlNameOf(string? device, string key)
    {
        if (LaunchkeyProtocol.PortOf(device) is null || ControlKeys.Read(key) is not { } control) return null;
        LiveMidiKind kind = control.Note ? LiveMidiKind.NoteOn : LiveMidiKind.Control;
        if (LaunchkeyProtocol.Read(kind, control.Channel, control.Number, 1) is not { } e) return null;
        return e.Kind switch
        {
            // the protocol counts the pads from the top left, the device and AMPLE from the bottom left
            LaunchkeyEventKind.Drum or LaunchkeyEventKind.Pad => string.Create(CultureInfo.InvariantCulture, $"Pad {(e.Index < 8 ? e.Index + 9 : e.Index - 7)}"),
            LaunchkeyEventKind.Knob or LaunchkeyEventKind.Turn => string.Create(CultureInfo.InvariantCulture, $"Knob {e.Index + 1}"),
            LaunchkeyEventKind.Button => (LaunchkeyButton)e.Index switch
            {
                LaunchkeyButton.BankUp => "Bank up",
                LaunchkeyButton.BankDown => "Bank down",
                LaunchkeyButton other => other.ToString(),
            },
            _ => null,
        };
    }

    /// <summary>What a port of a device is for, in words.</summary>
    /// <param name="device">The device.</param>
    /// <param name="port">The name of the port.</param>
    /// <returns>For example "Keys and pads".</returns>
    public static string PartOf(MidiDevice device, string port)
    {
        ArgumentNullException.ThrowIfNull(device);
        int number = MidiPortNames.PortNumber(port);
        if (number == 1) return "Keys and pads";
        return device.Profile is not null ? "Buttons, lights and display" : "Port " + number.ToString(CultureInfo.InvariantCulture);
    }

    // Windows writes "2- Keys" for a device it saw before on another plug; when "Keys" itself is there too the number tells them apart and stays
    private static string Shown(string name, HashSet<string> names) =>
        MidiPortNames.WithoutCount(name) is var plain && plain != name && !names.Contains(plain) ? plain : name;

    private static Made Find(List<Made> devices, string port, bool there)
    {
        if (devices.Find(d => MidiPortNames.SameDevice(d.Port, port)) is { } same) return same;
        Made made = new(MidiPortNames.DeviceOf(port), port, there);
        devices.Add(made);
        return made;
    }

    private sealed class Made(string name, string port, bool there)
    {
        public string Name => name;

        public string Port => port;

        public bool There => there;

        public List<MidiPortInfo> Inputs { get; } = [];

        public List<string> Outputs { get; } = [];
    }
}
