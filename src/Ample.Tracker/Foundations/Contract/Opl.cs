namespace Ample.Tracker.Foundations;

/// <summary>An OPL3 chip: registers in, sound out. Integers only, so every machine gives the same bits.</summary>
public sealed partial class Opl3Chip
{
    /// <summary>The rate of the chip itself.</summary>
    public const int NativeRate = 49716;
    /// <summary>Its channels of two operators.</summary>
    public const int Channels = 18;

    // public Opl3Chip(int sampleRate): the chip in silence, in OPL3 mode, at a rate of 8000 to 192000

    /// <summary>Silences the chip and clears its registers.</summary>
    public partial void Reset();

    /// <summary>Writes a register.</summary>
    /// <param name="register">0 to 0x1FF.</param>
    /// <param name="value">The byte.</param>
    public partial void Write(int register, byte value);

    /// <summary>Makes the next frames at the rate of the constructor; 1.0 is full scale. Allocates nothing.</summary>
    /// <param name="stereo">Interleaved; written over.</param>
    /// <param name="frames">How many.</param>
    public partial void Render(Span<float> stereo, int frames);

    /// <summary>Whether every operator is silent.</summary>
    public partial bool IsSilent { get; }

    /// <summary>The number of words of a state.</summary>
    public static partial int StateWords { get; }

    /// <summary>Writes the state.</summary>
    /// <param name="words"><see cref="StateWords"/> long.</param>
    public partial void Save(Span<long> words);

    /// <summary>Puts a state back.</summary>
    /// <param name="words">From <see cref="Save"/>.</param>
    /// <returns>False when it is not a state; the chip is then unchanged.</returns>
    public partial bool Restore(ReadOnlySpan<long> words);
}

/// <summary>One note of a chip: an own channel, or a pair of channels for four operators.</summary>
public sealed partial class OplVoice
{
    // public OplVoice(Opl3Chip chip, int channel, bool fourOperators): channel 0 to 17; with four operators 0, 1, 2, 9, 10 or 11

    /// <summary>Sets the sound.</summary>
    /// <param name="patch">The patch.</param>
    public partial void SetPatch(OplPatch patch);

    /// <summary>Strikes a note.</summary>
    /// <param name="hertz">Its pitch.</param>
    public partial void NoteOn(double hertz);

    /// <summary>Changes the pitch of the sounding note.</summary>
    /// <param name="hertz">The pitch; 0 stops the waves.</param>
    public partial void SetPitch(double hertz);

    /// <summary>Releases the note.</summary>
    public partial void NoteOff();

    /// <summary>Silences it at once.</summary>
    public partial void Cut();

    /// <summary>Sets the volume.</summary>
    /// <param name="volume">0 to 64.</param>
    public partial void SetVolume(int volume);

    /// <summary>Sets the pan: the chip has left, middle and right.</summary>
    /// <param name="pan">0 to 256.</param>
    public partial void SetPan(int pan);

    /// <summary>The longest time that a released note of a patch sounds, in frames of the chip.</summary>
    /// <param name="patch">The patch.</param>
    /// <returns>The frames.</returns>
    public static partial long ReleaseFrames(OplPatch patch);
}
