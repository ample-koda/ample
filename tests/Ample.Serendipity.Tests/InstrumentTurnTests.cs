using static Ample.Serendipity.FuseChainHost;

namespace Ample.Serendipity.Tests;

/// <summary>How an instrument that plays live gets the values of an edit, by what it plays and what is on its way.</summary>
public sealed class InstrumentTurnTests
{
    /// <summary>A plugin that is about to be replaced is not given the edit: it would go with it, and the one that comes has the values from before.</summary>
    /// <param name="plays">The values it plays.</param>
    /// <param name="coming">The values on their way, or null.</param>
    /// <param name="written">Whether those were written; else a drag.</param>
    /// <param name="how">What happens for the text "new".</param>
    [Theory]
    [InlineData("new", null, false, nameof(InstrumentTurn.Nothing))]
    [InlineData("old", null, false, nameof(InstrumentTurn.Running))]
    [InlineData("new", "old", true, nameof(InstrumentTurn.Again))]
    [InlineData("new", "old", false, nameof(InstrumentTurn.Again))]
    [InlineData("old", "other", true, nameof(InstrumentTurn.Again))]
    [InlineData("old", "new", true, nameof(InstrumentTurn.Nothing))]
    [InlineData("old", "new", false, nameof(InstrumentTurn.Again))]
    public void An_edit_never_goes_to_what_is_about_to_be_replaced(string plays, string? coming, bool written, string how) =>
        Assert.Equal(how, HowToTurn("new", plays, coming is null ? null : (coming, written)).ToString());
}
