using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Finds cells and changes them.</summary>
internal static class FindEdits
{
    private static bool In(int value, int? from, int? to) => (from is null || value >= from.Value) && (to is null || value <= to.Value);

    // The number of a note of the question; -1 when nothing is asked, -2 and refused when it is no note.
    private static int NoteOf(EditState state, string? text)
    {
        if (text is null) return -1;
        int note = CellText.NoteOf(text);
        if (note >= 0) return note;
        state.Bad($"{text} is no note.");
        return -2;
    }

    private static bool HasEffect(TrackerCell cell, string letter, TrackerFormat format)
    {
        if (cell.Effect is TrackerEffect.None or TrackerEffect.Raw || TrackerNote.IsParameter(cell.Note)) return false;
        if (EffectLetters.LetterOf(format, cell.Effect) != letter.ToUpperInvariant()[0]) return false;
        return letter.Length == 1 || string.Equals(Num.ToHex(cell.Param / 16, 1), letter.Substring(1, 1), StringComparison.OrdinalIgnoreCase);
    }

    private static bool Matches(TrackerCell cell, TrackerFind f, int low, int high, TrackerFormat format)
    {
        bool parameter = TrackerNote.IsParameter(cell.Note);
        if (low >= 0 || high >= 0)
        {
            if (cell.Note < (low < 0 ? 1 : low) || cell.Note > (high < 0 ? 120 : high)) return false;
        }

        if (f.InstrumentFrom is not null || f.InstrumentTo is not null)
        {
            if (parameter || !In(cell.Instrument, f.InstrumentFrom, f.InstrumentTo)) return false;
        }

        if (f.VolumeLetter is not null || f.VolumeFrom is not null || f.VolumeTo is not null)
        {
            if (parameter || cell.VolumeCommand == VolumeCommand.None || !In(cell.Volume, f.VolumeFrom, f.VolumeTo)) return false;
            if (f.VolumeLetter is not null && EffectLetters.VolumeLetterOf(cell.VolumeCommand) != f.VolumeLetter.ToLowerInvariant()[0]) return false;
        }

        if (f.EffectLetter is null && f.ParamFrom is null && f.ParamTo is null) return true;
        if (f.EffectLetter is not null && !HasEffect(cell, f.EffectLetter, format)) return false;
        bool any = cell.Effect != TrackerEffect.None || cell.Param != 0;
        return !parameter && any && In(cell.Param, f.ParamFrom, f.ParamTo);
    }

    // The columns of a found cell with what it gets; null and refused when a value cannot be.
    private static TrackerCell? Changed(EditState state, TrackerCell cell, TrackerReplace r, TrackerPlace place)
    {
        TrackerFormat format = state.Format;
        if (r.Note is not null) cell = cell with { Note = (byte)(r.Note.Length == 0 ? 0 : CellText.NoteOf(r.Note)) };
        if (r.NoteDelta != 0 && TrackerNote.IsNote(cell.Note))
        {
            int note = cell.Note + r.NoteDelta;
            if (note < 1 || note > 120)
            {
                state.Refuse("AMP7093", $"{CellText.NoteName(cell.Note)} in pattern {place.Pattern}, row {place.Row}, channel {place.Channel} cannot move by {r.NoteDelta}.", place);
                return null;
            }

            cell = cell with { Note = (byte)note };
        }

        if (TrackerNote.IsParameter(cell.Note)) return cell;
        if (r.Instrument is not null) cell = cell with { Instrument = (byte)r.Instrument.Value };
        if (cell.Instrument > 0) cell = cell with { Instrument = (byte)Math.Clamp(cell.Instrument + r.InstrumentDelta, 1, 255) };
        if (r.Volume is not null)
        {
            string text = r.Volume.Length == 1 && cell.VolumeCommand != VolumeCommand.None ? $"{r.Volume}{cell.Volume}" : r.Volume;
            TrackerCell? read = CellEdits.Read(state, $"... .. {(text.Length == 0 ? "..." : text)}", place);
            if (read is null) return null;
            cell = cell with { VolumeCommand = read.Value.VolumeCommand, Volume = read.Value.Volume };
        }

        if (cell.VolumeCommand != VolumeCommand.None)
        {
            cell = cell with { Volume = (ushort)Math.Clamp(cell.Volume + r.VolumeDelta, 0, EffectLetters.VolumeMax(format, cell.VolumeCommand)) };
        }

        if (r.Effect is not null)
        {
            // One letter keeps the number of the cell; a letter and a digit keep the digit behind them.
            string number = Num.ToHex(cell.Param & 255, 2), text = r.Effect;
            if (text.Length == 1 || text.Length == 2) text += number.Substring(text.Length - 1, 3 - text.Length);
            TrackerCell? read = CellEdits.Read(state, $"... .. ... {(text.Length == 0 ? "..." : text)}", place);
            if (read is null) return null;
            cell = cell with { Effect = read.Value.Effect, Param = read.Value.Param };
        }

        if (cell.Effect != TrackerEffect.None) cell = cell with { Param = (ushort)Math.Clamp(cell.Param + r.ParamDelta, 0, 255) };
        return cell;
    }

    /// <summary>Changes every cell that matches, in a selection, a pattern, or the whole song.</summary>
    internal static void Replace(EditState state, TrackerFind find, TrackerReplace replace, TrackerSelection? sel, int? pattern)
    {
        int low = NoteOf(state, find.NoteFrom), high = NoteOf(state, find.NoteTo);
        if (high == -1 && low > TrackerNote.Max) high = low;
        if (replace.Note is not null && replace.Note.Length > 0) NoteOf(state, replace.Note);
        if (find.VolumeLetter is not null && find.VolumeLetter.Length != 1) state.Bad("The volume to find is one letter.");
        if (find.EffectLetter is not null && find.EffectLetter.Length is not (1 or 2)) state.Bad("The effect to find is a letter, or a letter and a digit.");
        if (replace.Instrument is not null) state.Within("The instrument", replace.Instrument.Value, 0, 255);
        TrackerSelection? s = sel is null || state.Refused ? null : state.Inside(sel);
        if (pattern is not null && sel is null && !state.Refused) state.Pattern(pattern.Value);
        if (state.Refused) return;
        TrackerModule m = state.Now;
        TrackerPattern[] patterns = [.. m.Patterns];
        int from = s is not null ? s.Pattern : pattern ?? 0, to = s is not null ? s.Pattern : pattern ?? patterns.Length - 1;
        for (int i = from; i <= to; i++)
        {
            TrackerPattern p = patterns[i];
            TrackerCell[] cells = [.. p.Cells];
            int found = 0;
            for (int k = 0; k < cells.Length; k++)
            {
                int row = k / p.Channels, channel = k % p.Channels + 1;
                if (s is not null && (row < s.Row1 || row > s.Row2 || channel < s.Channel1 || channel > s.Channel2)) continue;
                if (!Matches(cells[k], find, low, high, state.Format)) continue;
                TrackerCell? made = Changed(state, cells[k], replace, CellEdits.At(i, row, channel));
                if (made is null) return;
                cells[k] = made.Value;
                found++;
            }

            if (found > 0) patterns[i] = p with { Cells = [.. cells] };
        }

        state.Now = m with { Patterns = [.. patterns] };
    }
}
