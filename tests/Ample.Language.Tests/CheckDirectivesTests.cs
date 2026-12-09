namespace Ample.Language.Tests;

/// <summary>
/// strict (song line and project setting) and the check directives in comments (<c>#ample-check: disable-line AMP2021</c> and the others): each rule on its own.
/// The warnings used: AMP2021 (a value outside its range, on a line of its own) and AMP2093 (a call of a deprecated helper, a line that may end with a comment).
/// </summary>
public sealed class CheckDirectivesTests
{
    private static string Song(string settings = "") => $"composition \"x\" {{ ample 2  {settings}tempo 120  master-seed 1 }}\nlint {{ L001 off L002 off }}\n";

    // with a one-line before: line 3 is that line, line 5 the first gain, line 9 the second gain
    private static string TwoGains(string before = "", string between = "", string settings = "") =>
        Song(settings) + before + "\nvolume a {\n  gain 54 dB\n}\n" + between + "\nvolume b {\n  gain 54 dB\n}\n";

    private const string Deprecated = "/**\n * @deprecated use g\n */\nhelper f() -> Notes {\n  return 1:0:1:60:100\n}\n";

    private static IReadOnlyList<Diagnostic> Check(string text, bool projectStrict = false) =>
        Parser.Parse(text, Corpus.Spec, new ParseOptions { ProjectStrict = projectStrict }).Diagnostics;

    private static Diagnostic[] Of(IReadOnlyList<Diagnostic> all, string code) => [.. all.Where(d => d.Code == code)];

    private static int[] LinesOf(IReadOnlyList<Diagnostic> all, string code) => [.. all.Where(d => d.Code == code).Select(d => d.Line)];

    [Fact]
    public void Without_strict_a_warning_stays_a_warning()
    {
        Diagnostic[] gains = Of(Check(TwoGains()), "AMP2021");
        Assert.Equal(2, gains.Length);
        Assert.All(gains, d => Assert.Equal(Severity.Warning, d.Severity));
    }

