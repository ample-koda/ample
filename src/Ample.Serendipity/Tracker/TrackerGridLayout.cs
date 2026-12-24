using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>A place in the grid.</summary>
/// <param name="Row">The row, from 0.</param>
/// <param name="Channel">The channel, from 1.</param>
/// <param name="Column">The column.</param>
public readonly record struct TrackerGridPlace(int Row, int Channel, TrackerColumn Column);

/// <summary>A box in the drawing, in the units of the character width.</summary>
/// <param name="X">The left side.</param>
/// <param name="Y">The top.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct TrackerGridBox(double X, double Y, double Width, double Height);

/// <summary>Where the cells of a pattern lie: a gutter with the row numbers, then every channel as <c> C-4 05 v40 G04 </c> in a font whose characters are all as wide. Pure, the
/// twin of <c>layout</c> in <c>web/lib/tracker-host/grid-model.mjs</c>.</summary>
public sealed record TrackerGridLayout
{
    /// <summary>Makes it.</summary>
    /// <param name="fontSize">The size of the font, 9 to 24.</param>
    /// <param name="charWidth">The width of one character of it.</param>
    /// <param name="rows">The rows of the pattern.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="wideInstruments">Whether an instrument number needs three digits.</param>
    public TrackerGridLayout(double fontSize, double charWidth, int rows, int channels, bool wideInstruments = false)
    {
        CharWidth = charWidth;
        RowHeight = Math.Ceiling(Math.Clamp(fontSize, 9, 24) * 1.4);
        Rows = rows;
        Channels = channels;
        InstrumentDigits = wideInstruments ? 3 : 2;
        GutterChars = (rows > 1000 ? 4 : rows > 100 ? 3 : 2) + 2;
        ChannelChars = 15 + InstrumentDigits;
    }

    /// <summary>The width of one character.</summary>
    public double CharWidth { get; }

    /// <summary>The height of a row.</summary>
    public double RowHeight { get; }

    /// <summary>The rows of the pattern.</summary>
    public int Rows { get; }

    /// <summary>The channels.</summary>
    public int Channels { get; }

    /// <summary>The digits of an instrument number, 2 or 3.</summary>
    public int InstrumentDigits { get; }

    /// <summary>The characters of the gutter.</summary>
    public int GutterChars { get; }

    /// <summary>The characters of a channel with a space on both sides.</summary>
    public int ChannelChars { get; }

    /// <summary>The width of the gutter.</summary>
    public double Gutter => GutterChars * CharWidth;

    /// <summary>The width of a channel.</summary>
    public double ChannelWidth => ChannelChars * CharWidth;

    /// <summary>The whole width.</summary>
    public double Width => Gutter + (Channels * ChannelWidth);

    /// <summary>The whole height.</summary>
    public double Height => Rows * RowHeight;

    /// <summary>The first character of a column inside its channel.</summary>
    /// <param name="column">The column.</param>
    /// <returns>The place, from 0.</returns>
    public int StartOf(TrackerColumn column) => column switch
    {
        TrackerColumn.Note => 1,
        TrackerColumn.Instrument => 5,
        TrackerColumn.Volume => 6 + InstrumentDigits,
        TrackerColumn.Effect => 10 + InstrumentDigits,
        _ => 11 + InstrumentDigits,
    };

    /// <summary>How many characters a column has.</summary>
    /// <param name="column">The column.</param>
    /// <returns>The number.</returns>
    public int CharsOf(TrackerColumn column) => column switch
    {
        TrackerColumn.Note or TrackerColumn.Volume => 3,
        TrackerColumn.Instrument => InstrumentDigits,
        TrackerColumn.Effect => 1,
        _ => 2,
    };

    /// <summary>The box of a column of a cell, with row 0 at the top and nothing scrolled away.</summary>
    /// <param name="place">The place.</param>
    /// <returns>The box.</returns>
    public TrackerGridBox BoxOf(TrackerGridPlace place) => new(
        Gutter + ((((place.Channel - 1) * ChannelChars) + StartOf(place.Column)) * CharWidth), place.Row * RowHeight, CharsOf(place.Column) * CharWidth, RowHeight);

    /// <summary>The cell under a point. A space belongs to the column before it, the first space of a channel to its note; a point outside goes to the nearest cell.</summary>
    /// <param name="x">From the left of the gutter, nothing scrolled away.</param>
    /// <param name="y">From the top of row 0.</param>
    /// <returns>The place.</returns>
    public TrackerGridPlace PlaceAt(double x, double y)
    {
        int row = Math.Clamp((int)Math.Floor(y / RowHeight), 0, Rows - 1);
        double chars = Math.Max(0, (x - Gutter) / CharWidth);
        int channel = (int)Math.Min(Channels - 1, Math.Floor(chars / ChannelChars));
        double inside = chars - (channel * ChannelChars);
        TrackerColumn column = TrackerColumn.Note;
        for (TrackerColumn next = TrackerColumn.Instrument; next <= TrackerColumn.Param; next++)
        {
            if (inside >= StartOf(next)) column = next;
        }

        return new TrackerGridPlace(row, channel + 1, column);
    }

    /// <summary>The first row to show so that a row is in the middle, or at the edge of the pattern.</summary>
    /// <param name="row">The row.</param>
    /// <param name="shown">How many rows fit.</param>
    /// <param name="rows">The rows of the pattern.</param>
    /// <returns>The first row.</returns>
    public static int Centered(int row, int shown, int rows) => Math.Clamp(row - (shown / 2), 0, Math.Max(0, rows - shown));

    /// <summary>The first row (or channel) to show so that one is in view, moving no further than needed.</summary>
    /// <param name="first">The first one shown now.</param>
    /// <param name="at">The one that must be seen.</param>
    /// <param name="shown">How many fit.</param>
    /// <param name="count">How many there are.</param>
    /// <returns>The first one, from 0.</returns>
    public static int InView(int first, int at, int shown, int count)
    {
        int next = at < first ? at : at >= first + shown ? at - shown + 1 : first;
        return Math.Clamp(next, 0, Math.Max(0, count - shown));
    }
}
