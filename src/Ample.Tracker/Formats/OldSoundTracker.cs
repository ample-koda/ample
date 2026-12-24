// After OpenMPT soundlib/Load_stk.cpp and MODTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Formats;

/// <summary>A file of the first SoundTrackers: 15 samples and no mark. Everything in it has to make sense, and what its effects mean
/// depends on the program, which only the effects themselves show.</summary>
internal sealed class OldSoundTracker
{
    /// <summary>The programs, from the oldest one on.</summary>
    private static readonly string[] Programs =
    [
        "Ultimate SoundTracker 1.0 to 1.21", "Ultimate SoundTracker 1.8 to 2.0", "SoundTracker 2.0 of The Exterminator or D.O.C. SoundTracker II",
        "SoundTracker III, IV or VI", "D.O.C. SoundTracker IX", "Master SoundTracker 1.0", "SoundTracker 2.0 to 2.2",
    ];

    private const int FirstUltimate = 0;
    private const int Ultimate = 1;
    private const int Exterminator = 2;
    private const int Third = 3;
    private const int Ninth = 4;
    private const int Master = 5;
    private const int Second = 6;

    private int version;
    private bool slides;

    private OldSoundTracker()
    {
    }

    /// <summary>The program, for people.</summary>
    internal string Name => Programs[version];

    /// <summary>Whether it is a program of the first author, in which the effects 1 and 2 mean something else.</summary>
    internal bool IsUltimate => version <= Ultimate;

    // The letters that no name has: control characters, and everything above 127.
    private static int Strange(Bytes b, long at, int length)
    {
        int count = 0;
        for (int i = 0; i < length; i++)
        {
            int c = b.U8(at + i);
            if (c != 0 && (c < 32 || c > 127)) count++;
        }

        return count;
    }

    // 2 for a name with its end, 1 for none, 0 for what is no name.
    private static int NameKind(Bytes b, long at, int length)
    {
        bool ended = false, letters = false;
        for (int i = 0; i < length; i++)
        {
            int c = b.U8(at + i);
            if (c != 0 && (c < 32 || c > 127)) return 0;
            if (c == 0) ended = true;
            else if (ended) return 0;
            else letters = true;
        }

        return !ended ? 0 : letters ? 2 : 1;
    }

    /// <summary>Whether the head of a file is one with 15 samples, and its first pattern a pattern.</summary>
    internal static bool Is(Bytes b)
    {
        if (b.Length < 600 + 1024) return false;
        int inTitle = Strange(b, 0, 20), strange = inTitle, names = 0, broken = 0, volumes = 0, highest = 0;
        long words = 0;
        for (int i = 0; i < 15; i++)
        {
            long at = 20 + i * 30;
            strange += Strange(b, at, 22) + (b.U8(at + 24) != 0 ? 16 : 0);
            int kind = NameKind(b, at, 22);
            if (kind == 2) names++;
            if (kind == 0) broken++;
            if (strange > 48 || b.U8(at + 25) > 64 || b.U16Be(at + 22) > 37000) return false;
            words += b.U16Be(at + 22);
            volumes |= b.U8(at + 25);
        }

        if ((inTitle > 5 && (names < 4 || broken > 1)) || words == 0 || volumes == 0) return false;
        for (int i = 0; i < 128; i++) highest = Math.Max(highest, b.U8(472 + i));
        if (b.U8(470) > 128 || b.U8(471) > 220 || highest > 63 || (b.U8(471) == 0 && b.U8(470) == 0 && highest == 0)) return false;
        return Wrong(b, 600, false) <= 16;
    }

    /// <summary>How many bytes of a pattern of four channels cannot be right.</summary>
    /// <param name="b">The file.</param>
    /// <param name="at">Where the pattern stands.</param>
    /// <param name="wide">Whether more than 15 samples and every note are allowed.</param>
    internal static int Wrong(Bytes b, long at, bool wide)
    {
        int wrong = 0, mask = wide ? 0xE0 : 0xF0;
        for (int i = 0; i < 256; i++)
        {
            int first = b.U8(at + i * 4), period = ((first & 15) << 8) | b.U8(at + i * 4 + 1);
            if ((first & mask) != 0) wrong++;
            if (wide || period == 0 || period == 0xFFF) continue;
            int note = ModReader.NoteOf(period);
            if (note < FlavourRules.LowPaula || note > FlavourRules.HighPaula || Math.Abs(ModReader.PeriodOf(note) - period) > 1) wrong += 2;
        }

        return wrong;
    }

