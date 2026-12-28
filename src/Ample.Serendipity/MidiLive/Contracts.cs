namespace Ample.Serendipity.MidiLive;

/// <summary>What a live MIDI message is.</summary>
public enum LiveMidiKind
{
    /// <summary>A key or pad went down: Number is the pitch, Value the velocity (1 to 127).</summary>
    NoteOn,

    /// <summary>A key or pad went up (also a note on with velocity 0): Number is the pitch, Value the release velocity.</summary>
    NoteOff,

    /// <summary>Pressure on one key or pad: Number is the pitch, Value 0 to 127.</summary>
    PolyPressure,

    /// <summary>Pressure of a whole channel: Value 0 to 127.</summary>
    ChannelPressure,

    /// <summary>A controller: Number is the controller, Value 0 to 127 (the sustain pedal is controller 64).</summary>
    Control,

    /// <summary>A program change: Value is the program, 0 to 127.</summary>
    Program,

    /// <summary>The pitch wheel: Value 0 to 16383, 8192 is the middle.</summary>
    Bend,

    /// <summary>The clock, 24 in a quarter note.</summary>
    Clock,

    /// <summary>Start from the beginning.</summary>
    Start,

    /// <summary>Continue from where it stopped.</summary>
    Continue,

    /// <summary>Stop.</summary>
    Stop,

    /// <summary>The song position: Value is the number of sixteenth notes, 0 to 16383.</summary>
    SongPosition,
}

/// <summary>One live message, from a port, the screen keys or the computer keys.</summary>
/// <param name="Port">The name of the port (<see cref="LivePorts.Screen"/> and <see cref="LivePorts.Computer"/> for the keys of the Studio itself).</param>
/// <param name="Kind">What it is.</param>
/// <param name="Channel">The channel, 1 to 16; 0 for a message of the whole port (clock, start, continue, stop, song position).</param>
/// <param name="Number">The pitch or the controller; 0 for the kinds that have none.</param>
/// <param name="Value">The value, in the unit of the kind.</param>
/// <param name="Ticks">When it came in, as <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>.</param>
public readonly record struct LiveMidiMessage(string Port, LiveMidiKind Kind, int Channel, int Number, int Value, long Ticks);

/// <summary>The names of the ports that are not hardware.</summary>
public static class LivePorts
{
    /// <summary>The keys on the screen.</summary>
    public const string Screen = "screen";

    /// <summary>The keys of the computer keyboard.</summary>
    public const string Computer = "computer";

    /// <summary>The pads on the screen: channel 10 is the drums.</summary>
    public const string Pads = "pads";
}

/// <summary>What a port is used for.</summary>
public enum MidiPortRole
{
    /// <summary>Not opened.</summary>
    Off,

    /// <summary>Its notes are music.</summary>
    Keyboard,

    /// <summary>Its messages are buttons, knobs and lights, never music.</summary>
    Control,
}

/// <summary>A MIDI port of the machine.</summary>
/// <param name="Name">The name, unique in the list (a second port with the same name gets a number).</param>
/// <param name="Role">What it is used for.</param>
/// <param name="HasOutput">Whether messages can be sent to it.</param>
/// <param name="Error">Why it could not be opened (in use by another program), or null.</param>
public sealed record MidiPortInfo(string Name, MidiPortRole Role, bool HasOutput, string? Error);

/// <summary>The one owner of the MIDI ports: every port is opened once, everything else listens here.</summary>
public interface IMidiPorts
{
    /// <summary>Raised for every message of an open port, on the thread of the driver: a handler returns at once and does not touch the window.</summary>
    event Action<LiveMidiMessage>? Received;

    /// <summary>Raised for a whole system exclusive message (F0 to F7), with the port, on the thread of the driver.</summary>
    event Action<string, byte[]>? SysExReceived;

    /// <summary>Raised when a port came, went, was opened or could not be opened.</summary>
    event Action? Changed;

    /// <summary>Gets the ports as they are now.</summary>
    IReadOnlyList<MidiPortInfo> Ports { get; }

    /// <summary>Sends a short message or a whole system exclusive message.</summary>
    /// <param name="port">The name of the port.</param>
    /// <param name="message">The bytes.</param>
    /// <returns>False when the port is gone, has no output or refused it.</returns>
    bool Send(string port, ReadOnlySpan<byte> message);

    /// <summary>Whether something that was sent to a port did not leave yet.</summary>
    /// <param name="port">The name of the port.</param>
    /// <returns>True while it waits or the driver has it.</returns>
    bool IsBusy(string port) => false;
}

/// <summary>Where a note goes.</summary>
public enum LiveTarget
{
    /// <summary>Nowhere (the message was used for something else).</summary>
    None,

    /// <summary>The chosen block, or the own sound of the keyboard.</summary>
    Melody,

    /// <summary>The drums of the song.</summary>
    Drums,
}

/// <summary>A sound that is played live. Every method can be called from any thread, takes no lock and allocates nothing.</summary>
public interface ILiveInstrument
{
    /// <summary>Starts a note.</summary>
    /// <param name="channel">The channel, 1 to 16: bend, controllers and pressure work per channel.</param>
    /// <param name="pitch">The pitch, 0 to 127.</param>
    /// <param name="velocity">The velocity, 1 to 127.</param>
    /// <param name="ticks">When it was played (<see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>).</param>
    void NoteOn(int channel, int pitch, int velocity, long ticks);

