using NAudio.Midi;

namespace Ample.Serendipity.Playback;

/// <summary>
/// A MIDI keyboard as the input of Fuse (W36): the first MIDI input device of the machine (or the one asked for); its note ons and offs go to a callback on the
/// device's own thread. Nothing is installed or named by a project: the device list comes from the machine.
/// </summary>
public sealed class MidiInput : IDisposable
{
    private readonly MidiIn device;

    private MidiInput(int index, Action<int, int> note, Action<int, int>? wheel)
    {
        DeviceName = MidiIn.DeviceInfo(index).ProductName;
        device = new MidiIn(index);
        device.MessageReceived += (_, e) =>
        {
            StudioActivity.Shared.Midi(DeviceName, e.RawMessage);
            int listen = Volatile.Read(ref channel);
            if (listen != 0 && e.MidiEvent is { } heard && heard.Channel != listen) return;   // one channel, or all (0)
            switch (e.MidiEvent)
            {
                case NoteOnEvent on when on.Velocity > 0:
                    note(on.NoteNumber, on.Velocity);
                    break;
                case NoteEvent off when off.CommandCode is MidiCommandCode.NoteOff or MidiCommandCode.NoteOn:
                    note(off.NoteNumber, 0);
                    break;
                case PitchWheelChangeEvent bent:
                    wheel?.Invoke(bent.Channel, bent.Pitch);   // the channel 1 to 16 and the wheel 0 to 16383 (8192 is the middle)
                    break;
            }
        };
        device.Start();
    }

    private int channel;

    /// <summary>Gets or sets the one channel that is listened to (1 to 16), or 0 for all (the MIDI channel of the on-screen keyboard).</summary>
    public int Channel
    {
        get => Volatile.Read(ref channel);
        set => Volatile.Write(ref channel, Math.Clamp(value, 0, 16));
    }

    /// <summary>Gets the name of the device.</summary>
    public string DeviceName { get; }

    /// <summary>Gets the names of the MIDI input devices of the machine.</summary>
    public static IReadOnlyList<string> Devices => [.. Enumerable.Range(0, MidiIn.NumberOfDevices).Select(i => MidiIn.DeviceInfo(i).ProductName)];

    /// <summary>Opens a device, or null when the machine has none (or it is in use).</summary>
    /// <param name="note">Gets the pitch and velocity of every note (0 is off).</param>
    /// <param name="index">The device, 0 for the first.</param>
    /// <param name="wheel">Gets the channel and the value of every pitch wheel message, or null.</param>
    /// <returns>The input, or null.</returns>
    public static MidiInput? Open(Action<int, int> note, int index = 0, Action<int, int>? wheel = null)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (index < 0 || index >= MidiIn.NumberOfDevices) return null;
        try
        {
            return new MidiInput(index, note, wheel);
        }
        catch (NAudio.MmException)
        {
            return null;   // in use by another program
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        device.Stop();
        device.Dispose();
        StudioActivity.Shared.MidiClosed(DeviceName);
    }
}
