using Xunit.Abstractions;

namespace Ample.Language.Tests;

/// <summary>
/// The callers that spread a text WITHOUT the block types (<c>SpreadText.Of(text)</c>), on a song with a line the parser does not guess at (AMP1100:
/// <c>speech example { text hello rate 2 }</c> can be one text or a text and a rate). What holds for each: the doubted line is never written out as a guess,
/// and a block beside it is still edited. One row per caller that this project reaches; the rows of the Studio are in its own tests.
/// </summary>
public sealed class SpreadWithoutTypesTests(ITestOutputHelper log)
{
    private const string Doubt = "speech example { text hello rate 2 }";
    private const string Song = "composition \"d\" { ample 4  tempo 92  master-seed 1 }\n\nsynth lead { wave saw }\n\n" + Doubt
        + "\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private static AmpleDocument Doc() => Parser.Parse(Song, Corpus.Spec);

    private void Kept(string caller, string? text)
    {
        log.WriteLine($"{caller}: {(text is null ? "no text" : text.Replace("\n", "\\n", StringComparison.Ordinal))}");
        if (text is null) return;   // test-pattern-ok: a caller that refuses wrote nothing, which keeps the line; the caller's own assert says that it refused
        Assert.Contains(Doubt, text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n  rate 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_song_is_refused_for_its_doubted_line_and_reads_the_block_beside_it()
    {
        AmpleDocument doc = Doc();
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1100");
        Assert.Contains(doc.Blocks, b => b.Name == "lead" && b.CloseLine == b.Line);
    }

    // Edits.OnLines (Edits.cs, the edit of a block on one line): the block beside the doubted line is edited, the doubted line stays as written
    [Fact]
    public void An_edit_of_the_block_beside_it_keeps_the_doubted_line()
    {
        AmpleDocument doc = Doc();
        EditResult made = Edits.SetParameter(doc, "lead", "wave", "square");
        Assert.True(made.Ok, made.Error);
        string text = Edits.Apply(doc.Text, made.Edits);
        Assert.Contains("wave square", text, StringComparison.Ordinal);
        Kept("Edits.OnLines", text);
    }

    // the same edit asked of the doubted block itself: refused or made, never a guess written out
    [Fact]
    public void An_edit_of_the_doubted_block_itself_writes_no_guess()
    {
        AmpleDocument doc = Doc();
        EditResult made = Edits.SetParameter(doc, "example", "rate", "3");
        log.WriteLine($"Edits.SetParameter on the doubted block: ok {made.Ok}, {made.Error}");
        if (!made.Ok) return;   // test-pattern-ok: refused is one of the two right answers, and the line above logs which
        string text = Edits.Apply(doc.Text, made.Edits);
        Assert.DoesNotContain("text hello rate 2\n", text.Replace(Doubt, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("\n  text hello\n", text, StringComparison.Ordinal);
    }

    // TemplateEdits.Values and Switches (TemplateEdits.cs OverLines): what a template offers of this song
    [Fact]
    public void The_values_and_switches_of_a_template_do_not_take_the_guess_for_a_value()
    {
        var values = TemplateEdits.Values(Song);
        log.WriteLine("TemplateEdits.Values: " + string.Join(", ", values.Select(v => $"{v.Block}.{v.Parameter}={v.Value}")));
        Assert.Contains(values, v => v.Block == "lead" && v.Parameter == "wave" && v.Value == "saw");
        Assert.DoesNotContain(values, v => v.Block == "example" && v.Parameter == "rate");
        Assert.DoesNotContain(values, v => v.Block == "example" && v.Parameter == "text" && v.Value == "hello");
        log.WriteLine("TemplateEdits.Switches: " + string.Join(", ", TemplateEdits.Switches(Song).Select(s => s.Block)));
    }

    // Queries.HoverAt and CompletionAt (Queries.cs InOneLine): inside the doubted line they answer or say nothing, and do not throw
    [Fact]
    public void A_hover_and_a_completion_inside_the_doubted_line_do_not_throw()
    {
        AmpleDocument doc = Doc();
        int line = Array.IndexOf(Song.Split('\n'), Doubt);
        Exception? thrown = Record.Exception(() =>
        {
            for (int col = 0; col <= Doubt.Length; col++)
            {
                _ = Queries.HoverAt(doc, Corpus.Spec, line + 1, col + 1);
                _ = Queries.CompletionAt(doc, Corpus.Spec, line + 1, col + 1);
            }
        });
        Assert.Null(thrown);
    }
}
