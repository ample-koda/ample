using Ample.Language.Highlighting;

namespace Ample.Language.Tests;

/// <summary>
/// The lexer of the highlighters (AMPLE Studio, Visual Studio, the language server): what each word is in its place, and that the word groups of
/// spec/highlighting.json hold every word the language has. spec-tests/highlighting compares whole songs with the web editor.
/// </summary>
public sealed class AmpleHighlighterTests
{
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
        "  output out: Notes { optional true }",
        "  input side: Notes { fallback silence }",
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

    /// <summary>The lines one after the other, with the state handed on as an editor does: the pieces of each line as "kind:text".</summary>
    private static List<List<string>> Lines(params string[] lines)
    {
        List<List<string>> result = [];
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        foreach (string line in lines)
        {
            state = AmpleHighlighter.TokenizeLine(line, state, pieces);
            result.Add(pieces.Select(p => $"{HighlightTable.Look(p.Kind).Id}:{line.Substring(p.Start, p.Length)}").ToList());
        }

        return result;
    }

    private static List<string> One(string line) => Lines(line)[0];

    /// <summary>A line inside a block.</summary>
    private static List<string> Inside(string line) => Lines("synth s {", line)[1];

    private static string[] Pieces(string expected) => expected.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    [Theory]
    [InlineData("helper f(", "@ # a comment", "punctuation:@ comment")]
    [InlineData("", "#[ # a comment ] let", "attributeMark:#[ comment")]
    [InlineData("settings {", "mode a#[#b} -> x", null)]
    public void A_number_sign_in_an_odd_place_is_a_comment_or_part_of_a_value(string before, string line, string? expected)
    {
        List<string> pieces = Lines(before, line)[1];
        if (expected is not null) Assert.Equal(expected.Split(' '), pieces.Select(p => p.StartsWith("comment:", StringComparison.Ordinal) ? "comment" : p));
    }

    [Fact]
    public void Half_typed_text_in_any_order_never_stops_the_lexer()
    {
        string[] fragments =
        [
            "/*", "*/", "//", "#", "#[", "]", "\"", "{", "}", "(", ")", ";", ",", ".", ":", "=", "->", "|>", "@", "%", "-", "+", " ", "  ", "é", "\t",
            "x", "C#4", "x...b...", "120", "0.5", "1/8d", "3beat", "-6 dB", "synth a", "midi-clip m", "drums d {", "kick:", "notes", "pattern", "grid",
            "composition \"x\"", "tempo", "settings {", "view {", "layout {", "lint {", "use", "component a.b@1.0", "module", "version", "property", "input",
            "migrate 1 -> 2 {", "rename", "helper f(", "let", "var y", "import", "type M", "for i in 0..4", "emit", "osc 1 {", "filter", "wave saw", "mod", "follow",
        ];
        Random random = new(7);
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        for (int line = 0; line < 40_000; line++)
        {
            if (line % 40 == 0) state = default;
            string text = string.Join(random.Next(2) == 0 ? " " : string.Empty, Enumerable.Range(0, random.Next(1, 9)).Select(_ => fragments[random.Next(fragments.Length)]));
            Exception? stop = Record.Exception(() => state = AmpleHighlighter.TokenizeLine(text, state, pieces));
            Assert.True(stop is null, $"line {line} \"{text}\": {stop}");
            int end = 0;
            foreach (HighlightPiece piece in pieces)
            {
                Assert.True(piece.Start >= end && piece.Length > 0 && piece.Start + piece.Length <= text.Length, $"line {line} \"{text}\": piece {piece}");
                end = piece.Start + piece.Length;
            }
        }
    }

    [Theory]
    [InlineData("# c*/")]
    [InlineData("a \" b*/")]
    [InlineData("}#[*/")]
    [InlineData("*/")]
    public void The_code_after_the_end_of_a_block_comment_is_read_whatever_the_comment_holds(string end)
    {
        const string Code = "composition \"x\" { tempo 120 }";
        List<string> pieces = Lines("/* open", $"{end} {Code}")[1];
        Assert.Equal([$"comment:{end}", .. One(Code)], pieces);
    }