    /// <summary>Finds the program from the head and all patterns.</summary>
    /// <param name="b">The file.</param>
    /// <param name="patterns">How many patterns it has.</param>
    internal static OldSoundTracker Of(Bytes b, int patterns)
    {
        OldSoundTracker made = new OldSoundTracker();
        bool disks = true;
        for (int i = 0; i < 15; i++)
        {
            long at = 20 + i * 30;
            if ((b.Is(at, "st-") || b.Is(at, "ST-")) && b.U8(at + 5) == ':') disks = false;
            if (b.U16Be(at + 22) > 4999 || b.U16Be(at + 26) > 9999) made.version = Master;
        }

        if (Tempo(b) != 120)
        {
            bool late = made.version > Ultimate;
            made.version = Math.Max(made.version, late ? (disks ? Ninth : Master) : disks ? Ultimate : Exterminator);
        }

        int breaks = 0;
        for (int p = 0; p < patterns; p++) breaks += made.Look(b, 600 + p * 1024L, disks);
        if (breaks > patterns + 32 && made.version == Second) made.version = Master;
        return made;
    }

    /// <summary>The byte for the tempo; 120 when the file does not say one that counts.</summary>
    internal static int Tempo(Bytes b) => b.U8(471) == 0 || b.Is(0, "jjk55\0") ? 120 : b.U8(471);

    // Gives the number of effects D in the pattern.
    private int Look(Bytes b, long from, bool disks)
    {
        int breaks = 0, single = 0, empty = 0;
        for (int i = 0; i < 256; i++)
        {
            long at = from + i * 4;
            int effect = b.U8(at + 2) & 15, param = b.U8(at + 3);
            if (empty != 0 && b.All(at, 4, 0))
            {
                // much room behind the last D: it was the end of the pattern
                empty++;
                if (empty > 32) version = Second;
            }
            else
            {
                empty = 0;
            }

            if (effect is 1 or 2)
            {
                if (param > 0x1F && version == Ultimate) version = disks ? Ultimate : FirstUltimate;
                else if (effect == 1 && param is > 0 and < 3) version = Math.Max(version, Exterminator);
                else if (effect == 1 && param is 0x37 or 0x47 && version <= Exterminator) version = disks ? Ultimate : FirstUltimate;
            }
            else if (effect == 11)
            {
                version = Second;
            }
            else if (effect is >= 12 and <= 14)
            {
                version = Math.Max(version, Exterminator);
                if (effect == 13)
                {
                    empty = 1;
                    if (param != 0 || i >= 4) breaks++;
                }
                else if (effect == 14 && (param > 1 || ++single > 1))
                {
                    slides = true;
                }
            }
            else if (effect == 15)
            {
                version = Math.Max(version, Third);
            }
        }

        if (breaks is > 0 and < 3) version = Second;
        return breaks;
    }

    /// <summary>A cell with the effect that these numbers meant in the program.</summary>
    internal TrackerCell Cell(int period, int instrument, int command, int param)
    {
        TrackerCell cell = ModReader.Cell(period, instrument, 0, 0);
        if (command == 0 && param == 0) return cell;
        if (command == 13 && version != Second) command = 10;
        else if (command == 13) param = 0;
        else if (command == 12) param &= 127;
        else if (command == 15) param &= 15;
        else if (command == 14 && slides && (param > 1 || version < Ninth)) return cell with { Effect = TrackerEffect.Raw, Param = (ushort)(0xE00 | param) };
        if (!IsUltimate) return ModReader.Cell(period, instrument, command, param);
        if (command == 0) return param < 3 ? cell : cell with { Effect = TrackerEffect.Arpeggio, Param = (ushort)param };
        if (command == 1) return param == 0 ? cell : cell with { Effect = TrackerEffect.Arpeggio, Param = (ushort)param };
        if (command != 2 || param == 0) return cell;
        return (param & 15) != 0 ? cell with { Effect = TrackerEffect.PortamentoUp, Param = (ushort)(param & 15) }
            : cell with { Effect = TrackerEffect.PortamentoDown, Param = (ushort)(param >> 4) };
    }
}
