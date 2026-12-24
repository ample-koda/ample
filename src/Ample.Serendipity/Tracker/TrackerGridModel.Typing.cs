using System.Collections.Immutable;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What typing does. A digit or a letter that the column does not take is refused with a reason, and the cell keeps its value.</summary>
public sealed partial record TrackerGridModel
{
    private const string RecordOff = "Record is off, so nothing is written.";
    private static readonly int[] LowNotes = [25, 13, 13, 1, 1];
    private static readonly int[] HighNotes = [108, 108, 108, 120, 120];

    /// <summary>A key of the two rows of a piano, or of a MIDI keyboard.</summary>
    /// <param name="module">The module.</param>
    /// <param name="offset">Semitones above the C of the octave.</param>
    /// <param name="velocity">0 to 127 from a MIDI keyboard; -1 writes no volume.</param>
    /// <returns>The state, the command and the note to sound.</returns>
    public TrackerGridStep PlayKey(TrackerModule module, int offset, int velocity = -1)
    {
        ArgumentNullException.ThrowIfNull(module);
        int note = (Octave * 12) + offset + 1;
        if (NoteProblem(note) is { } problem) return new TrackerGridStep(this, null, problem);
        ImmutableArray<byte> sound = [(byte)note];
        if (!Record) return new TrackerGridStep(this, null, "", sound);
        TrackerEditCommand command = new TrackerEditCommand.TypeNote(
            Pattern, Row, Channel, CellCodec.NoteName((byte)note), Instrument, Volume(velocity, module.Profile.Format), EditStep);
        return new TrackerGridStep(Advanced(module), command, RangeStatus(note, module.Profile.Format), sound);
    }

    /// <summary>The keys of a chord: each note gets a channel, from the cursor on.</summary>
    /// <param name="module">The module.</param>
    /// <param name="offsets">Semitones above the C of the octave, low to high.</param>
    /// <param name="velocity">0 to 127; -1 writes no volume.</param>
    /// <returns>The state, one command for all notes, and a status about the notes that have no channel.</returns>
    public TrackerGridStep PlayChord(TrackerModule module, IReadOnlyList<int> offsets, int velocity = -1)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(offsets);
        (int _, int channels) = Shape(module, Pattern);
        int group = Math.Min(ChordChannels, channels - Channel + 1), lost = 0, high = 0;
        List<TrackerCellText> cells = [];
        List<byte> sound = [];
        foreach (int offset in offsets)
        {
            int note = (Octave * 12) + offset + 1;
            if (note is < 1 or > 120)
            {
                high++;
                continue;
            }

            sound.Add((byte)note);
            if (cells.Count == group)
            {
                lost++;
                continue;
            }

            int channel = Channel + cells.Count;
            string[] words = TrackerCells.Words(TrackerCells.At(module, Pattern, Row, channel), module.Profile.Format);
            words[0] = CellCodec.NoteName((byte)note);
            if (Instrument > 0) words[1] = TrackerCells.Two(Instrument);
            if (Volume(velocity, module.Profile.Format) is { } volume) words[2] = volume;
            cells.Add(new TrackerCellText(Pattern, Row, channel, string.Join(' ', words)));
        }