    [Fact]
    public void Declarations_at_the_top_level_are_no_block_type()
    {
        Assert.Equal(Pieces("definition:let declaration:x operator:= number:5"), One("let x = 5"));
        Assert.Equal(Pieces("definition:type type:Mode operator:= constant:A operator:| constant:B"), One("type Mode = A | B"));
        Assert.Equal(
            Pieces("keyword:component blockType:alex.up punctuation:@ version:1.0 keyword:version version:2 keyword:current punctuation:{"),
            One("component alex.up@1.0 version 2 current {"));
        Assert.Contains("helperDeclaration:f", One("helper f() {"));
        Assert.Contains("definition:dynamic", One("dynamic helper g() {"));
        Assert.Equal(Pieces("definition:import text:\"lib.amplec\" operatorWord:as name:lib"), One("import \"lib.amplec\" as lib"));
        Assert.Contains("operatorWord:extends", One("error Broken extends Error {"));
    }

    [Fact]
    public void The_operator_words_are_keywords_in_an_expression()
    {
        Assert.Equal(
            Pieces("definition:let declaration:n operator:= operatorWord:bake name:seed operatorWord:as number:3 operatorWord:override"),
            One("let n = bake seed as 3 override"));
        Assert.Contains("operatorWord:is", One("let b = x is Int"));
        Assert.Contains("operatorWord:editable", One("let e = editable { }"));
        Assert.Contains("operatorWord:or", One("type Pair = A or B"));
    }

    [Fact]
    public void The_words_of_a_component_are_keywords_in_its_declaration_only()
    {
        List<List<string>> lines = Lines("component a.b version 1 {", "  input in: Notes", "  private dynamic property depth: Int = 3", "  process {",
            "    emit input |> gain(3dB)", "  }", "  migrate 1 -> 2 {");
        Assert.Contains("keyword:input", lines[1]);
        Assert.Contains("keyword:private", lines[2]);
        Assert.Contains("keyword:property", lines[2]);
        Assert.Contains("keyword:process", lines[3]);
        Assert.Contains("name:input", lines[4]);
        Assert.Contains("keyword:migrate", lines[6]);
        // the same words as parameters of a song block are parameters
        Assert.Equal(Pieces("parameter:input number:3"), Inside("  input 3"));
        Assert.Equal(["parameter:property"], Inside("  property"));
    }

    [Theory]
    [InlineData("  mix 50%", "parameter:mix number:50 unit:%")]
    [InlineData("  gain -3 dB   # louder", "parameter:gain number:-3 unit:dB")]
    [InlineData("  type lowpass", "parameter:type")]
    [InlineData("  max -3dB", "parameter:max number:-3 unit:dB")]
    [InlineData("  repeat 2; stop 4", "parameter:repeat number:2 punctuation:; parameter:stop number:4")]
    [InlineData("  from a.out -> in", "keyword:from name:a punctuation:. property:out operator:-> port:in")]
    [InlineData("  notes motif.notes |> transpose(2)",
        "parameter:notes name:motif punctuation:. property:notes operator:|> function:transpose punctuation:( number:2 punctuation:)")]
    public void A_line_of_a_block_is_coloured(string line, string expected)
    {
        ArgumentNullException.ThrowIfNull(line);
        Assert.Equal(Pieces(expected), Inside(line).Where(p => !p.StartsWith("comment:", StringComparison.Ordinal)).ToList());
    }

    [Fact]
    public void A_pipeline_line_colours_calls_operators_members_ranges_and_arguments()
    {
        List<string> line = Inside("  |> concat(light(m_theme.notes, 1, 0) |> replace(bars(4..5), Note(at=0beat, vel=112)))");
        string[] expected =
        [
            "operator:|>", "function:concat", "helper:light", "name:m_theme", "property:notes", "number:1", "number:0", "operator:|>", "function:replace",
            "function:bars", "number:4", "operator:..", "number:5", "function:Note", "parameter:at", "operator:=", "number:0", "unit:beat", "parameter:vel",
            "operator:=", "number:112",
        ];
        Assert.Equal(expected, line.Where(p => !p.StartsWith("punctuation:", StringComparison.Ordinal)).ToList());
    }

