namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The short MIDI messages, read and written: every channel message, the clock, start, continue, stop and the song position. Pure. The twin of
/// <c>readLive</c> in <c>web/lib/midi-message.mjs</c>; both are held to <c>spec-tests/twins/midi-message.json</c>.
/// </summary>
public static class MidiDecoder
{
    /// <summary>The controller of the sustain pedal.</summary>
    public const int Sustain = 64;

    /// <summary>The controller that cuts every sound of a channel.</summary>
    public const int AllSoundOff = 120;

    /// <summary>The controller that lets go of every note of a channel.</summary>
    public const int AllNotesOff = 123;

    /// <summary>The middle of the pitch wheel.</summary>
    public const int BendMiddle = 8192;

    /// <summary>Reads a short message.</summary>
    /// <param name="port">The name of the port it came in on.</param>
    /// <param name="raw">The message: the status in the low byte, then the two data bytes.</param>
    /// <param name="ticks">When it came in.</param>
    /// <returns>The message, or null for a data byte, system exclusive and the system messages the Studio has no use for (active sensing, tune request).</returns>
    public static LiveMidiMessage? Read(string port, int raw, long ticks)
    {
        int status = raw & 0xFF, a = (raw >> 8) & 0x7F, b = (raw >> 16) & 0x7F;
        if (status < 0x80) return null;
        if (status >= 0xF0)
        {
            return status switch
            {
                0xF2 => new LiveMidiMessage(port, LiveMidiKind.SongPosition, 0, 0, (b << 7) | a, ticks),
                0xF8 => new LiveMidiMessage(port, LiveMidiKind.Clock, 0, 0, 0, ticks),
                0xFA => new LiveMidiMessage(port, LiveMidiKind.Start, 0, 0, 0, ticks),
                0xFB => new LiveMidiMessage(port, LiveMidiKind.Continue, 0, 0, 0, ticks),
                0xFC => new LiveMidiMessage(port, LiveMidiKind.Stop, 0, 0, 0, ticks),
                _ => null,
            };
        }

        int channel = (status & 0x0F) + 1;
        return (status & 0xF0) switch
        {
            0x90 when b > 0 => new LiveMidiMessage(port, LiveMidiKind.NoteOn, channel, a, b, ticks),
            0x90 => new LiveMidiMessage(port, LiveMidiKind.NoteOff, channel, a, 0, ticks),   // a note on with velocity 0 lets go
            0x80 => new LiveMidiMessage(port, LiveMidiKind.NoteOff, channel, a, b, ticks),
            0xA0 => new LiveMidiMessage(port, LiveMidiKind.PolyPressure, channel, a, b, ticks),
            0xB0 => new LiveMidiMessage(port, LiveMidiKind.Control, channel, a, b, ticks),
            0xC0 => new LiveMidiMessage(port, LiveMidiKind.Program, channel, 0, a, ticks),
            0xD0 => new LiveMidiMessage(port, LiveMidiKind.ChannelPressure, channel, 0, a, ticks),
            _ => new LiveMidiMessage(port, LiveMidiKind.Bend, channel, 0, (b << 7) | a, ticks),
        };
    }

    /// <summary>Writes a message as its bytes (the other way of <see cref="Read"/>).</summary>
    /// <param name="message">The message.</param>
    /// <param name="bytes">Room for three bytes.</param>
    /// <returns>How many bytes it has: 1, 2 or 3.</returns>
    public static int Write(LiveMidiMessage message, Span<byte> bytes)
    {
        int channel = (message.Channel - 1) & 0x0F;
        byte number = (byte)(message.Number & 0x7F), value = (byte)(message.Value & 0x7F), high = (byte)((message.Value >> 7) & 0x7F);
        (int status, byte first, byte second, int length) = message.Kind switch
        {
            LiveMidiKind.NoteOn => (0x90 | channel, number, value, 3),
            LiveMidiKind.NoteOff => (0x80 | channel, number, value, 3),
            LiveMidiKind.PolyPressure => (0xA0 | channel, number, value, 3),
            LiveMidiKind.Control => (0xB0 | channel, number, value, 3),
            LiveMidiKind.Program => (0xC0 | channel, value, (byte)0, 2),
            LiveMidiKind.ChannelPressure => (0xD0 | channel, value, (byte)0, 2),
            LiveMidiKind.Bend => (0xE0 | channel, value, high, 3),
            LiveMidiKind.SongPosition => (0xF2, value, high, 3),
            LiveMidiKind.Clock => (0xF8, (byte)0, (byte)0, 1),
            LiveMidiKind.Start => (0xFA, (byte)0, (byte)0, 1),
            LiveMidiKind.Continue => (0xFB, (byte)0, (byte)0, 1),
            _ => (0xFC, (byte)0, (byte)0, 1),
        };
        bytes[0] = (byte)status;
        if (length > 1) bytes[1] = first;
        if (length > 2) bytes[2] = second;
        return length;
    }

    /// <summary>Whether a message is on the channel that is listened to. A message of the whole port always is.</summary>
    /// <param name="message">The message.</param>
    /// <param name="channel">1 to 16 for one channel; anything else is all of them.</param>
    /// <returns>True when it is heard.</returns>
    public static bool OnChannel(LiveMidiMessage message, int channel) =>
        channel is not (>= 1 and <= 16) || message.Channel == 0 || message.Channel == channel;
}
