using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What a key of the grid does, for every command that needs only the grid and the module. Copy, paste, play and the windows belong to the view. The twin of
/// <c>web/lib/tracker-host/actions.mjs</c>.</summary>
public static class TrackerActions
{
    /// <summary>Does a command of <see cref="TrackerKeys"/>.</summary>
    /// <param name="command">Its id.</param>
    /// <param name="grid">The grid.</param>
    /// <param name="module">The module.</param>
    /// <returns>What it did, or null when the view has to do it.</returns>
    public static TrackerGridStep? Do(string command, TrackerGridModel grid, TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(module);
        if (Moves(command, "select-", out (int Dx, int Dy, TrackerGridUnit Unit) by)) return new TrackerGridStep(grid.Extend(module, by.Dx, by.Dy, by.Unit));
        if (Moves(command, "", out by)) return new TrackerGridStep(grid.Move(module, by.Dx, by.Dy, by.Unit));
        if (command.StartsWith("octave-", StringComparison.Ordinal))
        {
            int octave = command[7..] switch { "down" => grid.Octave - 1, "up" => grid.Octave + 1, string n => n[0] - '0' };
            return new TrackerGridStep(grid with { Octave = Math.Clamp(octave, 0, 9) });
        }

        if (command.StartsWith("step-", StringComparison.Ordinal))
        {
            int step = command[5..] switch { "down" => grid.EditStep - 1, "up" => grid.EditStep + 1, string n => n[0] - '0' };
            return new TrackerGridStep(grid with { EditStep = Math.Clamp(step, 0, 64) });
        }

        TrackerSelection s = grid.Range();
        switch (command)
        {
            case "record": return new TrackerGridStep(grid with { Record = !grid.Record });
            case "follow": return new TrackerGridStep(grid with { Follow = !grid.Follow });
            case "note-off": return grid.Sign(module, TrackerNote.Off);
            case "note-cut": return grid.Sign(module, TrackerNote.Cut);
            case "note-fade": return grid.Sign(module, TrackerNote.Fade);
            case "select-more": return new TrackerGridStep(grid.SelectMore(module));
            case "mark-begin" or "mark-end":
                TrackerSelection mark = grid.Selection ?? new TrackerSelection(grid.Pattern, grid.Row, grid.Channel, TrackerColumn.Note, grid.Row, grid.Channel, TrackerColumn.Param);
                mark = command == "mark-begin"
                    ? mark with { Row1 = grid.Row, Channel1 = grid.Channel, Column1 = TrackerColumn.Note }
                    : mark with { Row2 = grid.Row, Channel2 = grid.Channel, Column2 = TrackerColumn.Param };
                return new TrackerGridStep(grid with { Selection = mark });
            case "pick-instrument": return grid.PickInstrument(module);
            case "clear" when grid.Selection is null: return Change(grid, grid.Type(module, '.'));
            case "clear": return Change(grid, new TrackerEditCommand.Clear(s));
            case "clear-close": return Rows(grid, module, delete: true, whole: false);
            case "insert": return Rows(grid, module, delete: false, whole: false);
            case "row-close": return Rows(grid, module, delete: true, whole: true);
            case "row-insert": return Rows(grid, module, delete: false, whole: true);
            case "transpose-up": return Change(grid, new TrackerEditCommand.Transpose(s, 1));
            case "transpose-down": return Change(grid, new TrackerEditCommand.Transpose(s, -1));
            case "transpose-octave-up": return Change(grid, new TrackerEditCommand.Transpose(s, 12));
            case "transpose-octave-down": return Change(grid, new TrackerEditCommand.Transpose(s, -12));
            case "interpolate-volume": return Fill(grid, s, "volume");
            case "interpolate-effect": return Fill(grid, s, "effect");
            case "interpolate-note": return Fill(grid, s, "note");
            case "set-instrument":
                return grid.Instrument > 0
                    ? Change(grid, new TrackerEditCommand.ChangeInstrument(s, grid.Instrument))
                    : new TrackerGridStep(grid, null, "Pick an instrument first.");
            default: return null;
        }
    }

    // left, right, up, down, page-up, page-down, first, last, channel-next, channel-previous, channel-first, channel-last, order-next, order-previous
    private static bool Moves(string command, string prefix, out (int Dx, int Dy, TrackerGridUnit Unit) by)
    {
        by = default;
        if (!command.StartsWith(prefix, StringComparison.Ordinal)) return false;
        (int, int, TrackerGridUnit)? found = command[prefix.Length..] switch
        {
            "left" => (-1, 0, TrackerGridUnit.Column),
            "right" => (1, 0, TrackerGridUnit.Column),
            "up" => (0, -1, TrackerGridUnit.Row),
            "down" => (0, 1, TrackerGridUnit.Row),
            "page-up" => (0, -1, TrackerGridUnit.Page),
            "page-down" => (0, 1, TrackerGridUnit.Page),
            "row-first" => (0, -1, TrackerGridUnit.Edge),
            "row-last" => (0, 1, TrackerGridUnit.Edge),
            "channel-next" => (1, 0, TrackerGridUnit.Channel),
            "channel-previous" => (-1, 0, TrackerGridUnit.Channel),
            "channel-first" => (-1, 0, TrackerGridUnit.Edge),
            "channel-last" => (1, 0, TrackerGridUnit.Edge),
            "order-next" => (1, 0, TrackerGridUnit.Order),
            "order-previous" => (-1, 0, TrackerGridUnit.Order),
            _ => null,
        };
        by = found ?? default;
        return found is not null;
    }

    // a change of the pattern needs record, as typing does: a key that is pressed by accident changes nothing
    private static TrackerGridStep Change(TrackerGridModel grid, TrackerEditCommand command) =>
        grid.Record ? new TrackerGridStep(grid with { Nibble = 0 }, command) : new TrackerGridStep(grid, null, "Record is off, so nothing is changed.");

    // clearing the cell under the cursor moves on by the edit step, and typing has said already when record is off
    private static TrackerGridStep Change(TrackerGridModel grid, TrackerGridStep typed) => typed.Command is null ? typed with { Next = grid } : typed;

    private static TrackerGridStep Fill(TrackerGridModel grid, TrackerSelection s, string column) =>
        s.Row2 - s.Row1 < 2
            ? new TrackerGridStep(grid, null, "Select at least three rows: the first and the last give the values.")
            : Change(grid, new TrackerEditCommand.Interpolate(s, column));

    private static TrackerGridStep Rows(TrackerGridModel grid, TrackerModule module, bool delete, bool whole)
    {
        TrackerSelection s = grid.Range();
        int count = s.Row2 - s.Row1 + 1;
        System.Collections.Immutable.ImmutableArray<int> channels = whole ? [] : [.. Enumerable.Range(s.Channel1, s.Channel2 - s.Channel1 + 1)];
        TrackerEditCommand command = delete
            ? new TrackerEditCommand.DeleteRow(grid.Pattern, s.Row1, channels, "shift", count)
            : new TrackerEditCommand.InsertRow(grid.Pattern, s.Row1, channels, "shift", count);
        return Change(grid.Click(module, new TrackerGridPlace(s.Row1, grid.Channel, grid.Column)), command);
    }
}
