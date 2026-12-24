namespace Ample.Serendipity.MidiLive;

/// <summary>What the choice of a clock source was, and the devices that got our clock until then: enough to go back.</summary>
/// <param name="Source">The port that led, or empty for AMPLE.</param>
/// <param name="Follow">Whether the tempo was followed.</param>
/// <param name="SentTo">The ports whose clock was switched off.</param>
public sealed record ClockUndo(string Source, bool Follow, IReadOnlyList<string> SentTo);

/// <summary>
/// The one rule of the clocks: a device leads or follows, never both (it would follow itself). The panel, the file from disk and the clock that is followed all ask
/// here. Pure.
/// </summary>
public static class ClockChoice
{
    /// <summary>Whether our clock may be sent to a port with the source that is chosen.</summary>
    /// <param name="settings">The choices.</param>
    /// <param name="port">The name of an output.</param>
    /// <param name="outputOf">The output that belongs to an input (<see cref="MidiPorts.OutputOf"/>), or null when it is not known.</param>
    /// <returns>False for a port of the device that leads.</returns>
    public static bool MaySend(MidiSettings settings, string port, Func<string, string?>? outputOf = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string source = settings.ClockInPort;
        if (source.Length == 0) return true;
        return !MidiPortNames.SameDevice(source, port) && (outputOf?.Invoke(source) ?? source) != (outputOf?.Invoke(port) ?? port);
    }

    /// <summary>Holds the choices to the rule: the source wins, its device gets no clock any more.</summary>
    /// <param name="settings">The choices.</param>
    /// <param name="outputOf">The output that belongs to an input, or null when it is not known.</param>
    /// <returns>The ports whose clock was switched off.</returns>
    public static IReadOnlyList<string> Settle(MidiSettings settings, Func<string, string?>? outputOf = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        List<string> off = [.. settings.Ports.Where(p => p.Value.ClockOut && !MaySend(settings, p.Key, outputOf)).Select(p => p.Key)];
        foreach (string port in off) settings.Ports[port].ClockOut = false;
        return off;
    }

    /// <summary>Chooses who leads, and holds the rest to it.</summary>
    /// <param name="settings">The choices.</param>
    /// <param name="source">The port that leads, or empty for AMPLE.</param>
    /// <param name="outputOf">The output that belongs to an input, or null when it is not known.</param>
    /// <returns>What brings the choices of before back.</returns>
    public static ClockUndo Choose(MidiSettings settings, string source, Func<string, string?>? outputOf = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        (string was, bool followed) = (settings.ClockInPort, settings.FollowClock);
        settings.ClockInPort = source ?? string.Empty;
        settings.FollowClock = settings.ClockInPort.Length > 0;
        return new ClockUndo(was, followed, Settle(settings, outputOf));
    }

    /// <summary>Goes back to what was chosen before: the source and the clocks that were sent, together.</summary>
    /// <param name="settings">The choices.</param>
    /// <param name="undo">What it was.</param>
    /// <param name="outputOf">The output that belongs to an input, or null when it is not known.</param>
    public static void Undo(MidiSettings settings, ClockUndo undo, Func<string, string?>? outputOf = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(undo);
        (settings.ClockInPort, settings.FollowClock) = (undo.Source, undo.Follow);
        foreach (string port in undo.SentTo) settings.PortOf(port).ClockOut = true;
        Settle(settings, outputOf);
    }

    /// <summary>What is said after a choice that switched a clock off, or null when nothing was switched off.</summary>
    /// <param name="settings">The choices as they are now.</param>
    /// <param name="undo">What <see cref="Choose"/> gave.</param>
    /// <returns>The sentence.</returns>
    public static string? Said(MidiSettings settings, ClockUndo undo)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(undo);
        return undo.SentTo.Count == 0 ? null : $"AMPLE now follows {MidiPortNames.DeviceOf(settings.ClockInPort)}, so it no longer sends its clock there.";
    }
}