    /// <summary>Lets go of a note: its release sounds.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="ticks">When it was let go.</param>
    void NoteOff(int channel, int pitch, long ticks);

    /// <summary>Bends a channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="semitones">The bend in semitones.</param>
    void Bend(int channel, double semitones);

    /// <summary>Moves a controller (1 is the modulation).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="controller">The controller.</param>
    /// <param name="value">0 to 127.</param>
    void Control(int channel, int controller, int value);

    /// <summary>Presses on a sounding note, or on the whole channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="pitch">The pitch, or -1 for the whole channel.</param>
    /// <param name="value">0 to 127.</param>
    void Pressure(int channel, int pitch, int value);

    /// <summary>Lets go of every note and puts bend, controllers and pressure back.</summary>
    void AllNotesOff();

    /// <summary>
    /// Silence at once: also what still rings, the release of a note and the tail of its effects. A person presses it: it may start work beside the caller.
    /// </summary>
    void AllSoundOff() => AllNotesOff();
}

/// <summary>
/// A view that takes the notes itself while it has the keyboard (a pattern of the Tracker writes and plays them): the router gives them to it before the melody and the
/// drums, and nothing else plays, lights or records them. Bend, controllers and pressure stay with the melody.
/// </summary>
public interface ILiveFront : ILiveInstrument
{
    /// <summary>A program change of a device.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="program">The program, 0 to 127.</param>
    void Program(int channel, int program);
}

/// <summary>Gives the sound for a target. Called on the window's thread when the chosen block, the song or the own sound changes, never per note.</summary>
public interface ILiveInstruments
{
    /// <summary>Gets the sound of a target; it is ready to play when this returns.</summary>
    /// <param name="target">Melody or drums.</param>
    /// <param name="song">The song that is shown, or null.</param>
    /// <param name="block">The chosen block, or null.</param>
    /// <param name="ownProgram">The own General MIDI program of the keyboard, 0 to 127.</param>
    /// <returns>The sound, or null when no device could be opened.</returns>
    ILiveInstrument? For(LiveTarget target, SongDocument? song, string? block, int ownProgram);
}

/// <summary>A message after the router: what it is and where it went.</summary>
/// <param name="Message">The message (a note has the pitch that sounds: transposed, or mapped to a drum).</param>
/// <param name="Target">Where it went.</param>
/// <param name="Block">The block it plays, or null for the own sound.</param>
public readonly record struct RoutedMidi(LiveMidiMessage Message, LiveTarget Target, string? Block)
{
    /// <summary>Gets what sounded, for a note that is struck; null when nobody said it.</summary>
    public LiveSound? Sound { get; init; }
}

/// <summary>Records what the router played.</summary>
public interface ILiveTake
{
    /// <summary>Takes a message, on the thread it came in on: returns at once.</summary>
    /// <param name="routed">The message.</param>
    void Hear(RoutedMidi routed);
}

/// <summary>What the buttons of a device and MIDI start and stop do in the Studio. Called on the window's thread.</summary>
public interface IStudioTransport
{
    /// <summary>Gets a value indicating whether the song plays.</summary>
    bool IsPlaying { get; }

    /// <summary>Gets a value indicating whether a take is recorded.</summary>
    bool IsRecording { get; }

    /// <summary>Gets the tempo at the playhead, in beats per minute.</summary>
    double Tempo { get; }

    /// <summary>Gets the position in beats (quarter notes) from the start of the song.</summary>
    double PositionBeats { get; }

    /// <summary>
    /// Gets a value indicating whether the sound of the song is being made again: until it is there <see cref="IsPlaying"/> can be false for a moment and the place can
    /// start elsewhere, although nobody stopped or jumped.
    /// </summary>
    bool IsRemaking => false;

    /// <summary>Gets how many times the person jumped to another place, or null when the transport cannot tell.</summary>
    int? Jumps => null;

    /// <summary>Gets the song that plays, or null when that is not known now.</summary>
    object? Song => null;

    /// <summary>Raised when one of the values changed by a play, a stop, a seek or a recording.</summary>
    event Action? Changed;

    /// <summary>Plays from the playhead.</summary>
    void Play();

    /// <summary>Stops.</summary>
    void Stop();

    /// <summary>Starts or stops a take.</summary>
    void ToggleRecord();

    /// <summary>Moves the playhead.</summary>
    /// <param name="beats">The position in beats.</param>
    void Seek(double beats);
}

/// <summary>A device that is more than a keyboard. A profile is part of the Studio, never of a song or a project.</summary>
public interface IDeviceProfile : IDisposable
{
    /// <summary>Gets the name for the settings ("Launchkey").</summary>
    string Name { get; }

    /// <summary>Tells the role of a port of this device.</summary>
    /// <param name="port">The name of the port.</param>
    /// <returns>The role, or null when the port is not of this device.</returns>
    MidiPortRole? RoleOf(string port);

    /// <summary>Looks at a message before the router, on the thread of the driver.</summary>
    /// <param name="message">The message.</param>
    /// <returns>True when the profile used it: it then plays nothing and is not learned.</returns>
    bool Handle(LiveMidiMessage message);
}
