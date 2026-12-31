namespace Ample.Language.Tests;

/// <summary>
/// AMP2012 says which entry of a clip's notes is not a note (external feedback of 2026-12-30, B10: a clip of about a thousand notes had 74 entries
/// that ran past their bar, and the message named none of them). The notes themselves are never changed: a note that crosses its bar stays an error.
/// </summary>
public class NotesErrorNamesTheEntryTests
{
    private const string Head = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\nmidi-clip c at 1 for 4 {\n  notes ";

    private static Diagnostic Error(string notes)
        => Assert.Single(Parser.Parse(Head + notes + "\n}\n", Corpus.Spec).Diagnostics, d => d.Code == "AMP2012");

    [Fact]
    public void The_first_entry_that_runs_past_its_bar_is_named_with_its_number()
    {
        Diagnostic d = Error("1:1:1:60:100 2:1:1:62:100 3:3.75:0.5:74:98 4:1:1:65:100");
        Assert.Contains("Entry 3 is not such a note: 3:3.75:0.5:74:98.", d.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("entries in all", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void More_than_one_wrong_entry_gives_the_first_and_the_count()
    {
        Diagnostic d = Error("1:4:1.5:60:100 2:1:1:62:100 3:1:1:200:98 4:1:1:65:100");
        Assert.Contains("Entry 1 is not such a note: 1:4:1.5:60:100 (2 entries in all).", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_entry_that_cannot_be_read_is_named_the_same_way()
    {
        Diagnostic d = Error("1:1:1:60:100 2:1:one:62:100");
        Assert.Contains("Entry 2 is not such a note: 2:1:one:62:100.", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Notes_that_are_right_give_no_error_and_are_read_as_before()
    {
        AmpleDocument doc = Parser.Parse(Head + "1:1:1:60:100 2:0:4:62:100\n}\n", Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2012");
        Assert.Null(StructuredMidiNotes.FirstInvalid("1:1:1:60:100 2:0:4:62:100", StructuredMidiNotes.MicrobeatsPerBeat, ClipBars.Of(4.0)));
    }
}