    [Fact]
    public void A_call_that_goes_over_several_lines_colours_its_continuation_lines()
    {
        List<List<string>> lines = Lines("midi-clip c {", "  notes merge(", "    light(x.notes, 1)", "    , pitch=3", "  )", "  gain 2", "}");
        Assert.Contains("helper:light", lines[2]);
        Assert.Contains("property:notes", lines[2]);
        Assert.Contains("operator:=", lines[3]);
        Assert.Equal(Pieces("parameter:gain number:2"), lines[5]);
    }

    [Fact]
    public void A_block_that_was_never_closed_ends_at_a_block_at_column_0()
    {
        List<List<string>> lines = Lines("midi-clip c {", "  notes foo(", "synth b {", "  from a.b -> c", "}");
        Assert.Equal(Pieces("blockType:synth name:b punctuation:{"), lines[2]);
        Assert.Equal(Pieces("keyword:from name:a punctuation:. property:b operator:-> port:c"), lines[3]);
    }

    [Fact]
    public void A_sharp_after_a_letter_is_a_note_and_a_comment_after_a_space()
    {
        Assert.Equal(Pieces("parameter:key constant:C# constant:minor"), Inside("  key C# minor"));
        Assert.Equal(Pieces("parameter:key comment:#minor"), Inside("  key C #minor"));
    }

    [Fact]
    public void A_block_comment_goes_on_over_the_lines()
    {
        List<List<string>> lines = Lines("/* one", "synth s {", "end */ synth s {");
        Assert.Equal(["comment:/* one"], lines[0]);
        Assert.Equal(["comment:synth s {"], lines[1]);
        Assert.Equal(["comment:end */", "blockType:synth", "name:s", "punctuation:{"], lines[2]);
    }

    /// <summary>The words of spec/tokens.json: each is coloured as a keyword in a line where it is one.</summary>
    [Fact]
    public void Every_word_of_the_code_keyword_list_is_a_keyword_in_at_least_one_line()
    {
        // the helper as a whole; the declarations one by one, and the lines of a component each inside one
        IEnumerable<List<string>> lines = Lines(HelperDocument).Concat(DeclarationLines.Select(One))
            .Concat(ComponentLines.Select(One)).Concat(ComponentLines.Select(line => Lines("component a.b version 1 {", line)[1]));
        HashSet<string> found = [];
        foreach (string[] piece in lines.SelectMany(l => l).Select(p => p.Split(':', 2)))
        {
            if (piece[0] is "keyword" or "definition" or "control" or "operatorWord") found.Add(piece[1]);
        }

        IEnumerable<string> words = HighlightTable.DefinitionWords.Concat(HighlightTable.ControlWords).Concat(HighlightTable.StatementWords)
            .Concat(HighlightTable.ComponentWords).Concat(HighlightTable.OperatorWords);
        Assert.Empty(words.Except(found));
        Assert.All(HighlightTable.LiteralWords, w => Assert.Contains("literal:" + w, One($"let x = {w}")));
    }