        string status = lost > 0 ? $"{Notes(lost)} did not fit in the chord group of {TrackerCells.Number(group)} channels." : high > 0 ? $"{Notes(high)} would be outside C-0 to B-9." : "";
        if (!Record || cells.Count == 0) return new TrackerGridStep(this, null, status, [.. sound]);
        return new TrackerGridStep(Advanced(module), new TrackerEditCommand.SetMany([.. cells]), status, [.. sound]);
    }

    /// <summary>A key played while the song plays: it is written at the row that is heard, with the ticks it came late, or at the nearest row.</summary>
    /// <param name="module">The module.</param>
    /// <param name="offset">Semitones above the C of the octave.</param>
    /// <param name="heard">The row that is heard.</param>
    /// <param name="ticksLate">The ticks since that row began.</param>
    /// <param name="velocity">0 to 127; -1 writes no volume.</param>
    /// <returns>The state (the cursor stays) and the command.</returns>
    public TrackerGridStep PlayAlong(TrackerModule module, int offset, TrackerRowTime heard, int ticksLate, int velocity = -1)
    {
        ArgumentNullException.ThrowIfNull(module);
        int note = (Octave * 12) + offset + 1;
        if (NoteProblem(note) is { } problem) return new TrackerGridStep(this, null, problem);
        ImmutableArray<byte> sound = [(byte)note];
        if (!Record) return new TrackerGridStep(this, null, "", sound);
        TrackerFormat format = module.Profile.Format;
        int late = Math.Clamp(ticksLate, 0, Math.Max(0, heard.Speed - 1)), pattern = heard.Pattern, row = heard.Row;
        string? effect = null;
        string status = "";
        if (KeepTiming && late > 0)
        {
            if (EffectFree(module, pattern, row, Channel)) effect = (format is TrackerFormat.Mod or TrackerFormat.Xm ? "ED" : "SD") + "0123456789ABCDEF"[Math.Min(late, 15)];
            else status = "The effect column is in use here, so the note is written without its delay.";
        }
        else if (!KeepTiming && late * 2 >= heard.Speed)
        {
            (pattern, row) = RowBehind(module, heard);
        }

        TrackerEditCommand command = new TrackerEditCommand.SetCell(
            pattern, row, Channel, CellCodec.NoteName((byte)note), Instrument > 0 ? TrackerCells.Two(Instrument) : null, Volume(velocity, format), effect);
        return new TrackerGridStep(this, command, status, sound);
    }

    /// <summary>Notes that came together while the song plays: as <see cref="PlayChord"/>, at the row that is heard and not at the cursor.</summary>
    /// <param name="module">The module.</param>
    /// <param name="offsets">Semitones above the C of the octave.</param>
    /// <param name="heard">The row that is heard.</param>
    /// <param name="ticksLate">The ticks since that row began.</param>
    /// <param name="velocity">0 to 127; -1 writes no volume.</param>
    /// <returns>The state (the cursor stays) and the command.</returns>
    public TrackerGridStep PlayChordAlong(TrackerModule module, IReadOnlyList<int> offsets, TrackerRowTime heard, int ticksLate, int velocity = -1)
    {
        ArgumentNullException.ThrowIfNull(module);
        int late = Math.Clamp(ticksLate, 0, Math.Max(0, heard.Speed - 1));
        (int Pattern, int Row) at = !KeepTiming && late * 2 >= heard.Speed ? RowBehind(module, heard) : (heard.Pattern, heard.Row);
        TrackerGridStep made = (this with { Pattern = at.Pattern, Row = at.Row }).PlayChord(module, offsets, velocity) with { Next = this };
        if (!KeepTiming || late == 0 || made.Command is not TrackerEditCommand.SetMany { Cells: var cells }) return made;
        string effect = (module.Profile.Format is TrackerFormat.Mod or TrackerFormat.Xm ? "ED" : "SD") + "0123456789ABCDEF"[Math.Min(late, 15)];
        bool[] free = [.. cells.Select(c => EffectFree(module, c.Pattern, c.Row, c.Channel))];
        cells = [.. cells.Select((c, i) => free[i] ? c with { Text = string.Join(' ', [.. c.Text.Split(' ').Take(3), effect]) } : c)];
        string status = made.Status.Length == 0 && free.Contains(false) ? "The effect column is in use here, so a note is written without its delay." : made.Status;
        return made with { Command = new TrackerEditCommand.SetMany(cells), Status = status };
    }

    /// <summary>Whether the module still has a row that was heard: the text can be another one by the time that a note is written there.</summary>
    /// <param name="module">The module as it is now.</param>
    /// <param name="heard">The row.</param>
    /// <param name="channel">The channel of the note.</param>
    /// <returns>False when its pattern, row or channel is gone.</returns>
    public static bool HasPlace(TrackerModule module, TrackerRowTime heard, int channel)
    {
        ArgumentNullException.ThrowIfNull(module);
        return heard.Pattern >= 0 && heard.Pattern < module.Patterns.Length && module.Patterns[heard.Pattern] is { Exists: true } p && heard.Row < p.Rows && channel <= p.Channels;
    }

    /// <summary>The end of a key that was played along: key off, note cut in S3M, and <c>C00</c> or a cut at a tick in MOD, which has no such sign. A note keeps its cell, so the
    /// end goes one row on; where the next note stands as well, that note ends it and nothing is written.</summary>
    /// <param name="module">The module.</param>
    /// <param name="channel">The channel where the note of the key stands.</param>
    /// <param name="heard">The row that is heard.</param>
    /// <param name="ticksLate">The ticks since that row began.</param>
    /// <returns>The state (the cursor stays) and the command, or none.</returns>
    public TrackerGridStep EndAlong(TrackerModule module, int channel, TrackerRowTime heard, int ticksLate)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (!Record) return new TrackerGridStep(this);
        TrackerFormat format = module.Profile.Format;
        int late = Math.Clamp(ticksLate, 0, Math.Max(0, heard.Speed - 1)), exact = KeepTiming ? late : 0;
        (int Pattern, int Row) at = (heard.Pattern, heard.Row);
        if (Taken(at) || (!KeepTiming && late * 2 >= heard.Speed))
        {
            at = RowBehind(module, heard);
            exact = 0;
        }

        if (Taken(at)) return new TrackerGridStep(this);
        bool free = EffectFree(module, at.Pattern, at.Row, channel);
        char tick = "0123456789ABCDEF"[Math.Min(exact, 15)];
        if (format == TrackerFormat.Mod)
        {
            return free ? new TrackerGridStep(this, new TrackerEditCommand.SetCell(at.Pattern, at.Row, channel, null, null, null, exact > 0 ? "EC" + tick : "C00"))
                : new TrackerGridStep(this, null, "The effect column is in use here, so the end of the note is not written.");
        }

        string note = CellCodec.NoteName(format == TrackerFormat.S3m ? TrackerNote.Cut : TrackerNote.Off);
        string? effect = exact > 0 && free ? (format == TrackerFormat.Xm ? "ED" : "SD") + tick : null;
        return new TrackerGridStep(this, new TrackerEditCommand.SetCell(at.Pattern, at.Row, channel, note, null, null, effect));

        bool Taken((int Pattern, int Row) place) => TrackerCells.At(module, place.Pattern, place.Row, channel).Note != TrackerNote.None;
    }

    /// <summary>Writes key off, note cut or note fade.</summary>
    /// <param name="module">The module.</param>
    /// <param name="sign">The note byte of the sign.</param>
    /// <returns>The state and the command, or the reason that the format has no such sign.</returns>
    public TrackerGridStep Sign(TrackerModule module, byte sign)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (TrackerCells.SignProblem(module.Profile.Format, sign) is { } problem) return new TrackerGridStep(this, null, problem);
        if (!Record) return new TrackerGridStep(this, null, RecordOff);
        return new TrackerGridStep(Advanced(module), new TrackerEditCommand.SetCell(Pattern, Row, Channel, CellCodec.NoteName(sign)));
    }

    /// <summary>Types a letter or a digit in the instrument, volume, effect or parameter column. A full stop empties the column.</summary>
    /// <param name="module">The module.</param>
    /// <param name="key">The character.</param>
    /// <returns>The state and the command, or the reason why it is refused.</returns>
    public TrackerGridStep Type(TrackerModule module, char key)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (!Record) return new TrackerGridStep(this, null, RecordOff);
        TrackerCell cell = Cell(module);
        if (key == '.') return Emptied(module, cell);
        if (TrackerNote.IsParameter(cell.Note) && Column != TrackerColumn.Note) return TypeParameter(cell, key);
        string[] words = TrackerCells.Words(cell, module.Profile.Format);
        return Column switch
        {
            TrackerColumn.Note => new TrackerGridStep(this, null, "The note column takes the piano keys."),
            TrackerColumn.Instrument => TypeInstrument(cell, key),
            TrackerColumn.Volume => TypeVolume(module, words, cell, key),
            TrackerColumn.Effect => TypeEffect(module, words, cell, key),
            _ => TypeParam(module, words, cell, key),
        };
    }

    /// <summary>Takes the instrument of the cell under the cursor, or of the nearest one above it.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The state, with a status when there is none.</returns>
    public TrackerGridStep PickInstrument(TrackerModule module)
    {
        for (int row = Row; row >= 0; row--)
        {
            TrackerCell cell = TrackerCells.At(module, Pattern, row, Channel);
            if (cell.Instrument != 0 && !TrackerNote.IsParameter(cell.Note)) return new TrackerGridStep(this with { Instrument = cell.Instrument });
        }

        return new TrackerGridStep(this, null, "There is no instrument here or above it in this channel.");
    }

    private static bool EffectFree(TrackerModule module, int pattern, int row, int channel) =>
        TrackerCells.At(module, pattern, row, channel) is { Effect: TrackerEffect.None, Param: 0 };

    // the row that the song plays after one, or the row itself at the end of the song
    private (int Pattern, int Row) RowBehind(TrackerModule module, TrackerRowTime heard)
    {
        if (heard.Row + 1 < Shape(module, heard.Pattern).Rows) return (heard.Pattern, heard.Row + 1);
        return NextOrder(module, Sequence, heard.Order, 1) is int next and >= 0 ? (module.Sequences[Sequence].Orders[next], 0) : (heard.Pattern, heard.Row);
    }

    private static string? NoteProblem(int note) => note > 120 ? "There is no note above B-9." : note < 1 ? "There is no note below C-0." : null;

    private static string Notes(int n) => n == 1 ? "1 note" : TrackerCells.Number(n) + " notes";

    private static string RangeStatus(int note, TrackerFormat format)
    {
        int low = LowNotes[(int)format], high = HighNotes[(int)format];
        return note >= low && note <= high
            ? ""
            : $"It plays, but a {TrackerCells.FormatNames[(int)format]} file has only {CellCodec.NoteName((byte)low)} to {CellCodec.NoteName((byte)high)}.";
    }

    private static string? Volume(int velocity, TrackerFormat format) =>
        velocity < 0 || format == TrackerFormat.Mod ? null : "v" + TrackerCells.Two(((Math.Min(velocity, 127) * 64) + 63) / 127);

    private static int Digit(char c) => c is >= '0' and <= '9' ? c - '0' : -1;

    private static int Hex(char c) => c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'f' ? c - 'a' + 10 : c is >= 'A' and <= 'F' ? c - 'A' + 10 : -1;

    private TrackerGridModel Advanced(TrackerModule module) => (this with { Nibble = 0, Selection = null }).Down(module, EditStep);

    private TrackerEditCommand Set(string? note = null, string? instrument = null, string? volume = null, string? effect = null) =>
        new TrackerEditCommand.SetCell(Pattern, Row, Channel, note, instrument, volume, effect);

    private TrackerGridStep Emptied(TrackerModule module, TrackerCell cell)
    {
        // a parameter cell has no empty columns: its note goes, and with it the rest
        TrackerEditCommand command = TrackerNote.IsParameter(cell.Note) ? Set("", "", "", "") : Column switch
        {
            TrackerColumn.Note => Set(note: ""),
            TrackerColumn.Instrument => Set(instrument: ""),
            TrackerColumn.Volume => Set(volume: ""),
            _ => Set(effect: ""),
        };
        return new TrackerGridStep(Advanced(module), command);
    }

    private TrackerGridStep TypeInstrument(TrackerCell cell, char key)
    {
        int digit = Digit(key);
        if (digit < 0) return new TrackerGridStep(this, null, "The instrument column takes digits.");
        int n = ((Nibble > 0 ? cell.Instrument : 0) * 10) + digit;
        bool again = n > 255;   // a number that is full begins again with the new digit
        if (again) n = digit;
        return new TrackerGridStep(this with { Nibble = again ? 1 : Nibble + 1, Instrument = n > 0 ? n : Instrument }, Set(instrument: n == 0 ? "" : TrackerCells.Two(n)));
    }

    private TrackerGridStep TypeVolume(TrackerModule module, string[] words, TrackerCell cell, char key)
    {
        int digit = Digit(key);
        char letter = cell.VolumeCommand is VolumeCommand.None or VolumeCommand.Raw ? 'v' : words[2][0];
        int old = cell.VolumeCommand is VolumeCommand.None or VolumeCommand.Raw ? 0 : cell.Volume;
        if (digit >= 0)
        {
            words[2] = letter + TrackerCells.Two(((Nibble > 0 ? old : 0) * 10) + digit);
        }
        else
        {
            letter = char.ToLowerInvariant(key);
            words[2] = letter + TrackerCells.Two(old);
            if (TrackerCells.Read(words, module.Profile.Format, out _) is not null) words[2] = letter + TrackerCells.Two(Math.Min(old, 9));     // the new command has a smaller range
        }

        string? problem = TrackerCells.Read(words, module.Profile.Format, out _);
        int nibble = digit >= 0 ? Nibble + 1 : 0;
        if (problem is not null && digit >= 0 && Nibble > 0)
        {
            words[2] = letter + TrackerCells.Two(digit);   // a number that is full begins again with the new digit
            problem = TrackerCells.Read(words, module.Profile.Format, out _);
            nibble = 1;
        }

        if (problem is not null) return new TrackerGridStep(this, null, problem);
        return new TrackerGridStep(this with { Nibble = nibble }, Set(volume: words[2]));
    }

    private TrackerGridStep TypeEffect(TrackerModule module, string[] words, TrackerCell cell, char key)
    {
        words[3] = char.ToUpperInvariant(key) + (cell.Effect == TrackerEffect.Raw ? "00" : ParamHex(cell.Param));
        if (TrackerCells.Read(words, module.Profile.Format, out _) is { } problem) return new TrackerGridStep(this, null, problem);
        return new TrackerGridStep(this with { Column = TrackerColumn.Param, Nibble = 0 }, Set(effect: words[3]));
    }

    private TrackerGridStep TypeParam(TrackerModule module, string[] words, TrackerCell cell, char key)
    {
        int digit = Hex(key);
        if (digit < 0) return new TrackerGridStep(this, null, "The parameter takes the digits 0 to 9 and A to F.");
        if (cell.Effect == TrackerEffect.Raw) return new TrackerGridStep(this, null, "This is a kept value of the file. Type an effect letter first.");
        int param = Nibble == 0 ? (digit << 4) | (cell.Param & 15) : (cell.Param & 0xF0) | digit;
        char letter = words[3][0];
        if (letter == '.' && module.Profile.Format is TrackerFormat.Mod or TrackerFormat.Xm) letter = '0';
        words[3] = letter == '.' && param == 0 ? "..." : letter + ParamHex(param);
        if (TrackerCells.Read(words, module.Profile.Format, out _) is { } problem) return new TrackerGridStep(this, null, problem);
        TrackerEditCommand command = Set(effect: words[3] == "..." ? "" : words[3]);
        return Nibble == 0 ? new TrackerGridStep(this with { Nibble = 1 }, command) : new TrackerGridStep(Advanced(module), command);
    }

    // a parameter cell (PC): plugin slot, parameter number and value, in decimal digits
    private TrackerGridStep TypeParameter(TrackerCell cell, char key)
    {
        int digit = Digit(key);
        (int old, int most, string what) = Column switch
        {
            TrackerColumn.Instrument => (cell.Instrument, 250, "plugin slot"),
            TrackerColumn.Volume => (cell.Volume, 999, "parameter number"),
            _ => (cell.Param, 999, "value"),
        };
        int n = ((Nibble > 0 ? old : 0) * 10) + digit;
        if (digit < 0 || n > most) return new TrackerGridStep(this, null, $"The {what} of a parameter cell is 0 to {TrackerCells.Number(most)}.");
        string text = n.ToString(Column == TrackerColumn.Instrument ? "00" : "000", System.Globalization.CultureInfo.InvariantCulture);
        TrackerEditCommand command = Column == TrackerColumn.Instrument ? Set(instrument: text) : Column == TrackerColumn.Volume ? Set(volume: text) : Set(effect: text);
        return new TrackerGridStep(this with { Nibble = Nibble + 1 }, command);
    }

    private static string ParamHex(int param) => (param & 255).ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
}
