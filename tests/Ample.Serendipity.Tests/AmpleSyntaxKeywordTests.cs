using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The words of the code language (spec/tokens.json codeKeywords) are coloured as keywords where they are keywords, and nowhere else.</summary>
public sealed class AmpleSyntaxKeywordTests
{
    private static readonly string[] HeaderWords = ["component", "version", "current"];
    private static readonly string[] PropertyWords = ["private", "dynamic", "property"];

    private static readonly string[] HelperDocument =
    [
        "helper f(Int n) -> Notes {",
        "  var x = 0",
        "  while x < n max 10 stop {",
        "    x = x + 1",
        "  }",
        "  for i in 0..4 {",
        "    emit Note(60)",
        "  }",
        "  repeat 2 {",
        "    log(x)",
        "    debug(x)",
        "    trace(x)",
        "  }",
        "  try {",
        "    require(n > 0)",
        "    assert x is Int",
        "  } catch (Error e) {",
        "    fail(\"no\")",
        "  } finally {",
        "    warn(x)",
        "  }",
        "  if (n > 1) { throw e } else { return x as Notes }",
        "}",
    ];

    private static readonly string[] DeclarationLines =
    [
        "let x = 5",
        "type Mode = A | B",
        "type Pair = A or B",
        "dynamic helper g() {",
        "import \"lib.amplec\" as lib",
        "reexport \"more.amplec\"",
        "error Broken extends Error {",
        "let n = bake seed as 3 override",
        "let b = x is Int",
        "let e = editable { }",
    ];

    private static readonly string[] ComponentLines =
    [
        "component alex.up@1.0 version 2 current {",
        "  id \"abc\"",
        "  version 3",
        "  current",
        "  requires koda.fx",
        "  input in: Notes",
        "  output out: Notes",
        "    optional true",
        "    fallback silence",
        "  private dynamic property depth: Int = 3",
        "  property mix: Percent = 50%",
        "  process {",
        "    emit input |> transpose(2)",
        "  }",
        "  ui {",
        "  deprecated {",
        "  migrate 1 -> 2 {",
        "  seal {",
        "embedded module",
        "module koda.x version 1",
    ];

    /// <summary>The lines one after the other, with the open parentheses and braces handed on like the editor does; the tokens of each line without the plain words.</summary>
    private static List<List<(string Text, AmpleTokenKind Kind)>> Lines(params string[] lines)
    {
        List<List<(string, AmpleTokenKind)>> result = [];
        List<AmpleToken> tokens = [];
        int depth = 0;
        bool inComment = false;
        foreach (string line in lines)
        {
            inComment = AmpleSyntax.TokenizeLine(line, inComment, tokens, depth, out depth);
            result.Add(tokens.Where(t => t.Kind != AmpleTokenKind.Word).Select(t => (line.Substring(t.Start, t.Length), t.Kind)).ToList());
        }

        return result;
    }

    private static List<(string Text, AmpleTokenKind Kind)> One(string line) => Lines(line)[0];

    private static bool IsKeyword(List<(string Text, AmpleTokenKind Kind)> line, string word) => line.Contains((word, AmpleTokenKind.Keyword));

    [Fact]
    public void A_constant_a_type_and_a_component_at_the_top_level_are_keywords_and_no_block_type()
    {
        Assert.Equal([("let", AmpleTokenKind.Keyword), ("5", AmpleTokenKind.Number)], One("let x = 5"));
        Assert.Equal([("type", AmpleTokenKind.Keyword)], One("type Mode = A | B"));
        List<(string Text, AmpleTokenKind Kind)> header = One("component alex.up@1.0 version 2 current {");
        Assert.DoesNotContain(header, t => t.Kind == AmpleTokenKind.BlockType);
        Assert.All(HeaderWords, w => Assert.True(IsKeyword(header, w), w));
        Assert.True(IsKeyword(One("helper f() {"), "helper"));
        Assert.True(IsKeyword(One("dynamic helper g() {"), "dynamic"));
        Assert.True(IsKeyword(One("import \"lib.amplec\" as lib"), "import"));
        Assert.True(IsKeyword(One("import \"lib.amplec\" as lib"), "as"));
        Assert.True(IsKeyword(One("reexport \"more.amplec\""), "reexport"));
        Assert.True(IsKeyword(One("error Broken extends Error {"), "error"));
        Assert.True(IsKeyword(One("error Broken extends Error {"), "extends"));
    }

