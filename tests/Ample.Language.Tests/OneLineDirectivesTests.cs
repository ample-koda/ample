namespace Ample.Language.Tests;

/// <summary>
/// The check directives, strict and the messages of the host in a song with a block on one line: decided on the lines as they are written, the same as in a
/// song without such a block (review of 2026-12-30, round 10).
/// </summary>
public class OneLineDirectivesTests
{
    private const string Head = "composition \"g\" { ample 4  tempo 100  master-seed 1 }\n";
    private const string Loud = "volume v { gain 54 dB }", Other = "volume w { gain 1 dB }\n";

    private static ParseOptions Host(params Diagnostic[] extra) => new() { ExtraDiagnostics = extra };

    private static Diagnostic Warning(int line) => new("AMP2021", Severity.Warning, line, 1, 2, "of the host", string.Empty, null, null);

    private static List<string> Seen(string song, ParseOptions? options = null) =>
        [.. Parser.Parse(song, Corpus.Spec, options).Diagnostics.Where(d => d.Code is "AMP2021" or "AMP1010" or "AMP1011" or "AMP1012" or "AMP1013" or "AMP1014")
            .Select(d => $"{d.Code} {d.Severity} {d.Line}")];

    [Fact]
    public void The_block_has_the_message_the_directives_below_take_away() =>
        Assert.Contains("AMP2021 Warning 2", Seen(Head + Loud + "\n"));

    [Theory]
    [InlineData(Loud + " #ample-check: disable-line AMP2021\n")]
    [InlineData("#ample-check: disable-next-line AMP2021\n" + Loud + "\n")]
    [InlineData("#ample-check: disable AMP2021\n" + Loud + "\n#ample-check: enable AMP2021\n")]
    [InlineData("volume v {\n  gain 54 dB #ample-check: disable-line AMP2021\n}\n")]
    public void A_directive_on_the_line_or_the_line_above_reaches_everything_on_the_line(string rest) => Assert.Empty(Seen(Head + rest));

    [Fact]
    public void A_directive_reaches_its_own_line_only()
    {
        string song = Head + Loud + " #ample-check: disable-line AMP2021\n" + Loud.Replace("volume v", "volume x", StringComparison.Ordinal) + "\n";
        Assert.All(Seen(song), s => Assert.Equal("AMP2021 Warning 3", s));
        Assert.NotEmpty(Seen(song));
    }

    [Fact]
    public void Strict_makes_the_message_an_error_once_and_asks_the_directive_for_a_reason()
    {
        string strict = Head.Replace("ample 4", "ample 4  strict on", StringComparison.Ordinal);
        List<string> plain = Seen(strict + Loud + "\n"), silenced = Seen(strict + Loud + " #ample-check: disable-line AMP2021 -- loud on purpose\n");
        Assert.Equal(plain.Distinct(), plain);
        Assert.Contains("AMP2021 Error 2", plain);
        Assert.Empty(silenced);
        Assert.Equal(["AMP1014 Error 2"], Seen(strict + Loud + " #ample-check: disable-line AMP2021\n"));
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, " #ample-check: disable-line AMP2021 -- why")]
    [InlineData(true, " #ample-check: disable-line AMP2021 -- why")]
    public void A_message_of_the_host_is_read_the_same_with_and_without_an_unrelated_block_on_one_line(bool strict, string directive)
    {
        string song = Head.TrimEnd('\n') + directive + "\n";
        List<string> without = Read(song), with = Read(song + Other);
        Assert.Equal(without, with);
        Assert.Equal(directive.Length > 0 ? [] : [$"AMP2021 {(strict ? "Error" : "Warning")} 1"], with);

        List<string> Read(string text)
        {
            ParseOptions options = Host(Warning(1));
            options.ProjectStrict = strict;
            return Seen(text, options);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(Other)]
    public void A_caller_that_applies_the_directives_itself_gets_every_message_once_and_untouched(string rest)
    {
        ParseOptions options = Host(Warning(1));
        options.DeferCheckDirectives = true;
        options.ProjectStrict = true;
        Assert.Equal(["AMP2021 Warning 1"], Seen(Head.TrimEnd('\n') + " #ample-check: disable-line AMP2021\n" + rest, options));
    }
}
