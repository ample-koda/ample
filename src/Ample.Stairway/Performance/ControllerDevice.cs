using NAudio.Midi;

namespace Ample.Stairway.Performance;

/// <summary>
/// A MIDI controller for the Perform screen (PF13): one input and, when the person picks one, one output for the lights. The devices come from the machine and nothing is named by a project;
/// messages arrive on the device's own thread and are handed to a callback (the window moves them to its own thread). Decoding is pure (<see cref="Decode"/>), so it is tested without a device.
/// </summary>
public sealed class ControllerDevice : IDisposable
{
    private readonly MidiIn? input;
    private readonly MidiOut? output;

    private ControllerDevice(MidiIn? input, MidiOut? output)
    {
        this.input = input;
        this.output = output;
    }

    /// <summary>Gets the names of the MIDI inputs of the machine.</summary>
    public static IReadOnlyList<string> Inputs => [.. Enumerable.Range(0, MidiIn.NumberOfDevices).Select(i => MidiIn.DeviceInfo(i).ProductName)];

    /// <summary>Gets the names of the MIDI outputs of the machine.</summary>
    public static IReadOnlyList<string> Outputs => [.. Enumerable.Range(0, MidiOut.NumberOfDevices).Select(i => MidiOut.DeviceInfo(i).ProductName)];

    /// <summary>Gets whether the lights can be sent (an output is open).</summary>
    public bool HasOutput => output is not null;

    /// <summary>Reads a raw MIDI message (status in the low byte, then the two data bytes) as a note or a controller change; null for anything else.</summary>
    /// <param name="raw">The packed message.</param>
    /// <returns>The message, or null.</returns>
    public static MidiMessage? Decode(int raw)
    {
        int status = raw & 0xFF, number = (raw >> 8) & 0x7F, value = (raw >> 16) & 0x7F, channel = status & 0x0F;
        return (status & 0xF0) switch
        {
            0x90 => new MidiMessage(MidiKind.Note, channel, number, value),   // a note on with velocity 0 is a note off: the value 0 says so
            0x80 => new MidiMessage(MidiKind.Note, channel, number, 0),
            0xB0 => new MidiMessage(MidiKind.Cc, channel, number, value),
            _ => null,
        };
    }

    /// <summary>Packs a message to send (a light is a note on with a velocity; velocity 0 turns it off).</summary>
    /// <param name="message">The message.</param>
    /// <returns>The packed message.</returns>
    public static int Encode(MidiMessage message) =>
        (message.Kind == MidiKind.Note ? 0x90 : 0xB0) | (message.Channel & 0x0F) | ((message.Number & 0x7F) << 8) | ((message.Value & 0x7F) << 16);

    /// <summary>Opens a controller.</summary>
    /// <param name="inputIndex">The input, or -1 for none.</param>
    /// <param name="outputIndex">The output for the lights, or -1 for none.</param>
    /// <param name="received">Gets every note and controller change (on the device's thread).</param>
    /// <returns>The device, or null when nothing could be opened (it is in use by another program, or the index is not there).</returns>
    public static ControllerDevice? Open(int inputIndex, int outputIndex, Action<MidiMessage> received)
    {
        ArgumentNullException.ThrowIfNull(received);
        MidiIn? input = null;
        MidiOut? output = null;
        try
        {
            if (inputIndex >= 0 && inputIndex < MidiIn.NumberOfDevices)
            {
                input = new MidiIn(inputIndex);
                input.MessageReceived += (_, e) =>
                {
                    if (Decode(e.RawMessage) is { } message) received(message);
                };
                input.Start();
            }

            if (outputIndex >= 0 && outputIndex < MidiOut.NumberOfDevices) output = new MidiOut(outputIndex);
            return input is null && output is null ? null : new ControllerDevice(input, output);
        }
        catch (NAudio.MmException)
        {
            input?.Dispose();
            output?.Dispose();
            return null;
        }
    }

    /// <summary>Sends a message to the output (a light).</summary>
    /// <param name="message">The message.</param>
    public void Send(MidiMessage message)
    {
        try
        {
            output?.Send(Encode(message));
        }
        catch (NAudio.MmException)
        {
            // a controller that went away: the lights stop, nothing else
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (input is not null)
        {
            input.Stop();
            input.Dispose();
        }

        output?.Dispose();
    }
}
