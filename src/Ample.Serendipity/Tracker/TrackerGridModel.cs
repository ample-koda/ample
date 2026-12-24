using System.Collections.Immutable;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What one move of the cursor counts.</summary>
public enum TrackerGridUnit
{
    /// <summary>The next column, over the border of a channel.</summary>
    Column,

    /// <summary>One row.</summary>
    Row,

    /// <summary>Sixteen rows.</summary>
    Page,

    /// <summary>A channel, in the same column.</summary>
    Channel,

    /// <summary>The first or last row, the first or last channel.</summary>
    Edge,

    /// <summary>The next pattern in the order list.</summary>
    Order,
}

/// <summary>What an action of the editor did.</summary>
/// <param name="Next">The state afterwards.</param>
/// <param name="Command">The change of the text, or null.</param>
/// <param name="Status">What the status line says; empty for nothing new.</param>
/// <param name="Notes">The notes to sound while typing, as note bytes.</param>
public sealed record TrackerGridStep(TrackerGridModel Next, TrackerEditCommand? Command = null, string Status = "", ImmutableArray<byte> Notes = default)
{
    /// <summary>Whether the key was refused: a status and no command.</summary>
    public bool Refused => Command is null && Status.Length > 0;
}

/// <summary>
/// The state of the pattern grid: where the cursor is, what is selected, and what is typed with. It draws nothing, reads no clock and changes no text: every method gives a new state
/// and, when the song must change, the command for it. The twin of <c>web/lib/tracker-host/grid-model.mjs</c>, tested with the same corpus (<c>spec-tests/tracker-ui/grid.json</c>).
/// </summary>
public sealed partial record TrackerGridModel
{
    /// <summary>The order list, from 0.</summary>
    public int Sequence { get; init; }

    /// <summary>The place in the order list, from 0.</summary>
    public int Order { get; init; }

    /// <summary>The pattern on screen.</summary>
    public int Pattern { get; init; }

    /// <summary>The row of the cursor, from 0.</summary>
    public int Row { get; init; }

    /// <summary>The channel of the cursor, from 1.</summary>
    public int Channel { get; init; } = 1;

    /// <summary>The column of the cursor.</summary>
    public TrackerColumn Column { get; init; }

    /// <summary>How many digits were typed at this place.</summary>
    public int Nibble { get; init; }

    /// <summary>The selection: its first corner is where it began, its second moves. Null for none.</summary>
    public TrackerSelection? Selection { get; init; }

    /// <summary>The octave of the lower row of keys, 0 to 9.</summary>
    public int Octave { get; init; } = 4;

    /// <summary>How far the cursor goes down after a note, 0 to 64.</summary>
    public int EditStep { get; init; } = 1;

    /// <summary>The instrument that notes are typed with; 0 writes none.</summary>
    public int Instrument { get; init; } = 1;

    /// <summary>Whether typing changes the pattern.</summary>
    public bool Record { get; init; }

    /// <summary>Whether the grid goes along with the playing row.</summary>
    public bool Follow { get; init; } = true;

    /// <summary>Whether a note played along keeps the ticks it came late.</summary>
    public bool KeepTiming { get; init; }

    /// <summary>Whether the cursor goes on in the next order at the end of a pattern.</summary>
    public bool WrapOrders { get; init; }

    /// <summary>Over how many channels, from the cursor on, the notes of a chord are spread.</summary>
    public int ChordChannels { get; init; } = 4;

    /// <summary>How many rows fit on the screen.</summary>
    public int RowsShown { get; init; } = 32;

    /// <summary>How many channels fit on the screen.</summary>
    public int ChannelsShown { get; init; } = 8;

    /// <summary>The first row on the screen.</summary>
    public int FirstRow { get; init; }

    /// <summary>The first channel on the screen, from 0.</summary>
    public int FirstChannel { get; init; }

    /// <summary>The rows of the pattern on screen.</summary>
    /// <param name="module">The module.</param>
    /// <returns>At least 1.</returns>
    public int Rows(TrackerModule module) => Shape(module, Pattern).Rows;

