using Ample.Language;
namespace Ample.Serendipity.Tests;

public sealed class PipelineHighlightTests
{
    private static List<(string Text, AmpleTokenKind Kind)> Classify(string line)
    {
        List<AmpleToken> tokens = [];
        AmpleSyntax.TokenizeLine(line, false, tokens);
        return tokens.Where(t => t.Kind != AmpleTokenKind.Word).Select(t => (line.Substring(t.Start, t.Length), t.Kind)).ToList();
    }

    [Fact]
    public void A_pipeline_line_colours_calls_operators_members_ranges_and_arguments()
    {
        const string line = "  |> concat(light(m_theme.notes, 1, 0) |> replace(bars(4..5), m_rise.notes))";
        Assert.Equal(
            [
                ("|>", AmpleTokenKind.Operator),
                ("concat", AmpleTokenKind.Function),
                ("light", AmpleTokenKind.UserFunction),
                ("m_theme", AmpleTokenKind.Variable),
                ("notes", AmpleTokenKind.Property),
                ("1", AmpleTokenKind.Number),
                ("0", AmpleTokenKind.Number),
                ("|>", AmpleTokenKind.Operator),
                ("replace", AmpleTokenKind.Function),
                ("bars", AmpleTokenKind.Function),
                ("4", AmpleTokenKind.Number),
                ("..", AmpleTokenKind.Operator),
                ("5", AmpleTokenKind.Number),
                ("m_rise", AmpleTokenKind.Variable),
                ("notes", AmpleTokenKind.Property),
            ],
            Classify(line));
    }

    [Fact]
    public void Named_arguments_and_units_and_constructors_are_coloured()
    {
        Assert.Equal(
            [
                ("|>", AmpleTokenKind.Operator),
                ("merge", AmpleTokenKind.Function),
                ("Note", AmpleTokenKind.Function),
                ("at", AmpleTokenKind.Parameter),
                ("0beat", AmpleTokenKind.Number),
                ("len", AmpleTokenKind.Parameter),
                ("4beats", AmpleTokenKind.Number),
                ("pitch", AmpleTokenKind.Parameter),
                ("77", AmpleTokenKind.Number),
                ("vel", AmpleTokenKind.Parameter),
                ("112", AmpleTokenKind.Number),
                ("|>", AmpleTokenKind.Operator),
                ("atBar", AmpleTokenKind.UserFunction),
                ("31", AmpleTokenKind.Number),
            ],
            Classify("  |> merge(Note(at=0beat, len=4beats, pitch=77, vel=112) |> atBar(31))"));
        Assert.Equal(
            [("transpose", AmpleTokenKind.Function), ("12", AmpleTokenKind.Number)],
            Classify("  |> transpose(12)").Skip(1).ToList());
        Assert.Contains(("0.25beat", AmpleTokenKind.Number), Classify("  |> shift(0.25beat)"));
        Assert.Contains(("..=", AmpleTokenKind.Operator), Classify("  |> bars(1..=4)"));
    }

    [Fact]
    public void A_line_without_a_call_or_pipe_keeps_its_old_colours()
    {
        Assert.Equal([("tempo", AmpleTokenKind.Keyword), ("120", AmpleTokenKind.Number)], Classify("tempo 120"));
        Assert.DoesNotContain(Classify("  from a.b"), t => t.Kind is AmpleTokenKind.Property);
    }

    [Fact]
    public void Every_function_of_the_note_catalogue_is_classified_as_a_function()
    {
        List<string> missed = [];
        IEnumerable<string> builtins = NoteCatalog.Builtins.Values.Where(b => b.Kind is "function" or "method").Select(b => b.Id);
        foreach (string name in NoteCatalog.Signatures.Keys.Concat(NoteCatalog.CurveFunctions).Concat(NoteCatalog.FadeFunctions).Concat(builtins))
        {
            List<(string Text, AmpleTokenKind Kind)> tokens = Classify("  |> " + name + "(1)");
            if (!tokens.Contains((name, AmpleTokenKind.Function))) missed.Add(name);
        }

        Assert.Empty(missed);
    }

