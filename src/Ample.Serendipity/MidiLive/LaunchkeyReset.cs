namespace Ample.Serendipity.MidiLive;

/// <summary>
/// Puts a Launchkey back in its own mode when the integration is off (M25, LK8): after a crash it may still be in DAW mode, and then its pads and buttons do not
/// play. Two messages, once; the device is not taken over and nothing is read from it. Only while MIDI in is on, and only to the DAW port of a Launchkey MK4.
/// Make one at the start when the integration is off, and call <see cref="Look"/> then and whenever the ports change.
/// </summary>
/// <param name="ports">The ports.</param>
public sealed class LaunchkeyReset(IMidiPorts ports)
{
    /// <summary>Gets a value indicating whether the device was put back (or a profile took it over: then nothing is left to do).</summary>
    public bool Done { get; private set; }

    /// <summary>What the MIDI devices window says when the device cannot be put back now, or null.</summary>
    /// <param name="inputs">The names of the inputs of the machine.</param>
    /// <param name="midiOn">Whether MIDI in is on.</param>
    /// <param name="integration">Whether the integration is on.</param>
    /// <returns>The line.</returns>
    public static string? Hint(IEnumerable<string> inputs, bool midiOn, bool integration)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        bool there = inputs.Any(name => LaunchkeyProtocol.PortOf(name) is not null);
        return there && !midiOn && !integration ? "Launchkey: turn MIDI in on, or unplug it, when its pads and buttons do nothing after a crash." : null;
    }

    /// <summary>Sends the two messages when the port is there and they were not sent yet.</summary>
    /// <returns>True when they were sent now.</returns>
    public bool Look()
    {
        if (Done) return false;
        MidiPortInfo? port = ports.Ports.FirstOrDefault(p =>
            p is { Role: MidiPortRole.Control, HasOutput: true, Error: null } && LaunchkeyProtocol.PortOf(p.Name) is { Role: MidiPortRole.Control });
        if (port is null || !ports.Send(port.Name, LaunchkeyProtocol.Drums(false)) || !ports.Send(port.Name, LaunchkeyProtocol.Daw(false))) return false;
        Done = true;
        return true;
    }
}