    [Fact]
    public void Strict_on_in_the_song_makes_every_warning_an_error()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(settings: "strict on  "));
        Diagnostic[] gains = Of(all, "AMP2021");
        Assert.Equal(2, gains.Length);
        Assert.All(gains, d => Assert.Equal(Severity.Error, d.Severity));
        Assert.All(gains, d => Assert.EndsWith(CheckDirectives.StrictNote, d.Hint, StringComparison.Ordinal));
        Assert.DoesNotContain(all, d => d.Severity == Severity.Warning);
    }

    [Fact]
    public void Strict_keeps_a_note_a_note()
    {
        IReadOnlyList<Diagnostic> all = Check(Song("strict on  ") + "helper f() -> Int {\n  let y = 1\n  return 2\n}\n");
        Assert.Equal(Severity.Info, Assert.Single(Of(all, "AMP2084")).Severity);
    }

    [Fact]
    public void Strict_in_the_project_makes_every_warning_an_error()
    {
        Assert.All(Of(Check(TwoGains(), projectStrict: true), "AMP2021"), d => Assert.Equal(Severity.Error, d.Severity));
    }

    [Fact]
    public void Strict_off_in_the_song_goes_before_the_project()
    {
        Diagnostic[] gains = Of(Check(TwoGains(settings: "strict off  "), projectStrict: true), "AMP2021");
        Assert.Equal(2, gains.Length);
        Assert.All(gains, d => Assert.Equal(Severity.Warning, d.Severity));
    }

    [Fact]
    public void A_value_of_strict_that_is_not_on_or_off_is_an_error()
    {
        Diagnostic d = Assert.Single(Of(Check(Song("strict yes  ")), "AMP1144"));
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(1, d.Line);
    }

    [Fact]
    public void The_formatter_keeps_strict()
    {
        string formatted = Formatter.Format(Song("strict on  "), Corpus.Spec);
        Assert.StartsWith("composition \"x\" { ample 2  strict on  tempo 120  master-seed 1 }", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void Disable_line_switches_off_its_own_line_only()
    {
        string text = Song() + Deprecated + "midi-clip c at 1 for 1 {\n  notes f()   #ample-check: disable-line AMP2093\n}\nmidi-clip d at 1 for 1 {\n  notes f()\n}\n";
        IReadOnlyList<Diagnostic> all = Check(text);
        Assert.Equal([13], LinesOf(all, "AMP2093"));
        Assert.Empty(Of(all, "AMP1013"));
    }

    [Fact]
    public void Disable_next_line_switches_off_the_next_line_only()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "volume n {\n  #ample-check: disable-next-line AMP2021\n  gain 54 dB\n}"));
        Assert.Equal([8, 12], LinesOf(all, "AMP2021"));   // the two gains after it
        Assert.Empty(Of(all, "AMP1013"));
    }

    [Fact]
    public void Disable_next_line_skips_blank_lines_and_comment_lines()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "volume n {\n  #ample-check: disable-next-line AMP2021\n\n  # the gain is loud on purpose\n  gain 54 dB\n}"));
        Assert.Equal([10, 14], LinesOf(all, "AMP2021"));   // the gain under the comment is off, the two later gains stay
        Assert.Empty(Of(all, "AMP1013"));
    }

    [Fact]
    public void A_component_or_module_file_says_strict_on_a_line_of_its_own()
    {
        const string Body = "volume a {\n  gain 54 dB\n}\n";
        ParseOptions file = new() { RequireProjectLine = false };
        Assert.Equal(Severity.Error, Assert.Single(Of(Parser.Parse("strict on\n" + Body, Corpus.Spec, file).Diagnostics, "AMP2021")).Severity);
        Assert.Equal(Severity.Warning, Assert.Single(Of(Parser.Parse(Body, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics, "AMP2021")).Severity);
        ParseOptions strictProject = new() { RequireProjectLine = false, ProjectStrict = true };
        Assert.Equal(Severity.Error, Assert.Single(Of(Parser.Parse(Body, Corpus.Spec, strictProject).Diagnostics, "AMP2021")).Severity);
        ParseOptions againstProject = new() { RequireProjectLine = false, ProjectStrict = true };
        Assert.Equal(Severity.Warning, Assert.Single(Of(Parser.Parse("strict off\n" + Body, Corpus.Spec, againstProject).Diagnostics, "AMP2021")).Severity);
        Assert.Single(Of(Parser.Parse("strict maybe\n" + Body, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics, "AMP1144"));
    }

    [Fact]
    public void A_song_says_strict_in_its_composition_line_not_on_a_line_of_its_own()
    {
        IReadOnlyList<Diagnostic> all = Check(Song() + "strict on\nvolume a {\n  gain 54 dB\n}\n");
        Diagnostic own = Assert.Single(all, d => d.Code == "AMP1100" && d.Line == 3);
        Assert.Contains("composition line", own.Message, StringComparison.Ordinal);
        Assert.Equal(Severity.Warning, Assert.Single(Of(all, "AMP2021")).Severity);   // the line does not make the song strict
    }

    [Fact]
    public void A_space_after_the_hash_is_read_too()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "volume n {\n  # ample-check: disable-next-line AMP2021\n  gain 54 dB\n}"));
        Assert.Equal([8, 12], LinesOf(all, "AMP2021"));
    }

    [Fact]
    public void Disable_runs_to_enable()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "#ample-check: disable AMP2021", between: "#ample-check: enable AMP2021"));
        Assert.Equal([9], LinesOf(all, "AMP2021"));
    }

    [Fact]
    public void Disable_without_enable_runs_to_the_end_of_the_file()
    {
        Assert.Empty(Of(Check(TwoGains(before: "#ample-check: disable AMP2021")), "AMP2021"));
    }

    [Fact]
    public void Several_codes_are_separated_by_commas()
    {
        string text = TwoGains(before: "#ample-check: disable AMP2021, AMP2093") + Deprecated + "midi-clip c at 1 for 1 {\n  notes f()\n}\n";
        IReadOnlyList<Diagnostic> all = Check(text);
        Assert.Empty(Of(all, "AMP2021"));
        Assert.Empty(Of(all, "AMP2093"));
        Assert.Empty(Of(all, "AMP1013"));
    }

    [Fact]
    public void Enable_goes_back_to_what_strict_says()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "#ample-check: disable AMP2021 -- loud on purpose", between: "#ample-check: enable AMP2021", settings: "strict on  "));
        Diagnostic after = Assert.Single(Of(all, "AMP2021"));
        Assert.Equal(9, after.Line);
        Assert.Equal(Severity.Error, after.Severity);   // back to the song's setting: strict, so an error
        Assert.Empty(Of(all, "AMP1014"));
    }

    [Fact]
    public void A_suppressed_warning_does_not_fail_a_strict_song()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "#ample-check: disable AMP2021 -- both cut on purpose", settings: "strict on  "));
        Assert.DoesNotContain(all, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void An_error_is_never_switched_off_and_the_directive_says_so()
    {
        string text = Song() + "#ample-check: disable-next-line AMP1100\nthis is not a statement\n";
        IReadOnlyList<Diagnostic> all = Check(text);
        Assert.Contains(all, d => d.Code == "AMP1100" && d.Line == 4 && d.Severity == Severity.Error);
        Diagnostic named = Assert.Single(Of(all, "AMP1012"));
        Assert.Equal(Severity.Warning, named.Severity);
        Assert.Equal(3, named.Line);
        Assert.Contains("AMP1100 is an error", named.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_with_a_code_the_catalogue_calls_a_warning_is_not_switched_off_either()
    {
        // a preflight or a plugin can report a code as an error that the catalogue lists as a warning: the directive accepts the code, the error stays
        string text = TwoGains(before: "#ample-check: disable AMP2021");
        Diagnostic error = new("AMP2021", Severity.Error, 5, 3, 7, "x", string.Empty, null, null);
        IReadOnlyList<Diagnostic> all = CheckDirectives.Apply([error], text, false, Corpus.Spec);
        Assert.Contains(error, all);
        Assert.Single(Of(all, "AMP1013"));   // nothing was switched off
    }

    [Fact]
    public void An_unknown_code_is_reported()
    {
        Assert.Contains("AMP9999 is not a diagnostic code", Assert.Single(Of(Check(TwoGains(before: "#ample-check: disable AMP9999")), "AMP1012")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_directive_without_a_code_switches_nothing_off()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "#ample-check: disable"));
        Assert.Single(Of(all, "AMP1011"));
        Assert.Equal(2, Of(all, "AMP2021").Length);
    }

    [Fact]
    public void Under_strict_a_directive_needs_a_reason()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "#ample-check: disable AMP2021", settings: "strict on  "));
        Diagnostic missing = Assert.Single(Of(all, "AMP1014"));
        Assert.Equal(Severity.Error, missing.Severity);
        Assert.Equal(3, missing.Line);
        Assert.Empty(Of(Check(TwoGains(before: "#ample-check: disable AMP2021 -- cut on purpose", settings: "strict on  ")), "AMP1014"));
        Assert.Empty(Of(Check(TwoGains(before: "#ample-check: disable AMP2021")), "AMP1014"));   // without strict a reason is optional
    }

    [Fact]
    public void An_unknown_verb_is_a_warning_and_switches_nothing_off()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "#ample-check: disabel AMP2021"));
        Diagnostic verb = Assert.Single(Of(all, "AMP1010"));
        Assert.Equal(Severity.Warning, verb.Severity);
        Assert.Equal(15, verb.Col);
        Assert.Equal(2, Of(all, "AMP2021").Length);
    }

    [Fact]
    public void A_directive_that_switches_nothing_off_is_a_warning()
    {
        IReadOnlyList<Diagnostic> all = Check(Song() + "volume a {\n  #ample-check: disable-next-line AMP2021\n  gain 6 dB\n}\n");
        Diagnostic unused = Assert.Single(Of(all, "AMP1013"));
        Assert.Equal(Severity.Warning, unused.Severity);
        Assert.Equal(4, unused.Line);
        Assert.Contains("AMP2021", unused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_directive_in_a_string_or_a_block_comment_is_no_directive()
    {
        string text = TwoGains(before: "/*\n#ample-check: disable AMP2021\n*/");
        IReadOnlyList<Diagnostic> all = Check(text);
        Assert.Equal(2, Of(all, "AMP2021").Length);
        Assert.Empty(Of(all, "AMP1013"));
    }

    [Fact]
    public void A_song_without_directives_and_without_strict_keeps_its_diagnostics_as_they_are()
    {
        IReadOnlyList<Diagnostic> input = Check(TwoGains());
        Assert.Same(input, CheckDirectives.Apply(input, TwoGains(), false, Corpus.Spec));
    }

    [Fact]
    public void An_ample_1_song_reads_directives_and_strict_too()
    {
        string text = TwoGains(before: "#ample-check: disable AMP2021").Replace("ample 2", "ample 1  strict on", StringComparison.Ordinal);
        IReadOnlyList<Diagnostic> all = Check(text);
        Assert.Empty(Of(all, "AMP2021"));
        Assert.Single(Of(all, "AMP1014"));   // strict counts in ample 1 as well: the reason is missing
    }

    // every spelling of an empty, cut or refused directive, as the last text of the file and in the middle, with and without strict
    public static TheoryData<string> OddDirectives() =>
    [
        "#ample-check:", "#ample-check: ", "#ample-check:\t", "#ample-check: --", "#ample-check: -- why", "#ample-check:disable",
        "#ample-check: disable", "#ample-check: disable ", "#ample-check: disable --", "#ample-check: disable -- ", "#ample-check: disable --AMP2021",
        "#ample-check: disable ,,,", "#ample-check: disable AMP2021,", "#ample-check: disable AMP2021 --", "#ample-check:disable AMP2021",
        "#ample-check: disable AMP9999", "#ample-check: disable AMP9999 -- why", "#ample-check: disable AMP2016", "#ample-check: disable nope",
        "#ample-check: disable L999", "#ample-check: disable AMP9999, nope", "#ample-check: disable-line AMP9999", "#ample-check: disable-next-line AMP9999",
        "#ample-check: disable-next-line AMP2021", "#ample-check: enable", "#ample-check: enable AMP9999", "#ample-check: enable AMP2021",
        "#ample-check: disable \U0001F600", "#ample-check: L1", "#  ample-check: disable", "a = 1 #ample-check: disable AMP9999",
    ];

    [Theory]
    [MemberData(nameof(OddDirectives))]
    public void An_empty_cut_or_refused_directive_never_throws(string directive)
    {
        foreach (bool strict in new[] { false, true })
        {
            string settings = strict ? "strict on  " : string.Empty;
            string middle = TwoGains(before: directive, settings: settings).Replace("\n", "\r\n", StringComparison.Ordinal);
            foreach (string text in new[] { Song(settings) + directive, Song(settings) + directive + "\n", middle })
            {
                IReadOnlyList<Diagnostic> all = Check(text);
                Assert.All(all, d => Assert.True(d.Line >= 1 && d.Col >= 1 && d.EndCol > d.Col, $"bad range {d.Code} {d.Line}:{d.Col}-{d.EndCol}"));
            }
        }
    }

    [Fact]
    public void Under_strict_a_directive_whose_codes_are_all_refused_names_each_code_and_nothing_else()
    {
        IReadOnlyList<Diagnostic> all = Check(TwoGains(before: "#ample-check: disable AMP9999, nope", settings: "strict on  "));
        Diagnostic[] refused = Of(all, "AMP1012");
        Assert.Equal(2, refused.Length);
        Assert.All(refused, d => Assert.Equal(Severity.Error, d.Severity));
        Assert.Empty(Of(all, "AMP1011"));
        Assert.Empty(Of(all, "AMP1014"));
        Assert.Equal(2, Of(all, "AMP2021").Length);   // nothing is switched off
    }
}