    [Fact]
    public void A_call_that_goes_over_several_lines_colours_its_continuation_lines()
    {
        var document = new ICSharpCode.AvalonEdit.Document.TextDocument("  notes merge(\n    light(x.notes, 1)\n    , Note(at=0beat)\n  )\nnext 1\n    foo(1");
        var states = new CodeEditor.CommentStates();
        states.Recompute(document);
        Assert.Equal([0, 1, 1, 1, 0, 0], Enumerable.Range(1, 6).Select(states.StartDepth));
        List<AmpleToken> tokens = [];
        string line2 = "    light(x.notes, 1)";
        AmpleSyntax.TokenizeLine(line2, false, tokens, 1, out int end);
        Assert.Equal(1, end);
        Assert.Contains(tokens, t => t.Kind == AmpleTokenKind.UserFunction && line2.Substring(t.Start, t.Length) == "light");
        Assert.Contains(tokens, t => t.Kind == AmpleTokenKind.Property);
        AmpleSyntax.TokenizeLine("    pitch=3", false, tokens, 1, out _);
        Assert.Contains(tokens, t => t.Kind == AmpleTokenKind.Parameter);
    }

    [Fact]
    public void A_curve_call_is_a_function_and_not_a_helper() =>
        Assert.Contains(("auto", AmpleTokenKind.Function), Classify("  vowel auto(1:100, 3:30)"));

    [Fact]
    public void An_unclosed_parenthesis_ends_at_a_line_at_column_0()
    {
        var document = new ICSharpCode.AvalonEdit.Document.TextDocument("  notes foo(\nblock b {\n  from a.b -> c\n}");
        var states = new CodeEditor.CommentStates();
        states.Recompute(document);
        Assert.Equal(1, states.StartDepth(2));
        Assert.Equal(0, states.StartDepth(3));
        List<AmpleToken> tokens = [];
        AmpleSyntax.TokenizeLine("block b {", false, tokens, 1, out int end);
        Assert.Equal(0, end);
        AmpleSyntax.TokenizeLine("  from a.b -> c", false, tokens, states.StartDepth(3), out _);
        Assert.DoesNotContain(tokens, t => t.Kind is AmpleTokenKind.Variable or AmpleTokenKind.Property);
    }

    [Fact]
    public void A_parenthesis_or_pipe_in_a_comment_or_string_does_not_make_the_line_an_expression()
    {
        Assert.DoesNotContain(Classify("  from a.audio -> b  # (old)"), t => t.Kind is AmpleTokenKind.Variable or AmpleTokenKind.Property);
        Assert.DoesNotContain(Classify("  from a.audio -> b  // |> x"), t => t.Kind is AmpleTokenKind.Variable or AmpleTokenKind.Property);
        Assert.DoesNotContain(Classify("  label \"Song (live)\" a.b"), t => t.Kind is AmpleTokenKind.Variable or AmpleTokenKind.Property);
    }

    [Fact]
    public void A_member_after_a_call_statements_and_continuation_names_are_classified()
    {
        Assert.Contains(("notes", AmpleTokenKind.Property), Classify("  x().notes"));
        Assert.Contains(("if", AmpleTokenKind.Keyword), Classify("  if (x) {"));
        List<AmpleToken> tokens = [];
        AmpleSyntax.TokenizeLine("    steps)", false, tokens, 1, out _);
        Assert.Equal(AmpleTokenKind.Variable, tokens[0].Kind);
    }

    [Fact]
    public void Names_before_the_first_call_or_pipe_are_split_at_the_dot()
    {
        Assert.Equal(
            [
                ("notes", AmpleTokenKind.Parameter),
                ("motif", AmpleTokenKind.Variable),
                ("notes", AmpleTokenKind.Property),
                ("|>", AmpleTokenKind.Operator),
                ("transpose", AmpleTokenKind.Function),
                ("2", AmpleTokenKind.Number),
            ],
            Classify("  notes motif.notes |> transpose(2)"));
        Assert.Contains(("transpose", AmpleTokenKind.Function), Classify("  notes motif.transpose(2)"));
    }
}
