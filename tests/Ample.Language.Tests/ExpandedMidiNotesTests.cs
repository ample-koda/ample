namespace Ample.Language.Tests;

public sealed class ExpandedMidiNotesTests
{
    [Fact]
    public void Expanded_notes_keep_exact_ticks_and_attached_comments_in_source()
    {
        const string compact = "18:22:72:121:96:5:0:60:2 18:94:26:72:121:5:0:60:2";
        Assert.True(ExpandedMidiNotes.TryExpand(compact, 480, out string expanded));
        expanded = expanded.Replace("  note {", "  # first note\n  note {", StringComparison.Ordinal);
        Assert.True(ExpandedMidiNotes.TryCompact(expanded, 480, out string rebuilt));
        Assert.Equal(compact, rebuilt);
        string source = "composition \"midi\" { ample 1  tempo 100 master-seed 1 }\nmidi-clip track {\n  ppq 480\n  " + expanded.Replace("\n", "\n  ", StringComparison.Ordinal) + "\n}\n";
        AmpleDocument doc = Parser.Parse(source, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(compact, Assert.Single(doc.Blocks).Parameters.Single(p => p.Name == "notes").Value);
        Assert.Contains("# first note", Formatter.Format(source, Corpus.Spec), StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_expanded_notes_report_the_structured_notes_error_and_later_blocks_survive()
    {
        const string source = "composition \"midi\" { ample 1  tempo 100 master-seed 1 }\nmidi-clip track {\n  notes {\n    note {\n      bar 1\n      pitch 60\n    }\n  }\n}\nmixer mix {\n}\n";
        AmpleDocument doc = Parser.Parse(source, Corpus.Spec);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP2012");
        Assert.Contains(doc.Blocks, b => b.Name == "mix");
    }

    [Fact]
    public void Graph_parameter_edit_refuses_to_collapse_an_expanded_notes_body()
    {
        const string source = "composition \"midi\" { ample 1  tempo 100 master-seed 1 }\nmidi-clip track {\n  notes {\n    # attached\n    note {\n      bar 1\n      start 0\n      length 120\n      pitch 60\n      velocity 90\n    }\n  }\n}\n";
        AmpleDocument doc = Parser.Parse(source, Corpus.Spec);
        Assert.False(Edits.SetParameter(doc, "track", "notes", "1:0:120:60:90").Ok);
    }

    private const string Head = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n";
    private const string NoteLine = "    note C#4 at 1:480 len 240 vel 100\n";
    private const string NestedNote = "    note {\n      bar 1\n      start 480\n      length 240\n      pitch 61\n      velocity 100\n    }\n";

    // the notes as events: bar, start and length in ticks, pitch, velocity
    private static (int, long, long, int, int)[] Events(AmpleDocument doc)
    {
        BlockNode clip = Assert.Single(doc.Blocks);
        int ppq = int.Parse(clip.Parameters.Single(p => p.Name == "ppq").Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(StructuredMidiNotes.TryParse(clip.Parameters.Single(p => p.Name == "notes").Value, ppq, out IReadOnlyList<StructuredMidiNote> notes));
        return [.. notes.Select(n => (n.Bar, n.BeatTicks, n.LengthTicks, n.Pitch, n.Velocity))];
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void An_expanded_notes_body_reads_the_ppq_of_the_clip_wherever_the_ppq_line_is(bool ppqAbove, bool nested)
    {
        string body = "  notes {\n" + (nested ? NestedNote : NoteLine) + "  }\n";
        string Clip(string notes) => Head + "midi-clip lead {\n" + (ppqAbove ? "  ppq 960\n" + notes : notes + "  ppq 960\n") + "}\n";
        AmpleDocument compact = Parser.Parse(Clip("  notes 1:480:240:61:100\n"), Corpus.Spec);
        AmpleDocument expanded = Parser.Parse(Clip(body), Corpus.Spec);
        Assert.DoesNotContain(compact.Diagnostics, d => d.Severity == Severity.Error);
        Assert.DoesNotContain(expanded.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("1:480:240:61:100", Assert.Single(expanded.Blocks).Parameters.Single(p => p.Name == "notes").Value);
        Assert.Equal([(1, 480L, 240L, 61, 100)], Events(expanded));
        Assert.Equal(Events(compact), Events(expanded));
    }

    [Fact]
    public void The_expand_action_above_a_ppq_line_gives_a_clip_with_the_same_notes()
    {
        string song = Head + "midi-clip lead {\n  notes 1:480:240:61:100\n  ppq 960\n}\n";
        LineAction expand = Assert.Single(LineActions.At(song, 3), a => a.Id == "notes.expand");
        string expanded = LineActions.Apply(song, expand);
        AmpleDocument doc = Parser.Parse(expanded, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(Events(Parser.Parse(song, Corpus.Spec)), Events(doc));
        LineAction collapse = Assert.Single(LineActions.At(expanded, 3), a => a.Id == "notes.collapse");
        Assert.Equal(song, LineActions.Apply(expanded, collapse));
    }
}