    [Fact]
    public void Every_statement_and_control_word_is_a_keyword_in_the_body_of_a_helper()
    {
        List<List<(string Text, AmpleTokenKind Kind)>> lines = Lines(HelperDocument);
        string[] expected =
        [
            "helper", "var", "while", "max", "stop", "for", "in", "emit", "repeat", "log", "debug", "trace", "try", "require", "assert", "is",
            "catch", "fail", "finally", "warn", "if", "throw", "else", "return", "as",
        ];
        HashSet<string> found = lines.SelectMany(l => l).Where(t => t.Kind == AmpleTokenKind.Keyword).Select(t => t.Text).ToHashSet();
        Assert.All(expected, w => Assert.Contains(w, found));
        Assert.Contains(("Note", AmpleTokenKind.Function), lines[6]);   // a call of the catalogue stays a function
    }

    [Fact]
    public void The_operator_words_are_keywords_in_an_expression()
    {
        Assert.True(IsKeyword(One("let n = bake seed as 3 override"), "bake"));
        Assert.True(IsKeyword(One("let n = bake seed as 3 override"), "as"));
        Assert.True(IsKeyword(One("let n = bake seed as 3 override"), "override"));
        Assert.True(IsKeyword(One("let b = x is Int"), "is"));
        Assert.True(IsKeyword(One("let e = editable { }"), "editable"));
        Assert.True(IsKeyword(One("type Pair = A or B"), "or"));
    }

    [Fact]
    public void The_words_of_a_component_are_keywords_in_its_declaration_only()
    {
        Assert.True(IsKeyword(One("  input in: Notes"), "input"));
        Assert.True(IsKeyword(One("  output out: Notes"), "output"));
        List<(string Text, AmpleTokenKind Kind)> property = One("  private dynamic property depth: Int = 3");
        Assert.All(PropertyWords, w => Assert.True(IsKeyword(property, w), w));
        Assert.True(IsKeyword(One("  process {"), "process"));
        Assert.True(IsKeyword(One("  migrate 1 -> 2 {"), "migrate"));
        // the same words as names in a song block or in code are plain
        Assert.DoesNotContain(One("  input 3"), t => t.Kind == AmpleTokenKind.Keyword);
        Assert.DoesNotContain(One("  version = 3"), t => t.Kind == AmpleTokenKind.Keyword);
        Assert.DoesNotContain(One("  property"), t => t.Kind == AmpleTokenKind.Keyword);
        Assert.DoesNotContain(Lines("  process {", "    emit input |> gain(3dB)", "  }")[1].Where(t => t.Text == "input"), t => t.Kind == AmpleTokenKind.Keyword);
    }

    [Fact]
    public void Normal_blocks_and_their_parameters_stay_as_they_were()
    {
        Assert.Equal([("reverb", AmpleTokenKind.BlockType), ("{", AmpleTokenKind.Brace)], One("reverb r {"));
        Assert.Contains(("mix", AmpleTokenKind.Parameter), One("  mix 50%"));
        // words of the code language as parameters of a block are parameters
        Assert.Contains(("type", AmpleTokenKind.Parameter), One("  type lowpass"));
        Assert.Contains(("max", AmpleTokenKind.Parameter), One("  max -3dB"));
        Assert.Contains(("stop", AmpleTokenKind.Parameter), One("  stop 4"));
        Assert.Contains(("repeat", AmpleTokenKind.Parameter), One("  repeat 2"));
        List<(string Text, AmpleTokenKind Kind)> connection = One("  from a.out -> in");
        Assert.Contains(("from", AmpleTokenKind.Keyword), connection);
        Assert.DoesNotContain(connection, t => t.Text == "in" && t.Kind == AmpleTokenKind.Keyword);
        Assert.True(IsKeyword(One("tempo 120"), "tempo"));
    }

    [Fact]
    public void Every_word_of_the_code_keyword_list_is_a_keyword_in_at_least_one_line()
    {
        HashSet<string> found = [];
        foreach (string[] document in new[] { HelperDocument, DeclarationLines, ComponentLines })
        {
            // a declaration line that opens a block ends where it starts: the lines are read one by one, the helper as a whole
            IEnumerable<List<(string Text, AmpleTokenKind Kind)>> lines = document == HelperDocument ? Lines(document) : document.Select(One);
            foreach (List<(string Text, AmpleTokenKind Kind)> line in lines) found.UnionWith(line.Where(t => t.Kind == AmpleTokenKind.Keyword).Select(t => t.Text));
        }

        // true and false are literals: the lexer of the editor has no colour of their own for them
        IEnumerable<string> words = CodeKeywords.Definition.Concat(CodeKeywords.Control).Concat(CodeKeywords.Statement).Concat(CodeKeywords.Component).Concat(CodeKeywords.Operator);
        Assert.All(words, w => Assert.Contains(w, found));
        Assert.Equal(["component", "control", "definition", "literal", "operator", "statement"], CodeKeywords.GroupNames.Order(StringComparer.Ordinal));
    }
}
