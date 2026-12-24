namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The keys, pads and knobs that are tied to something else than music (learned knobs, the pads of Perform), as a table that the thread of a driver can ask
/// without a lock or an allocation. It never changes: a new binding makes a new set.
/// </summary>
public sealed class ControlSet
{
    private readonly bool[] notes = new bool[16 * 128];
    private readonly bool[] controls = new bool[16 * 128];

    /// <summary>Initializes a new instance of the <see cref="ControlSet"/> class.</summary>
    /// <param name="bound">What is tied: whether it is a note (or a controller), the channel 1 to 16 and the number.</param>
    public ControlSet(IEnumerable<(bool Note, int Channel, int Number)> bound)
    {
        ArgumentNullException.ThrowIfNull(bound);
        foreach ((bool note, int channel, int number) in bound)
        {
            if (channel is >= 1 and <= 16 && number is >= 0 and <= 127) (note ? notes : controls)[((channel - 1) * 128) + number] = true;
        }
    }

    /// <summary>Gets the set with nothing in it.</summary>
    public static ControlSet Empty { get; } = new([]);

    /// <summary>The controls of the mappings of <see cref="KnobLearnState"/>, by their keys (<see cref="ControlKeys"/>).</summary>
    /// <param name="keys">The keys.</param>
    /// <returns>The set.</returns>
    public static ControlSet OfKeys(IEnumerable<string> keys) => new(keys.Select(ControlKeys.Read).OfType<(bool Note, int Channel, int Number)>());

    /// <summary>Whether a message comes from something that is tied.</summary>
    /// <param name="message">The message.</param>
    /// <returns>True for a note (on or off) or a controller in the set.</returns>
    public bool Has(LiveMidiMessage message)
    {
        if (message.Channel is < 1 or > 16 || message.Number is < 0 or > 127) return false;
        int at = ((message.Channel - 1) * 128) + message.Number;
        return message.Kind switch
        {
            LiveMidiKind.NoteOn or LiveMidiKind.NoteOff => notes[at],
            LiveMidiKind.Control => controls[at],
            _ => false,
        };
    }
}
