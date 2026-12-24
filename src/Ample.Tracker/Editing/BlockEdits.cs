using Ample.Tracker.Formats;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes the cells of a selection.</summary>
internal static class BlockEdits
{
    // The columns of a channel that a selection takes, as letters.
    private static string Fields(TrackerSelection s, int channel)
    {
        string fields = "";
        for (int i = 0; i < 5; i++)
        {
            if (CellBlocks.Takes(s, channel, (TrackerColumn)i)) fields += "nivep".Substring(i, 1);
        }

        return fields;
    }

    private static void Select(EditState state, TrackerSelection s, int row2) => state.Selection = s with { Row2 = Math.Min(row2, state.Now.Patterns[s.Pattern].Rows - 1) };

    /// <summary>Empties the selected columns. An effect goes with its number.</summary>
    internal static void Clear(EditState state, TrackerSelection sel)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null) return;
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        for (int c = s.Channel1; c <= s.Channel2; c++)
        {
            string fields = Fields(s, c);
            if (fields.Contains('e') && !fields.Contains('p')) fields += "p";
            for (int r = s.Row1; r <= s.Row2; r++)
            {
                int at = r * p.Channels + c - 1;
                cells[at] = CellEdits.Over(cells[at], CellEdits.Nothing, fields, "overwrite");
            }
        }

        state.SetCells(s.Pattern, cells);
    }

    // The note that is a number of steps away; 0 and refused when there is none.
    private static int Up(EditState state, int note, int steps, TrackerPlace place)
    {
        int up = note + steps;
        if (up >= TrackerNote.Min && up <= TrackerNote.Max) return up;
        state.Refuse("AMP7093", $"{CellText.NoteName(note)} in pattern {place.Pattern}, row {place.Row}, channel {place.Channel} cannot move by {steps}: notes are C-0 to B-9.", place);
        return 0;
    }

    /// <summary>Moves the notes. In a tuning of its own a number of a note is a step of that tuning.</summary>
    internal static void Transpose(EditState state, TrackerSelection sel, int steps)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null) return;
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        for (int r = s.Row1; r <= s.Row2; r++)
        {
            for (int c = s.Channel1; c <= s.Channel2; c++)
            {
                TrackerCell cell = cells[r * p.Channels + c - 1];
                if (!TrackerNote.IsNote(cell.Note)) continue;
                int note = Up(state, cell.Note, steps, CellEdits.At(s.Pattern, r, c));
                if (note == 0) return;
                cells[r * p.Channels + c - 1] = cell with { Note = (byte)note };
            }
        }

        state.SetCells(s.Pattern, cells);
    }

    /// <summary>Sets the instrument of the cells that have one, or adds to it.</summary>
    internal static void Instrument(EditState state, TrackerSelection sel, int? to, int delta)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null || (to is not null && !state.Within("The instrument", to.Value, 1, 255))) return;
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        for (int r = s.Row1; r <= s.Row2; r++)
        {
            for (int c = s.Channel1; c <= s.Channel2; c++)
            {
                TrackerCell cell = cells[r * p.Channels + c - 1];
                if (cell.Instrument == 0 || TrackerNote.IsParameter(cell.Note)) continue;
                int number = to is not null ? to.Value : cell.Instrument + delta;
                if (number < 1 || number > 255)
                {
                    state.Refuse("AMP7093", $"Instrument {cell.Instrument} in row {r}, channel {c} cannot become {number}: they are 1 to 255.", CellEdits.At(s.Pattern, r, c));
                    return;
                }

                cells[r * p.Channels + c - 1] = cell with { Instrument = (byte)number };
            }
        }

        state.SetCells(s.Pattern, cells);
    }

    // The value between two values, the half rounded up.
    private static int Between(int from, int to, int at, int all) => (int)Math.Floor(from + (double)(to - from) * at / all + 0.5);

    /// <summary>Fills a column in even steps between the first and the last selected row.</summary>
    internal static void Interpolate(EditState state, TrackerSelection sel, string column)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null || state.Choice("The column", column, ["note", "volume", "effect"]) < 0) return;
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        int rows = s.Row2 - s.Row1, done = 0;
        for (int c = s.Channel1; c <= s.Channel2 && rows > 0; c++)
        {
            TrackerCell first = cells[s.Row1 * p.Channels + c - 1], last = cells[s.Row2 * p.Channels + c - 1];
            bool parameter = TrackerNote.IsParameter(first.Note);
            bool good = column switch
            {
                "note" => TrackerNote.IsNote(first.Note) && TrackerNote.IsNote(last.Note),
                "volume" => !parameter && !TrackerNote.IsParameter(last.Note) && first.VolumeCommand != VolumeCommand.None && first.VolumeCommand == last.VolumeCommand,
                _ => parameter ? first.Note == last.Note && first.Instrument == last.Instrument && first.Volume == last.Volume
                    : !TrackerNote.IsParameter(last.Note) && first.Effect != TrackerEffect.None && first.Effect == last.Effect,
            };
            if (!good) continue;
            done++;
            for (int i = 1; i < rows; i++)
            {
                int at = (s.Row1 + i) * p.Channels + c - 1;
                TrackerCell cell = cells[at];
                bool mine = TrackerNote.IsParameter(cell.Note);
                if (column == "note" && (cell.Note == 0 || TrackerNote.IsNote(cell.Note)))
                {
                    cells[at] = cell with { Note = (byte)Between(first.Note, last.Note, i, rows), Instrument = cell.Instrument == 0 ? first.Instrument : cell.Instrument };
                }
                else if (column == "volume" && !mine && (cell.VolumeCommand == VolumeCommand.None || cell.VolumeCommand == first.VolumeCommand))
                {
                    cells[at] = cell with { VolumeCommand = first.VolumeCommand, Volume = (ushort)Between(first.Volume, last.Volume, i, rows) };
                }
                else if (column == "effect" && parameter)
                {
                    bool same = mine && cell.Instrument == first.Instrument && cell.Volume == first.Volume;
                    if (CellText.IsEmpty(cell) || same) cells[at] = first with { Param = (ushort)Between(first.Param, last.Param, i, rows) };
                }
                else if (column == "effect" && !mine && (cell.Effect == first.Effect || (cell.Effect == TrackerEffect.None && cell.Param == 0)))
                {
                    cells[at] = cell with { Effect = first.Effect, Param = (ushort)Between(first.Param, last.Param, i, rows) };
                }
            }
        }

        if (done == 0) state.Bad($"The first and the last selected row need the same kind of {column} in a channel; there is nothing to fill between.");
        else state.SetCells(s.Pattern, cells);
    }

    // The volume that a note has without one in its cell.
    private static int Usual(EditState state, TrackerCell cell)
    {
        int sample = cell.Instrument;
        TrackerModule m = state.Now;
        if (m.Profile.InstrumentMode && m.Instruments.Length > 0 && sample > 0)
        {
            if (sample > m.Instruments.Length) return 64;
            TrackerInstrument i = m.Instruments[sample - 1];
            sample = i.Map.Length > 0 ? i.Map[cell.Note - 1].Sample : 0;
        }

        return sample > 0 && sample <= m.Samples.Length ? m.Samples[sample - 1].Volume : 64;
    }

    /// <summary>Scales the volumes, evenly or from the first row to the last. In a format without a volume column the effect that
    /// sets the volume is used.</summary>
    internal static void Amplify(EditState state, TrackerSelection sel, double percent, double? fadeIn, double? fadeOut, string shape, bool keep)
    {
        TrackerSelection? s = state.Inside(sel);
        double first = fadeIn ?? 100, last = fadeOut ?? 100;
        if (s is null || state.Choice("The shape", shape, ["linear", "exponential"]) < 0 || !state.Within("The percentage", percent, 0, 10000)) return;
        if (!state.Within("The percentage at the first row", first, 0, 10000) || !state.Within("The percentage at the last row", last, 0, 10000)) return;
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        bool column = EffectLetters.HasVolume(state.Format, VolumeCommand.Volume);
        for (int r = s.Row1; r <= s.Row2; r++)
        {
            double t = s.Row2 == s.Row1 ? 0 : (double)(r - s.Row1) / (s.Row2 - s.Row1);
            // The bent shape is a square: slow near silence, as an ear wants it, and it reaches zero.
            double bent = shape == "linear" ? t : last >= first ? t * t : 1 - (1 - t) * (1 - t);
            double factor = percent * (first + (last - first) * bent) / 10000;
            for (int c = s.Channel1; c <= s.Channel2; c++)
            {
                TrackerCell cell = cells[r * p.Channels + c - 1];
                if (TrackerNote.IsParameter(cell.Note)) continue;
                bool inColumn = cell.VolumeCommand == VolumeCommand.Volume, inEffect = cell.Effect == TrackerEffect.Volume, bare = !keep && TrackerNote.IsNote(cell.Note) && !inColumn && !inEffect;
                int volume = inColumn ? cell.Volume : inEffect ? Math.Min(cell.Param, (ushort)64) : Usual(state, cell);
                int made = (int)Math.Clamp(Math.Floor(volume * factor + 0.5), 0, 64);
                if (inColumn || (bare && column && cell.VolumeCommand == VolumeCommand.None)) cell = cell with { VolumeCommand = VolumeCommand.Volume, Volume = (ushort)made };
                else if (inEffect || (bare && EffectLetters.Has(state.Format, TrackerEffect.Volume) && cell.Effect == TrackerEffect.None && cell.Param == 0))
                {
                    cell = cell with { Effect = TrackerEffect.Volume, Param = (ushort)made };
                }

                cells[r * p.Channels + c - 1] = cell;
            }
        }

        state.SetCells(s.Pattern, cells);
    }

    /// <summary>Adds a random number to a column. The numbers are those of a row of 31 bits that the seed starts.</summary>
    internal static void Randomize(EditState state, TrackerSelection sel, string column, int amount, uint seed)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null || state.Choice("The column", column, ["note", "instrument", "volume", "effect"]) < 0 || !state.Within("The amount", amount, 0, 1000)) return;
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        EditRandom random = new EditRandom(seed);
        for (int r = s.Row1; r <= s.Row2; r++)
        {
            for (int c = s.Channel1; c <= s.Channel2; c++)
            {
                // Every cell takes one number, so that a cell that is filled later changes no other one.
                int by = random.Below(2 * amount + 1) - amount;
                TrackerCell cell = cells[r * p.Channels + c - 1];
                if (TrackerNote.IsParameter(cell.Note))
                {
                    if (column == "effect") cell = cell with { Param = (ushort)Math.Clamp(cell.Param + by, 0, 999) };
                }
                else if (column == "note" && TrackerNote.IsNote(cell.Note)) cell = cell with { Note = (byte)Math.Clamp(cell.Note + by, 1, 120) };
                else if (column == "instrument" && cell.Instrument > 0) cell = cell with { Instrument = (byte)Math.Clamp(cell.Instrument + by, 1, 255) };
                else if (column == "volume" && cell.VolumeCommand != VolumeCommand.None)
                {
                    cell = cell with { Volume = (ushort)Math.Clamp(cell.Volume + by, 0, EffectLetters.VolumeMax(state.Format, cell.VolumeCommand)) };
                }
                else if (column == "effect" && cell.Effect != TrackerEffect.None && cell.Effect != TrackerEffect.Raw) cell = cell with { Param = (ushort)Math.Clamp(cell.Param + by, 0, 255) };
                cells[r * p.Channels + c - 1] = cell;
            }
        }

        state.SetCells(s.Pattern, cells);
    }

    // Every row of the selection gets the selected columns of another row, or nothing; from says which row.
    private static void Take(EditState state, TrackerSelection s, int[] from, int row2)
    {
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        for (int c = s.Channel1; c <= s.Channel2; c++)
        {
            string fields = Fields(s, c);
            for (int i = 0; i < from.Length && s.Row1 + i < p.Rows; i++)
            {
                int at = (s.Row1 + i) * p.Channels + c - 1;
                cells[at] = CellEdits.Over(cells[at], from[i] < 0 ? CellEdits.Nothing : p.Cells[(s.Row1 + from[i]) * p.Channels + c - 1], fields, "overwrite");
            }
        }

        state.SetCells(s.Pattern, cells);
        Select(state, s, row2);
    }

    /// <summary>Turns the rows around.</summary>
    internal static void Reverse(EditState state, TrackerSelection sel)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null) return;
        int[] from = new int[s.Row2 - s.Row1 + 1];
        for (int i = 0; i < from.Length; i++) from[i] = from.Length - 1 - i;
        Take(state, s, from, s.Row2);
    }

    /// <summary>Turns the rows down; what leaves the end comes in at the start.</summary>
    internal static void Rotate(EditState state, TrackerSelection sel, int rows)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null) return;
        int[] from = new int[s.Row2 - s.Row1 + 1];
        int by = rows % from.Length;
        for (int i = 0; i < from.Length; i++) from[(i + by + from.Length) % from.Length] = i;
        Take(state, s, from, s.Row2);
    }

    /// <summary>Puts empty rows behind every row: factor - 1 of them. What passes the end of the pattern is lost.</summary>
    internal static void Spread(EditState state, TrackerSelection sel, int factor)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null || !state.Within("The factor", factor, 2, ModelLimits.Rows)) return;
        int rows = s.Row2 - s.Row1 + 1;
        int[] from = new int[Math.Min(rows * factor, state.Now.Patterns[s.Pattern].Rows - s.Row1)];
        for (int i = 0; i < from.Length; i++) from[i] = i % factor == 0 ? i / factor : -1;
        Take(state, s, from, s.Row1 + rows * factor - 1);
    }

    /// <summary>Keeps every second row; the rows behind them become empty.</summary>
    internal static void Shrink(EditState state, TrackerSelection sel)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null) return;
        int[] from = new int[s.Row2 - s.Row1 + 1];
        for (int i = 0; i < from.Length; i++) from[i] = i * 2 < from.Length ? i * 2 : -1;
        Take(state, s, from, s.Row1 + (from.Length + 1) / 2 - 1);
    }

    /// <summary>Swaps two channels in the selected rows.</summary>
    internal static void Swap(EditState state, TrackerSelection sel, int a, int b)
    {
        TrackerSelection? s = state.Inside(sel);
        if (s is null || !state.HasChannel(a) || !state.HasChannel(b)) return;
        TrackerPattern p = state.Now.Patterns[s.Pattern];
        TrackerCell[] cells = [.. p.Cells];
        for (int r = s.Row1; r <= s.Row2; r++)
        {
            cells[r * p.Channels + a - 1] = p.Cells[r * p.Channels + b - 1];
            cells[r * p.Channels + b - 1] = p.Cells[r * p.Channels + a - 1];
        }

        state.SetCells(s.Pattern, cells);
    }
}

/// <summary>Random numbers for edits: the same row for the same seed on every machine.</summary>
internal sealed class EditRandom
{
    private double state;

    /// <summary>Starts a row; seeds that differ start different rows.</summary>
    internal EditRandom(uint seed)
    {
        state = seed % 2147483646.0 + 1;
    }

    /// <summary>A number from 0 up to a limit. The row is that of Park and Miller: times 48271, modulo the prime 2^31 - 1, which
    /// stays whole in a double.</summary>
    internal int Below(int limit)
    {
        state = state * 48271 % 2147483647.0;
        return (int)Math.Floor(state / 2147483647.0 * limit);
    }
}