    /// <summary>
    /// Every block type with its other names, every parameter with its other names, and every section with its options, as the templates list them for all
    /// language versions: a word that a template gains is coloured, or this test names it.
    /// </summary>
    [Fact]
    public void Every_word_of_the_templates_has_its_colour()
    {
        List<string> missed = [];
        int count = 0;
        foreach (TemplateSpec template in Corpus.Spec.Templates.Values)
        {
            foreach (string type in template.Aliases.Prepend(template.Id)) Check($"blockType:{type}", type, One($"{type} x {{"));
            foreach (string name in template.ParameterSpecs.Values.SelectMany(p => (p.Aliases ?? []).Select(a => a.Name).Prepend(p.Name)))
                Check($"parameter:{name}", template.Id, Lines($"{template.Id} x {{", $"  {name} 1")[1]);
            foreach (SectionSpec section in template.Sections) CheckSection(template.Id, section);
        }

        Assert.True(count > 1500, $"only {count} words");
        Assert.Empty(missed);

        void Check(string expected, string where, List<string> line)
        {
            count++;
            if (!line.Contains(expected)) missed.Add($"{where}: {expected}");
        }

        void CheckSection(string type, SectionSpec section)
        {
            Check($"parameter:{section.Kind}", type, Lines($"{type} x {{", $"  {section.Kind} {{")[1]);
            foreach (SectionOption option in section.Options ?? [])
            {
                string where = $"{type}.{section.Kind}";
                Check($"parameter:{option.Name}", where, Lines($"{type} x {{", $"  {section.Kind} {{", $"    {option.Name} 1")[2]);
                // two options on one line: the second is known by its name
                Check($"parameter:{option.Name}", where, Lines($"{type} x {{", $"  {section.Kind} {{ {section.Options![0].Name} 1  {option.Name} 1 }}")[1]);
            }

            foreach (SectionSpec inner in section.Sections) CheckSection(type, inner);
        }
    }

    [Fact]
    public void Every_function_of_the_note_catalogue_is_a_function()
    {
        IEnumerable<string> builtins = NoteCatalog.Builtins.Values.Where(b => b.Kind is "function" or "method").Select(b => b.Id);
        IEnumerable<string> names = NoteCatalog.Signatures.Keys.Concat(NoteCatalog.CurveFunctions).Concat(NoteCatalog.FadeFunctions).Concat(builtins);
        List<string> missed = [.. names.Where(name => !Inside($"  |> {name}(1)").Contains("function:" + name))];
        Assert.Empty(missed);
    }

    /// <summary>Every unit of the templates and of the note catalogue, written against its number and after a space.</summary>
    [Fact]
    public void Every_unit_is_a_unit()
    {
        IEnumerable<SectionSpec> sections = Corpus.Spec.Templates.Values.SelectMany(t => t.Sections);
        HashSet<string?> units = [.. Corpus.Spec.Templates.Values.SelectMany(t => t.ParameterSpecs.Values).SelectMany(p => (p.Units ?? []).Append(p.Unit))];
        for (; sections.Any(); sections = [.. sections.SelectMany(s => s.Sections)]) units.UnionWith(sections.SelectMany(s => s.Options ?? []).Select(o => o.Unit));
        units.UnionWith(NoteCatalog.Builtins.Values.Where(b => b.Kind == "unit").Select(b => b.Id));
        // a word that says what a number counts (a bank), a rate (/s) or a phrase is not written after a number
        string[] written = [.. units.OfType<string>().Where(u => u is not ("" or "bank" or "/s") && !u.Contains(' ', StringComparison.Ordinal))];
        Assert.True(written.Length > 15, $"only {written.Length} units");
        foreach (string unit in written)
        {
            Assert.Equal(["parameter:size", "number:2", "unit:" + unit], Inside($"  size 2{unit}"));
            Assert.Equal(["parameter:size", "number:2", "unit:" + unit], Inside($"  size 2 {unit}"));
        }
    }

    /// <summary>An editor shows a line while it is typed: every start of every line gives pieces in order and inside the line.</summary>
    [Fact]
    public void A_line_that_is_half_typed_never_fails()
    {
        List<HighlightPiece> pieces = [];
        foreach (string line in HelperDocument.Concat(DeclarationLines).Concat(ComponentLines).Append("  notes x |> strum(12ms, ties=restrike) # \"a\" /* b */ {c}"))
        {
            for (int length = 0; length <= line.Length; length++)
            {
                string part = line[..length];
                AmpleHighlighter.TokenizeLine(part, default, pieces);
                int end = 0;
                foreach (HighlightPiece piece in pieces)
                {
                    Assert.True(piece.Start >= end && piece.Length > 0 && piece.Start + piece.Length <= part.Length, part);
                    end = piece.Start + piece.Length;
                }
            }
        }
    }
}
