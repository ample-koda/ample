namespace Ample.Tracker;

/// <summary>Where everything of a module stands in its text, and the way back. Null spans are things that are not in the
/// text.</summary>
public sealed partial class TrackerTextMap
{
    /// <summary>The line (from 1) of a row, or -1 when the row is not written.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The row.</param>
    /// <returns>The line.</returns>
    public partial int LineOfRow(int pattern, int row);

    /// <summary>The characters of a row without its line end.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The row.</param>
    /// <returns>The span.</returns>
    public partial TextSpan? SpanOfRow(int pattern, int row);

    /// <summary>The characters of one column of a cell.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The row.</param>
    /// <param name="channel">The channel, from 1.</param>
    /// <param name="column">The column.</param>
    /// <returns>The span.</returns>
    public partial TextSpan? SpanOfCell(int pattern, int row, int channel, TrackerColumn column);

    /// <summary>The whole section of a pattern.</summary>
    /// <param name="number">From 0.</param>
    /// <returns>The span.</returns>
    public partial TextSpan? SpanOfPattern(int number);

    /// <summary>The whole section of an instrument.</summary>
    /// <param name="number">From 1.</param>
    /// <returns>The span.</returns>
    public partial TextSpan? SpanOfInstrument(int number);

    /// <summary>The whole section of a sample.</summary>
    /// <param name="number">From 1.</param>
    /// <returns>The span.</returns>
    public partial TextSpan? SpanOfSample(int number);

    /// <summary>The whole section of an order list.</summary>
    /// <param name="number">From 0.</param>
    /// <returns>The span.</returns>
    public partial TextSpan? SpanOfSequence(int number);

    /// <summary>The line of a channel.</summary>
    /// <param name="number">From 1.</param>
    /// <returns>The span.</returns>
    public partial TextSpan? SpanOfChannel(int number);

    /// <summary>What stands at a place of the text; Field names the section when it is not a pattern.</summary>
    /// <param name="offset">The place.</param>
    /// <returns>The place in the module; Line and Column are always given.</returns>
    public partial TrackerPlace PlaceAt(int offset);

    /// <summary>How many lines the text has.</summary>
    public partial int Lines { get; }
}
