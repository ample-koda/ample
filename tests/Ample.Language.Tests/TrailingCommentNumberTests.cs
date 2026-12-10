namespace Ample.Language.Tests;

/// <summary>
/// A comment at the end of the line of a number parameter (<c>gain 5 dB   # loud</c>) is no text after the number: AMP2114 and AMP2115 do not fire,
/// the unit rule (AMP2113) and the range check (AMP2021) still read the number, the fix and the migration keep the comment, and the check directives at
/// the end of the line still switch the warning off. A <c>#</c> right after a letter or a digit, or inside a quoted text, is no comment (02-lexical).
/// The checks of choice words (AMP2104), one setting per line (AMP2110) and level lists (AMP2098) read the value before the comment too.
/// </summary>
public sealed class TrailingCommentNumberTests
{
    private static string Song(int version, string body, string settings = "") =>
        $"composition \"t\" {{ ample {version}  {settings}tempo 120  master-seed 1 }}\nlint {{ L001 off L002 off }}\n\n{body}";

    private static IReadOnlyList<Diagnostic> Check(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Corpus.Spec).Diagnostics;
    }

    private static string[] Codes(IReadOnlyList<Diagnostic> all) =>
        [.. all.Where(d => d.Code is "AMP2113" or "AMP2114" or "AMP2115" or "AMP2099" or "AMP2021").Select(d => d.Code).Order(StringComparer.Ordinal)];

    // block, line in the block, the codes it gives in ample 2 (sorted, joined with a space; empty for none)
    [Theory]
    [InlineData("volume", "gain 5 dB   # the same as the groove of this kit", "")]
    [InlineData("volume", "gain 5 dB # c", "")]
    [InlineData("volume", "gain 5 dB\t# tab before", "")]
    [InlineData("volume", "gain 5 dB\t\t#c", "")]
    [InlineData("volume", "gain 5 # a bare number", "")]
    [InlineData("pan", "pan 20 # left", "")]
    [InlineData("pan", "pan -12.5   #", "")]
    [InlineData("compressor", "threshold -20 dB  # c", "")]
    [InlineData("compressor", "ratio 4 # 4:1", "")]
    [InlineData("chorus", "depth 20 # c", "")]
    [InlineData("volume", "gain 5 dB  # a comment; with a semicolon", "")]
    [InlineData("volume", "gain 5 dB  # \"quoted\" in the comment", "")]
    // a # right after a letter or a digit is no comment: text after the number
    [InlineData("volume", "gain 5 dB#x", "AMP2114")]
    [InlineData("pan", "pan 20#x", "AMP2114")]
    // the rules still read the number before the comment
    [InlineData("volume", "gain 54 dB  # loud", "AMP2021")]
    [InlineData("chorus", "depth 60 # deep", "AMP2021")]
    [InlineData("pan", "pan 60 % # wide", "AMP2021 AMP2113")]
    [InlineData("pan", "pan 20 30 # two numbers", "AMP2114")]
    [InlineData("compressor", "threshold -20 dB extra  # c", "AMP2114")]
    public void A_comment_at_the_end_of_a_number_line_is_no_text_after_the_number(string type, string line, string codes)
    {
        IReadOnlyList<Diagnostic> all = Check(Song(2, $"{type} b {{\n  {line}\n}}\n"));
        Assert.Equal(codes, string.Join(' ', Codes(all)));
    }

    // the same root: a choice word (AMP2104), one setting per line (AMP2110) and a list of levels (AMP2098) read the value before the comment
    [Theory]
    [InlineData("synth", "wave saw # bright", "")]
    [InlineData("synth", "wave saw\t# c", "")]
    [InlineData("synth", "wave squre # c", "AMP2104")]
    [InlineData("delay", "time 250 # mix 40", "")]
    [InlineData("delay", "time 250 mix 40 # c", "AMP2110")]
    [InlineData("mixer", "gains -6 -3 # c", "")]
    [InlineData("mixer", "gains -6 x # c", "AMP2098")]
    public void Other_checks_read_the_value_before_the_comment(string type, string line, string code)
    {
        IReadOnlyList<Diagnostic> all = Check(Song(2, $"{type} b {{\n  {line}\n}}\n"));
        string[] found = [.. all.Where(d => d.Code is "AMP2104" or "AMP2110" or "AMP2098" or "AMP2114").Select(d => d.Code)];
        Assert.Equal(code, string.Join(' ', found));
    }

    // AMP2116 (a number that can take more than one unit): the warning and its fix read the number before the comment, and the fix keeps the comment
    [Theory]
    [InlineData("fade f at 1 for 8 {\n  start 5   # c\n  length 12s\n}\n", "  start 5 bars   # c\n")]
    [InlineData("delay d {\n  echo {\n    left 375  # c\n    right 375 ms\n  }\n}\n", "    left 375 ms  # c\n")]
    public void A_number_without_its_unit_and_a_comment_gets_AMP2116_and_a_fix_that_keeps_the_comment(string body, string want)
    {
        string text = Song(2, body);
        IReadOnlyList<Diagnostic> all = Check(text);
        Assert.DoesNotContain(all, d => d.Code is "AMP2114" or "AMP2113");
        Diagnostic d = Assert.Single(all, x => x.Code == "AMP2116");
        Assert.DoesNotContain("#", d.Message, StringComparison.Ordinal);
        string[] lines = text.Split('\n');
        string line = lines[d.Fix!.Line - 1];
        lines[d.Fix.Line - 1] = line[..(d.Fix.Col - 1)] + d.Fix.Text + line[(d.Fix.EndCol - 1)..];
        Assert.Contains(want, string.Join('\n', lines), StringComparison.Ordinal);
    }

    [Fact]
    public void Ample_1_gives_no_warning_for_a_comment_either()
    {
        IReadOnlyList<Diagnostic> all = Check(Song(1, "volume v {\n  gain 5 dB   # c\n}\n\npan p {\n  pan 20 # c\n}\n"));
        Assert.DoesNotContain(all, d => d.Code is "AMP2114" or "AMP2115");
    }

    // a # inside a quoted value is text, not a comment: ample 2 takes the quotes off the value, ample 1 keeps them
    [Theory]
    [InlineData(2, "AMP2114")]
    [InlineData(1, "AMP2115")]
    public void A_hash_inside_a_quoted_value_is_text(int version, string code)
    {
        IReadOnlyList<Diagnostic> all = Check(Song(version, "pan p {\n  pan \"20 # x\"\n}\n"));
        Assert.Contains(all, d => d.Code == code);
    }

    [Fact]
    public void An_option_of_a_section_with_a_comment_is_no_text_after_the_number()
    {
        string body = "drum-voice d at 1 for 1 {\n  pattern \"kick:x...\"\n  voice kick {\n    preset 808-kick\n    tone 40 %  # bright\n  }\n}\n";
        IReadOnlyList<Diagnostic> all = Check(Song(2, body));
        Assert.DoesNotContain(all, d => d.Code is "AMP2114" or "AMP2113");
    }

    // the range check reads the number, so the directive at the end of the same line has a warning to switch off (no AMP1013)
    [Theory]
    [InlineData("gain 54 dB  #ample-check: disable-line AMP2021")]
    [InlineData("gain 54 dB  # ample-check: disable-line AMP2021")]
    [InlineData("gain 54 dB\t# ample-ignore AMP2021")]
    public void A_directive_at_the_end_of_a_number_line_still_works(string line)
    {
        IReadOnlyList<Diagnostic> all = Check(Song(2, $"volume v {{\n  {line}\n}}\n"));
        Assert.DoesNotContain(all, d => d.Code is "AMP2021" or "AMP2114" or "AMP1013");
    }

    // found by RobustnessTests on main: under strict a directive whose only code is refused (AMP1012) threw while it looked for a code to name in AMP1014
    [Fact]
    public void Under_strict_a_directive_with_only_a_refused_code_does_not_throw()
    {
        IReadOnlyList<Diagnostic> all = Check(Song(2, "volume v {\n  gain 5 dB  #ample-check: disable-line AMP9999\n}\n", "strict on  "));
        Assert.Contains(all, d => d.Code == "AMP1012");
        Assert.DoesNotContain(all, d => d.Code is "AMP1014" or "AMP2114");
    }

    [Fact]
    public void A_directive_is_still_needed_for_the_range_warning()
    {
        IReadOnlyList<Diagnostic> all = Check(Song(2, "volume v {\n  gain 54 dB  # loud\n}\n"));
        Assert.Single(all, d => d.Code == "AMP2021");
    }

    // ample 2: ; ends a statement; a comment after the second statement belongs to it
    [Fact]
    public void Statements_with_a_semicolon_and_a_comment()
    {
        IReadOnlyList<Diagnostic> all = Check(Song(2, "compressor k {\n  threshold -20 dB; ratio 4   # c\n}\n"));
        Assert.DoesNotContain(all, d => d.Code is "AMP2114" or "AMP2113" or "AMP2110");
    }

    [Fact]
    public void The_fix_keeps_the_comment()
    {
        string text = Song(2, "pan p {\n  pan 60 %  # wide\n}\n");
        Diagnostic d = Assert.Single(Check(text), x => x.Code == "AMP2113");
        string[] lines = text.Split('\n');
        string line = lines[d.Fix!.Line - 1];
        lines[d.Fix.Line - 1] = line[..(d.Fix.Col - 1)] + d.Fix.Text + line[(d.Fix.EndCol - 1)..];
        Assert.Contains("  pan 32  # wide\n", string.Join('\n', lines), StringComparison.Ordinal);
    }

    [Fact]
    public void The_migration_keeps_the_number_and_the_comment()
    {
        string body = "volume v {\n  gain 5 dB   # c\n}\n\npan p {\n  pan 60 %  # wide\n}\n";
        string migrated;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) migrated = AmpleMigration.Plan(Song(1, body), Corpus.Spec).Text;
        Assert.Contains("  gain 5 dB   # c\n", migrated, StringComparison.Ordinal);
        Assert.Contains("  pan 32  # wide\n", migrated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("5 dB   # c", "5 dB")]
    [InlineData("5 dB\t#c", "5 dB")]
    [InlineData("5 dB#x", "5 dB#x")]
    [InlineData("C#4", "C#4")]
    [InlineData("\"a # b\"  # c", "\"a # b\"")]
    [InlineData("#", "")]
    [InlineData("5", "5")]
    public void The_comment_rule(string text, string want)
    {
        Assert.Equal(want, Comments.WithoutTrailing(text));
    }
}
