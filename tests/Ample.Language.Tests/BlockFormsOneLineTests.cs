namespace Ample.Language.Tests;

/// <summary>
/// The form of notes or a pattern (over several lines, or on one) is changed in a block that itself stands on one line as in any other: by the function, so that the
/// assistant of the Studio and the one of the server, which each call it their own way, do the same.
/// </summary>
public sealed class BlockFormsOneLineTests
{
    private const string Head = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n";
    private const string Clip = "midi-clip m at 1 for 1 { notes 1:0:1:60:100 }\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    [Fact]
    public void Notes_of_a_block_on_one_line_are_written_over_several_lines()
    {
        AmpleDocument doc = Parse(Head + Clip);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        EditResult form = BlockForms.To(doc, "m", "notes", BlockForms.Expanded);
        Assert.True(form.Ok, form.Error);
        string text = Edits.Apply(doc.Text, form.Edits);
        Assert.Contains("  notes {\n", text, StringComparison.Ordinal);
        Assert.StartsWith(Head + "midi-clip m at 1 for 1 {\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(text).Diagnostics, d => d.Severity == Severity.Error);
    }

    // the order the assistant uses: first the new notes, then the form
    [Fact]
    public void A_new_value_and_then_a_form_give_the_notes_in_that_form()
    {
        AmpleDocument doc = Parse(Head + Clip);
        EditResult set = Edits.SetParameter(doc, "m", "notes", "1:0:1:62:100");
        Assert.True(set.Ok, set.Error);
        string now = Edits.Apply(doc.Text, set.Edits);
        EditResult form = BlockForms.To(Parse(now), "m", "notes", BlockForms.Expanded);
        Assert.True(form.Ok, form.Error);
        string text = Edits.Apply(now, form.Edits);
        Assert.Contains("  notes {\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1:0:1:60:100", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(text).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Notes_that_are_on_one_line_already_leave_the_block_on_its_line()
    {
        AmpleDocument doc = Parse(Head + Clip);
        EditResult form = BlockForms.To(doc, "m", "notes", BlockForms.Compact);
        Assert.True(form.Ok, form.Error);
        Assert.Equal(Head + Clip, Edits.Apply(doc.Text, form.Edits));
    }
}
