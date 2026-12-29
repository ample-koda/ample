// After OpenMPT soundlib/OPL.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Foundations;

public sealed partial class OplVoice
{
    private readonly Opl3Chip chip;
    private readonly int channel;
    private readonly bool four;
    private byte[] bytes = new byte[24];
    private int volume = 64;
    private int pan = 128;
    private int block;

    /// <summary>A voice on a channel of a chip.</summary>
    /// <param name="chip">The chip.</param>
    /// <param name="channel">0 to 17; with four operators 0, 1, 2, 9, 10 or 11.</param>
    /// <param name="fourOperators">True takes the channel three further as well.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such channel.</exception>
    public OplVoice(Opl3Chip chip, int channel, bool fourOperators)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, fourOperators ? 11 : 17);
        if (fourOperators && channel % 9 > 2) throw new ArgumentOutOfRangeException(nameof(channel), channel, "Four operators need channel 0, 1, 2, 9, 10 or 11.");
        this.chip = chip;
        this.channel = channel;
        four = fourOperators;
    }

    private static int Operator(int channel) => (channel >= 9 ? 256 : 0) + channel % 9 / 3 * 8 + channel % 3;

    private static int Channel(int channel) => (channel >= 9 ? 256 : 0) + channel % 9;

    /// <summary>The level register of an operator for a volume from 0 to 63; a volume of 0 still leaves -48 dB.</summary>
    internal static byte LevelFor(int volume, int register)
    {
        if (volume >= 63) return (byte)register;
        int loud = volume > 0 ? volume + 1 : 0;
        return (byte)((register & 0xC0) | (63 - (63 - (register & 63)) * loud / 64));
    }

    /// <summary>The F-number and the block of a pitch, as one number: the block from bit 10.</summary>
    internal static int NumberFor(double hertz)
    {
        if (!(hertz > 0)) return 0;
        int at = 0;
        double limit = 48.503;
        while (at < 7 && hertz > limit)
        {
            at++;
            limit *= 2;
        }

        int number = (int)Math.Min(1023, Math.Floor(hertz * (1 << (20 - at)) / Opl3Chip.NativeRate + 0.5));
        return number | (at << 10);
    }

    /// <summary>The bits of the pan: 16 is the left, 32 the right.</summary>
    internal static int SidesOf(int pan) => (pan <= 170 ? 16 : 0) | (pan >= 85 ? 32 : 0);

    public partial void SetPatch(OplPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        bytes = new byte[24];
        for (int i = 0; i < Math.Min(24, patch.Bytes.Length); i++) bytes[i] = patch.Bytes[i];
        if (four)
        {
            int bank = channel >= 9 ? 3 : 0;
            pairs |= 1 << (bank + channel % 9);
            chip.Write(0x104, (byte)pairs);
        }

        WriteOperators(channel, 0);
        if (four) WriteOperators(channel + 3, 12);
        WriteLevels();
        WriteSides();
    }

    // which pairs of channels have four operators: this voice knows only its own
    private int pairs;

    private void WriteOperators(int at, int from)
    {
        int register = Operator(at);
        for (int op = 0; op < 2; op++)
        {
            int place = register + op * 3;
            chip.Write(0x20 + place, bytes[from + op]);
            chip.Write(0x60 + place, bytes[from + 4 + op]);
            chip.Write(0x80 + place, bytes[from + 6 + op]);
            chip.Write(0xE0 + place, bytes[from + 8 + op]);
        }
    }

    /// <summary>Whether an operator is heard itself, and not only through another one.</summary>
    private bool Heard(int op) => Heard(bytes, four, op);

    private static bool Heard(ReadOnlySpan<byte> bytes, bool four, int op)
    {
        bool one = (bytes[10] & 1) != 0, two = four && (bytes[22] & 1) != 0;
        if (!four) return op == 1 || one;
        return op switch
        {
            0 => one,
            1 => two && !one,
            2 => one && two,
            _ => true,
        };
    }

    /// <summary>A sound that is softer by itself: the volume goes into the levels of the operators that are heard, as the voice does it for a note.</summary>
    /// <param name="patch">The sound.</param>
    /// <param name="volume">0 to 63; 63 is the sound as it is.</param>
    internal static OplPatch AtVolume(OplPatch patch, int volume)
    {
        byte[] made = [.. patch.Bytes];
        for (int op = 0; op < (patch.FourOperators ? 4 : 2); op++)
        {
            int at = (op < 2 ? 0 : 12) + 2 + op % 2;
            if (Heard(made, patch.FourOperators, op)) made[at] = LevelFor(volume, made[at]);
        }

        return patch with { Bytes = [.. made] };
    }

    private void WriteLevels()
    {
        int loud = Math.Min(63, volume);
        for (int op = 0; op < (four ? 4 : 2); op++)
        {
            int from = op < 2 ? 0 : 12, register = bytes[from + 2 + op % 2];
            chip.Write(0x40 + Operator(op < 2 ? channel : channel + 3) + op % 2 * 3, Heard(op) ? LevelFor(loud, register) : (byte)register);
        }
    }

    private void WriteSides()
    {
        int sides = SidesOf(pan);
        chip.Write(0xC0 + Channel(channel), (byte)((bytes[10] & 0x0F) | sides));
        if (four) chip.Write(0xC0 + Channel(channel + 3), (byte)((bytes[22] & 0x0F) | sides));
    }

    private void WritePitch(double hertz, bool down)
    {
        int number = NumberFor(hertz);
        block = number >> 8;
        chip.Write(0xA0 + Channel(channel), (byte)(number & 255));
        chip.Write(0xB0 + Channel(channel), (byte)(block | (down ? 0x20 : 0)));
        sounds = down;
    }

    private bool sounds;

    public partial void NoteOn(double hertz)
    {
        if (sounds) NoteOff();
        WriteLevels();
        WritePitch(hertz, true);
    }

    public partial void SetPitch(double hertz) => WritePitch(hertz, sounds);

    public partial void NoteOff()
    {
        sounds = false;
        chip.Write(0xB0 + Channel(channel), (byte)block);
    }

    public partial void Cut()
    {
        int before = volume;
        NoteOff();
        volume = 0;
        WriteLevels();
        volume = before;
    }

    public partial void SetVolume(int volume)
    {
        this.volume = Math.Clamp(volume, 0, 64);
        WriteLevels();
    }

    public partial void SetPan(int pan)
    {
        this.pan = Math.Clamp(pan, 0, 256);
        WriteSides();
    }

    public static partial long ReleaseFrames(OplPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        long longest = 0;
        for (int i = 6; i < patch.Bytes.Length; i++)
        {
            if (i % 12 is not (6 or 7)) continue;
            int rate = patch.Bytes[i] & 15;
            if (rate == 0) return long.MaxValue;
            int shift = rate < 12 ? 12 - rate : 0, add = rate < 12 ? 1 : 1 << (rate - 12);
            longest = Math.Max(longest, (2L * 511 / (add + (add >> 1)) + 8) << shift);
        }

        return longest;
    }
}