    /// <summary>The cell under the cursor.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The cell.</returns>
    public TrackerCell Cell(TrackerModule module) => TrackerCells.At(module, Pattern, Row, Channel);

    /// <summary>The place in the order list before or after one, over the skip and end marks; -1 when there is none.</summary>
    /// <param name="module">The module.</param>
    /// <param name="sequence">The order list.</param>
    /// <param name="order">From where.</param>
    /// <param name="step">1 or -1.</param>
    /// <returns>The order.</returns>
    public static int NextOrder(TrackerModule module, int sequence, int order, int step)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (sequence < 0 || sequence >= module.Sequences.Length) return -1;
        ImmutableArray<ushort> orders = module.Sequences[sequence].Orders;
        for (int at = order + step; at >= 0 && at < orders.Length; at += step)
        {
            if (orders[at] < module.Patterns.Length) return at;
        }

        return -1;
    }

    /// <summary>How heavy the line of a row is: 2 at a bar, 1 at a beat, 0 between.</summary>
    /// <param name="module">The module.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The row.</param>
    /// <returns>The weight.</returns>
    public static int Accent(TrackerModule module, int pattern, int row)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (pattern < 0 || pattern >= module.Patterns.Length) return 0;
        TrackerPattern p = module.Patterns[pattern];
        int beat = p.RowsPerBeat > 0 ? p.RowsPerBeat : module.Profile.RowsPerBeat, bar = p.RowsPerMeasure > 0 ? p.RowsPerMeasure : module.Profile.RowsPerMeasure;
        return bar > 0 && row % bar == 0 ? 2 : beat > 0 && row % beat == 0 ? 1 : 0;
    }

    /// <summary>The state after the module changed: every number is inside it again.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The state.</returns>
    public TrackerGridModel Inside(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        int pattern = Math.Clamp(Pattern, 0, Math.Max(0, module.Patterns.Length - 1));
        (int rows, int channels) = Shape(module, pattern);
        TrackerGridModel next = this with
        {
            Sequence = Math.Clamp(Sequence, 0, Math.Max(0, module.Sequences.Length - 1)),
            Pattern = pattern,
            Row = Math.Clamp(Row, 0, rows - 1),
            Channel = Math.Clamp(Channel, 1, channels),
            Octave = Math.Clamp(Octave, 0, 9),
            EditStep = Math.Clamp(EditStep, 0, 64),
            ChordChannels = Math.Clamp(ChordChannels, 1, 32),
            Selection = Selection is { } s && s.Pattern == pattern ? Clamped(s, rows, channels) : null,
        };
        return next.Seen(rows, channels);
    }

    /// <summary>Moves the cursor and lets the selection go.</summary>
    /// <param name="module">The module.</param>
    /// <param name="dx">To the right (columns, channels, orders).</param>
    /// <param name="dy">Down (rows).</param>
    /// <param name="unit">What is counted.</param>
    /// <returns>The state.</returns>
    public TrackerGridModel Move(TrackerModule module, int dx, int dy, TrackerGridUnit unit) => Moved(module, dx, dy, unit) with { Selection = null };

    /// <summary>Moves the cursor and takes the selection along; a new selection begins at the cursor. A selection stays in one pattern.</summary>
    /// <param name="module">The module.</param>
    /// <param name="dx">To the right.</param>
    /// <param name="dy">Down.</param>
    /// <param name="unit">What is counted; the next order is no selection and does nothing.</param>
    /// <returns>The state.</returns>
    public TrackerGridModel Extend(TrackerModule module, int dx, int dy, TrackerGridUnit unit)
    {
        if (unit == TrackerGridUnit.Order) return this;
        TrackerGridModel next = (this with { WrapOrders = false }).Moved(module, dx, dy, unit) with { WrapOrders = WrapOrders };
        TrackerSelection from = Selection ?? new TrackerSelection(Pattern, Row, Channel, Column, Row, Channel, Column);
        return next with { Selection = @from with { Row2 = next.Row, Channel2 = next.Channel, Column2 = next.Column } };
    }

    /// <summary>Puts the cursor at a place, as a click does.</summary>
    /// <param name="module">The module.</param>
    /// <param name="place">The place.</param>
    /// <param name="extend">Whether the selection goes on to there (Shift, or dragging).</param>
    /// <returns>The state.</returns>
    public TrackerGridModel Click(TrackerModule module, TrackerGridPlace place, bool extend = false)
    {
        (int rows, int channels) = Shape(module, Pattern);
        TrackerGridModel next = this with { Row = Math.Clamp(place.Row, 0, rows - 1), Channel = Math.Clamp(place.Channel, 1, channels), Column = place.Column, Nibble = 0 };
        if (!extend) return (next with { Selection = null }).Seen(rows, channels);
        TrackerSelection from = Selection ?? new TrackerSelection(Pattern, Row, Channel, Column, Row, Channel, Column);
        return (next with { Selection = @from with { Row2 = next.Row, Channel2 = next.Channel, Column2 = next.Column } }).Seen(rows, channels);
    }

    /// <summary>Selects the channel under the cursor; once more, the whole pattern.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The state.</returns>
    public TrackerGridModel SelectMore(TrackerModule module)
    {
        (int rows, int channels) = Shape(module, Pattern);
        TrackerSelection channel = new(Pattern, 0, Channel, TrackerColumn.Note, rows - 1, Channel, TrackerColumn.Param);
        TrackerSelection pattern = new(Pattern, 0, 1, TrackerColumn.Note, rows - 1, channels, TrackerColumn.Param);
        return this with { Selection = Selection == channel || Selection == pattern ? pattern : channel };
    }

    /// <summary>Shows an order (a double click on it, or the playing song).</summary>
    /// <param name="module">The module.</param>
    /// <param name="order">The order.</param>
    /// <param name="row">The row in its pattern.</param>
    /// <returns>The state; the same one when the order is a mark.</returns>
    public TrackerGridModel GoTo(TrackerModule module, int order, int row)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (Sequence >= module.Sequences.Length || order < 0 || order >= module.Sequences[Sequence].Orders.Length) return this;
        int pattern = module.Sequences[Sequence].Orders[order];
        if (pattern >= module.Patterns.Length) return this;
        return (this with { Order = order, Pattern = pattern, Row = row, Nibble = 0, Selection = pattern == Pattern ? Selection : null }).Inside(module);
    }

    /// <summary>The state while the song plays: with Follow on, the playing row is under the cursor and in the middle.</summary>
    /// <param name="module">The module.</param>
    /// <param name="playing">The row that is heard.</param>
    /// <returns>The state.</returns>
    public TrackerGridModel Following(TrackerModule module, TrackerRowTime playing)
    {
        if (!Follow) return this;
        TrackerGridModel next = Order == playing.Order && Pattern == playing.Pattern ? this with { Row = playing.Row } : GoTo(module, playing.Order, playing.Row);
        (int rows, _) = Shape(module, next.Pattern);
        return next with { Row = Math.Clamp(next.Row, 0, rows - 1), FirstRow = TrackerGridLayout.Centered(playing.Row, RowsShown, rows) };
    }

    /// <summary>What a command works on: the selection from its upper left to its lower right corner, or the cell under the cursor.</summary>
    /// <param name="whole">Without a selection: the whole cell, or only the column of the cursor.</param>
    /// <returns>The range.</returns>
    public TrackerSelection Range(bool whole = true)
    {
        if (Selection is { } s)
        {
            bool turn = s.Channel1 > s.Channel2 || (s.Channel1 == s.Channel2 && s.Column1 > s.Column2);
            int top = Math.Min(s.Row1, s.Row2), bottom = Math.Max(s.Row1, s.Row2);
            return turn
                ? new TrackerSelection(s.Pattern, top, s.Channel2, s.Column2, bottom, s.Channel1, s.Column1)
                : new TrackerSelection(s.Pattern, top, s.Channel1, s.Column1, bottom, s.Channel2, s.Column2);
        }

        if (whole) return new TrackerSelection(Pattern, Row, Channel, TrackerColumn.Note, Row, Channel, TrackerColumn.Param);
        bool effect = Column >= TrackerColumn.Effect;
        return new TrackerSelection(Pattern, Row, Channel, effect ? TrackerColumn.Effect : Column, Row, Channel, effect ? TrackerColumn.Param : Column);
    }

    /// <summary>What the status line says about the cursor.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The line.</returns>
    public string Status(TrackerModule module)
    {
        TrackerCell cell = Cell(module);
        string note = cell.Note == TrackerNote.None ? "note empty" : "note " + CellCodec.NoteName(cell.Note).TrimEnd();
        return $"Row {TrackerCells.Two(Row)}, channel {TrackerCells.Number(Channel)}, {note}. {TrackerCells.EffectLine(cell, module.Profile.Format)}";
    }

    /// <summary>The cursor as a screen reader says it.</summary>
    /// <param name="module">The module.</param>
    /// <returns>The words.</returns>
    public string Spoken(TrackerModule module) =>
        $"Row {TrackerCells.Number(Row)}, channel {TrackerCells.Number(Channel)}, {TrackerCells.Spoken(Cell(module), module.Profile.Format)}";

    // the rows and channels of a pattern; one that is not there is an empty row
    private static (int Rows, int Channels) Shape(TrackerModule module, int pattern)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (pattern < 0 || pattern >= module.Patterns.Length) return (1, Math.Max(1, module.Channels.Length));
        TrackerPattern p = module.Patterns[pattern];
        return (Math.Max(1, p.Rows), Math.Max(1, p.Channels));
    }

    private static TrackerSelection Clamped(TrackerSelection s, int rows, int channels) => s with
    {
        Row1 = Math.Clamp(s.Row1, 0, rows - 1),
        Row2 = Math.Clamp(s.Row2, 0, rows - 1),
        Channel1 = Math.Clamp(s.Channel1, 1, channels),
        Channel2 = Math.Clamp(s.Channel2, 1, channels),
    };

    private TrackerGridModel Seen(int rows, int channels) => this with
    {
        FirstRow = TrackerGridLayout.InView(FirstRow, Row, RowsShown, rows),
        FirstChannel = TrackerGridLayout.InView(FirstChannel, Channel - 1, ChannelsShown, channels),
    };

    private TrackerGridModel Moved(TrackerModule module, int dx, int dy, TrackerGridUnit unit)
    {
        (int rows, int channels) = Shape(module, Pattern);
        TrackerGridModel next = this with { Nibble = 0 };
        switch (unit)
        {
            case TrackerGridUnit.Column:
                int at = Math.Clamp(((Channel - 1) * 5) + (int)Column + dx, 0, (channels * 5) - 1);
                next = next with { Channel = (at / 5) + 1, Column = (TrackerColumn)(at % 5) };
                break;
            case TrackerGridUnit.Channel:
                next = next with { Channel = Math.Clamp(Channel + dx, 1, channels) };
                break;
            case TrackerGridUnit.Edge:
                next = next with { Row = dy < 0 ? 0 : dy > 0 ? rows - 1 : Row, Channel = dx < 0 ? 1 : dx > 0 ? channels : Channel };
                break;
            case TrackerGridUnit.Order:
                int order = NextOrder(module, Sequence, Order, dx < 0 ? -1 : 1);
                return order < 0 || dx == 0 ? next : next.GoTo(module, order, Row);
            default:
                return next.Down(module, dy * (unit == TrackerGridUnit.Page ? 16 : 1));
        }

        return next.Seen(rows, channels);
    }

    // rows down (or up); past an end it goes on in the next order only when the setting says so
    private TrackerGridModel Down(TrackerModule module, int count)
    {
        (int rows, int channels) = Shape(module, Pattern);
        int row = Row + count;
        if (WrapOrders && (row < 0 || row >= rows))
        {
            int order = NextOrder(module, Sequence, Order, count < 0 ? -1 : 1);
            if (order >= 0)
            {
                int other = Shape(module, module.Sequences[Sequence].Orders[order]).Rows;
                return GoTo(module, order, row < 0 ? Math.Max(0, other + row) : Math.Min(row - rows, other - 1));
            }
        }

        return (this with { Row = Math.Clamp(row, 0, rows - 1) }).Seen(rows, channels);
    }
}
