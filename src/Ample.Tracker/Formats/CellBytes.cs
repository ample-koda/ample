namespace Ample.Tracker.Formats;

/// <summary>A cell as the bytes that a format has for it. In a MOD the note is a period. What is not there is -1, 255 or 0, as the
/// readers have it.</summary>
internal sealed record RawCell(int Note, int Instrument, int Volume, int Command, int Param);

/// <summary>From the cells of the model to the bytes of a format, the other way round from the readers.</summary>
internal static class CellBytes
{
    /// <summary>The bytes of a cell; what the format has no byte for is left out.</summary>
    internal static RawCell Of(TrackerFormat format, TrackerCell cell) => format switch
    {
        TrackerFormat.Mod => OfMod(cell),
        TrackerFormat.S3m => new RawCell(S3mNote(cell.Note), cell.Instrument, S3mVolume(cell), Letter(format, cell), Param(format, cell)),
        TrackerFormat.Xm => new RawCell(XmNote(cell.Note), cell.Instrument, XmVolume(cell), Number(cell, 38), NumberParam(cell, 38)),
        _ => TrackerNote.IsParameter(cell.Note) ? new RawCell(-1, 0, 255, 0, 0)
            : new RawCell(ItNote(cell.Note), cell.Instrument, ItVolume(format, cell), Letter(format, cell), Param(format, cell)),
    };

    /// <summary>What a reader makes of the bytes.</summary>
    internal static TrackerCell Back(TrackerFormat format, RawCell raw) => format switch
    {
        TrackerFormat.Mod => ModReader.Cell(raw.Note, raw.Instrument, raw.Command, raw.Param),
        TrackerFormat.S3m => S3mReader.Cell(raw.Note, raw.Instrument, raw.Volume, raw.Command, raw.Param),
        TrackerFormat.Xm => XmReader.Cell(raw.Note, raw.Instrument, raw.Volume, raw.Command, raw.Param),
        _ => ItReader.Cell(raw.Note, raw.Instrument, raw.Volume, raw.Command, raw.Param, format == TrackerFormat.Mptm),
    };

    /// <summary>A cell without the numbers that say nothing: a parameter where the format needs an effect with it, a volume without its
    /// command.</summary>
    internal static TrackerCell Tidy(TrackerFormat format, TrackerCell cell)
    {
        // the volume of a parameter note is the number of the parameter
        if (TrackerNote.IsParameter(cell.Note)) return cell;
        TrackerCell c = cell.VolumeCommand == VolumeCommand.None && cell.Volume != 0 ? cell with { Volume = 0 } : cell;
        if (!EffectLetters.IsNumbered(format)) return c;
        bool idle = c.Effect == TrackerEffect.None || (c.Effect == TrackerEffect.Arpeggio && c.Param == 0);
        return idle ? c with { Effect = TrackerEffect.None, Param = 0 } : c;
    }

    private static RawCell OfMod(TrackerCell cell) =>
        new RawCell(ModReader.PeriodOf(cell.Note), cell.Instrument > 31 ? 0 : cell.Instrument, 0, Number(cell, 15), NumberParam(cell, 15));

    // The digit of an effect of MOD and XM; -1 inside means that there is none, and then nothing is written.
    private static int Found(TrackerCell cell, int most)
    {
        if (cell.Effect == TrackerEffect.None) return -1;
        int n = cell.Effect == TrackerEffect.Raw ? cell.Param >> 8 : EffectLetters.XmNumber(cell.Effect);
        return n > most && cell.Effect != TrackerEffect.Raw ? -1 : n > 255 || (most == 15 && n > 15) ? -1 : n;
    }

    private static int Number(TrackerCell cell, int most) => Math.Max(0, Found(cell, most));

    private static int NumberParam(TrackerCell cell, int most) => Found(cell, most) < 0 ? 0 : cell.Param & 255;

    private static bool HasLetter(TrackerFormat format, TrackerCell cell) =>
        cell.Effect == TrackerEffect.Raw ? cell.Param >> 8 is > 0 and < 255 : EffectLetters.Has(format, cell.Effect);

    private static int Letter(TrackerFormat format, TrackerCell cell)
    {
        if (cell.Effect == TrackerEffect.None || !HasLetter(format, cell)) return 0;
        return cell.Effect == TrackerEffect.Raw ? cell.Param >> 8 : EffectLetters.ItNumber(cell.Effect);
    }

    private static int Param(TrackerFormat format, TrackerCell cell) =>
        cell.Effect == TrackerEffect.None || HasLetter(format, cell) ? cell.Param & 255 : 0;

    private static int S3mNote(int note)
    {
        if (note == TrackerNote.Cut) return 254;
        if (note < 13 || note > TrackerNote.Max) return 255;
        int n = note - 13;
        return (n / 12 * 16) | (n % 12);
    }

    private static int S3mVolume(TrackerCell cell) => cell.VolumeCommand switch
    {
        VolumeCommand.Volume => Math.Min((int)cell.Volume, 64),
        VolumeCommand.Panning => 128 + Math.Min((int)cell.Volume, 64),
        VolumeCommand.Raw => Math.Min((int)cell.Volume, 255),
        _ => 255,
    };

    private static int XmNote(int note) => note == TrackerNote.Off ? 97 : note is >= 13 and <= 108 ? note - 12 : 0;

    private static int XmVolume(TrackerCell cell)
    {
        int v = cell.Volume;
        switch (cell.VolumeCommand)
        {
            case VolumeCommand.None:
                return 0;
            case VolumeCommand.Volume:
                return 0x10 + Math.Min(v, 64);
            case VolumeCommand.Raw:
                return Math.Min(v, 255);
            case VolumeCommand.Panning:
                return 0xC0 | Math.Min((v + 2) / 4, 15);
            default:
                for (int high = 6; high < 16; high++)
                {
                    if (XmReader.VolumeOf(high) == cell.VolumeCommand) return (high << 4) | Math.Min(v, 15);
                }

                return 0;
        }
    }

    private static int ItNote(int note)
    {
        if (TrackerNote.IsNote((byte)note)) return note - 1;
        if (note == TrackerNote.Off) return 255;
        if (note == TrackerNote.Cut) return 254;
        return note == TrackerNote.Fade ? 246 : -1;
    }

    private static int ItVolume(TrackerFormat format, TrackerCell cell)
    {
        if (cell.VolumeCommand == VolumeCommand.None || !EffectLetters.HasVolume(format, cell.VolumeCommand)) return 255;
        return ItReader.BaseOf(cell.VolumeCommand) + Math.Min((int)cell.Volume, EffectLetters.VolumeMax(format, cell.VolumeCommand));
    }
}
