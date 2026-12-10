namespace Ample.Serendipity.Tests;

/// <summary>What the piano roll does after a gesture (owner finding 2026-12-01: in the read-only roll of a pipeline a note could be added and right-click removed one).</summary>
public sealed class RollWriteTests
{
    [Theory]
    [InlineData(false, "1:0:1:60:100", "1:0:1:60:100 1:1:1:62:100", RollWrite.Outcome.Write)]
    [InlineData(true, "1:0:1:60:100", "1:0:1:60:100 1:1:1:62:100", RollWrite.Outcome.Refuse)]    // an added note is taken back
    [InlineData(true, "1:0:1:60:100", "", RollWrite.Outcome.Refuse)]                             // a removed one too
    [InlineData(true, "1:0:1:60:100", "1:0:1:60:100", RollWrite.Outcome.Nothing)]                // a click that only selected
    [InlineData(false, "1:0:1:60:100", "1:0:1:60:100", RollWrite.Outcome.Write)]                 // an editable roll writes as before
    [InlineData(true, null, "1:0:1:60:100", RollWrite.Outcome.Refuse)]
    public void A_read_only_roll_takes_every_change_back_and_an_editable_one_writes_it(bool readOnly, string? before, string after, RollWrite.Outcome expected) =>
        Assert.Equal(expected, RollWrite.Decide(readOnly, before, after));
}
