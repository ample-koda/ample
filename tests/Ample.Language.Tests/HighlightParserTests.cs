using Ample.Language.Highlighting;

namespace Ample.Language.Tests;

/// <summary>
/// The colours against the parser: the text is made here in every spelling the parser takes, the parser says what each word is, and the lexer of the highlighters
/// must agree. Nothing is recorded, so an error in the lexer cannot become the expected answer.
/// </summary>
public sealed class HighlightParserTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";

    private static readonly string[] Blocks = ["a", "my-src", "a_1", "\"lead synth\"", "\"a -> b\"", "\"x.y\"", "\"say \\\"hi\\\"\""];
    private static readonly string[] Outputs = ["audio", "out-1", "\"out 1\"", "\"->\""];
    private static readonly string[] Arrows = ["->", " -> ", " ->", "-> ", "\t->\t"];
    private static readonly string[] Inputs = ["audio", "in-2", "disabled", "\"in 1\""];
    private static readonly string[] Ends = ["", " disabled", "  disabled   # off", " # b.c->d"];

    [Fact]
    public void A_connection_has_the_block_the_output_and_the_input_the_parser_reads()
    {
        foreach (string block in Blocks)
        {
            foreach (string output in Outputs)
            {
                foreach (string arrow in Arrows)
                {
                    foreach (string input in Inputs)
                    {
                        if (input == "disabled" && !arrow.EndsWith('>')) continue;   // "-> disabled" switches the line off, and then it has no input
                        foreach (string end in Ends)
                        {
                            string line = $"  from {block}.{output}{arrow}{input}{end}";
                            FromLine from = Assert.Single(Block($"{Head}synth s {{\n{line}\n}}\n", "AMP1107", line).Froms);
                            List<string> expected = ["keyword:from", Name("name", from.RawBlock), "punctuation:.", Name("property", from.RawOutput), "operator:->", Name("port", from.RawInput)];
                            if (from.Disabled) expected.Add("keyword:disabled");
                            Same(expected, line, 2);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void A_header_has_the_type_the_name_and_the_version_the_parser_reads()
    {
        foreach (string type in new[] { "synth", "midi-clip", "drums" })
        {
            foreach (string name in new[] { "s", "my-synth", "x-2", "\"lead 2\"", "\"a { b\"" })
            {
                foreach (string version in new[] { "", " stable@1.0", " live@1" })
                {
                    foreach (string rest in new[] { "", " at 1 for 4", " at 1 for 4, 9 for 2", " bake", " disabled" })
                    {
                        foreach (string brace in new[] { " {", "{" })
                        {
                            string line = $"{type} {name}{version}{rest}{brace}";
                            BlockNode block = Block($"{Head}{line}\n}}\n", "AMP1102", line);
                            List<string> expected = [$"blockType:{block.Type}", Name("name", block.RawName)];
                            if (version.Length > 0) expected.Add($"version:{version.Trim()}");
                            Assert.Equal((type, name.Trim('"')), (block.Type, block.Name));
                            Same(expected, line, 0, expected.Count);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void Each_parameter_the_parser_reads_starts_with_a_parameter()
    {
        string[] values = ["1", "-3 dB", "50%", "word", "\"te; xt\"", "auto(1:2, 5:3)", "auto (1:2)", "lfo.level", "600 + 30 * a.level", "[1, 2]", "x-1", "C4 D#4"];
        string[] names = ["gain", "cutoff", "my-value", "auto", "from-x", "max", "if", "let-go"];
        foreach (string name in names)
        {
            foreach (string value in values)
            {
                string[] written =
                [
                    $"  {name} {value}", $"  {name}\t{value}  # {name} 2", $"  {name} {value}; other 2", $"  first 1; {name}  {value} ; other 2",
                    $"  first 1:1;{name}=3; other {value}",
                ];
                foreach (string line in written)
                {
                    BlockNode block = Block($"{Head}synth s {{\n{line}\n}}\n", "AMP1108", line);
                    Assert.NotEmpty(block.Parameters);
                    // a statement starts at the start of the line and after a ; with a space behind it: the pieces there
                    List<string> starts = [];
                    List<HighlightPiece> pieces = [];
                    AmpleHighlighter.TokenizeLine(line, AmpleHighlighter.TokenizeLine("synth s {", default, pieces), pieces);
                    bool start = true;
                    foreach (HighlightPiece piece in pieces)
                    {
                        bool stop = piece.Kind == HighlightKind.Punctuation && line[piece.Start] == ';' && line[piece.Start + 1] == ' ';
                        if (start) starts.Add($"{HighlightTable.Look(piece.Kind).Id}:{line.Substring(piece.Start, piece.Length)}");
                        start = stop;
                    }

                    Assert.Equal(block.Parameters.Select(p => $"parameter:{p.Name}"), starts);
                }
            }
        }
    }

    [Theory]
    [InlineData("notes a.notes |> transpose(12)")]
    [InlineData("notes a.notes |> transpose(two(6)) |> swing(55%, 1/8)")]
    [InlineData("notes up(a.notes, two(6))")]
    [InlineData("notes up(up(a.notes, two(two(2))), 12) |> repeat(2)")]
    [InlineData("notes up(a.notes, -two(3))")]
    public void A_call_the_parser_takes_has_the_same_colours_with_and_without_a_space(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        const string Song = Head + "helper up(Notes n, Int by = 12) -> Notes { emit n |> transpose(by) }\nhelper two(Int n) -> Int { return n * 2 }\n"
            + "midi-clip a at 1 for 4 {\n  notes \"1:1:1:60:96\"\n}\nmidi-clip b at 1 for 4 {\n  ";
        List<string> tight = Pieces("  " + value, "midi-clip b {");
        int calls = value.Count(c => c == '(');
        Assert.Equal(calls, tight.Count(p => p.StartsWith("function:", StringComparison.Ordinal) || p.StartsWith("helper:", StringComparison.Ordinal)));
        foreach (string space in new[] { " ", "  ", "\t" })
        {
            string spaced = value.Replace("(", space + "(", StringComparison.Ordinal);
            AmpleDocument document = Parser.Parse(Song + spaced + "\n}\n", Corpus.Spec);
            Assert.DoesNotContain(document.Diagnostics, d => d.Severity == Severity.Error);
            Assert.Equal(tight, Pieces("  " + spaced, "midi-clip b {"));
        }
    }

    [Fact]
    public void A_curve_has_the_same_colours_with_and_without_a_space()
    {
        List<string> tight = Pieces("  gain auto(1:-3,5:-6)", "synth s {");
        Assert.Contains("function:auto", tight);
        foreach (string line in new[] { "  gain auto (1:-3,5:-6)", "  gain auto\t(1:-3,5:-6)" })
        {
            Assert.Equal("gain", Assert.Single(Block($"{Head}synth s {{\n{line}\n}}\n", "AMP1108", line).Parameters).Name);
            Assert.Equal(tight, Pieces(line, "synth s {"));
        }
    }

    [Fact]
    public void A_semicolon_inside_a_value_starts_no_parameter()
    {
        foreach (string line in new[] { "  first 1:1;3; other 2", "  first 96;x.y; other 2", "  first \"x\";3 ;other 2; last 1" })
        {
            BlockNode block = Block($"{Head}synth s {{\n{line}\n}}\n", "AMP1108", line);
            Assert.Equal(block.Parameters.Select(p => $"parameter:{p.Name}"), Pieces(line, "synth s {").Where(p => p.StartsWith("parameter:", StringComparison.Ordinal)));
        }
    }

    /// <summary>The last block of a song the parser reads without the given error.</summary>
    private static BlockNode Block(string song, string error, string line)
    {
        AmpleDocument document = Parser.Parse(song, Corpus.Spec);
        Assert.False(document.Diagnostics.Any(d => d.Code == error), $"the parser refuses {line}");
        return document.Blocks[^1];
    }

    private static string Name(string kind, string raw) => $"{(raw.StartsWith('"') ? "text" : kind)}:{raw}";

    /// <summary>The pieces of a line below the header of its block, without comments.</summary>
    private static List<string> Pieces(string line, string? above)
    {
        List<HighlightPiece> pieces = [];
        HighlightState state = above is null ? default : AmpleHighlighter.TokenizeLine(above, default, pieces);
        AmpleHighlighter.TokenizeLine(line, state, pieces);
        return [.. pieces.Where(p => p.Kind != HighlightKind.Comment).Select(p => $"{HighlightTable.Look(p.Kind).Id}:{line.Substring(p.Start, p.Length)}")];
    }

    private static void Same(List<string> expected, string line, int indent, int? take = null)
    {
        List<string> pieces = Pieces(line, indent > 0 ? "synth s {" : null);
        Assert.True(expected.SequenceEqual(take is { } count ? pieces.Take(count) : pieces), $"{line}\n  parser {string.Join(' ', expected)}\n  lexer  {string.Join(' ', pieces)}");
    }
}
