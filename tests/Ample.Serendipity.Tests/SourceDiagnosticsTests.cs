using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Suppress here, ignore this session and the check output of the source editor, as the web source editor does them.</summary>
public sealed class SourceDiagnosticsTests
{
    private static Diagnostic D(string code, Severity severity, int line, int col = 3, string message = "something") =>
        new(code, severity, line, col, col + 2, message, string.Empty, null, null);

    [Fact]
    public void A_plain_line_gets_the_comment_at_its_end()
    {
        string text = "reverb space {\n  mix 25\n}";
        Assert.Equal("reverb space {\n  mix 25  # ample-ignore L005\n}", SourceDiagnostics.SuppressHere(text, 2, ["L005"]));
    }

    [Fact]
    public void A_block_header_gets_the_comment_on_the_line_above()
    {
        string text = "a\nreverb space {\n}";
        Assert.Equal("a\n# ample-ignore L001, L004\nreverb space {\n}", SourceDiagnostics.SuppressHere(text, 2, ["L001", "L004", "L001"]));
    }

    [Fact]
    public void An_ignore_comment_that_is_there_gets_the_new_code()
    {
        Assert.Equal("# ample-ignore L001, L004\nreverb r {\n}", SourceDiagnostics.SuppressHere("# ample-ignore L001\nreverb r {\n}", 2, ["L004"]));
        Assert.Equal("  mix 25  # ample-ignore L005, L006", SourceDiagnostics.SuppressHere("  mix 25  # ample-ignore L005", 1, ["L006"]));
    }

    [Fact]
    public void An_other_comment_stays_after_the_ignore_comment_and_a_hash_in_a_string_is_not_a_comment()
    {
        Assert.Equal("  mix 25 # ample-ignore L005  # loud", SourceDiagnostics.SuppressHere("  mix 25 # loud", 1, ["L005"]));
        Assert.Equal("  text \"a # b\"  # ample-ignore L007", SourceDiagnostics.SuppressHere("  text \"a # b\"", 1, ["L007"]));
    }

    [Fact]
    public void Crlf_stays_crlf_and_nothing_to_write_gives_null()
    {
        Assert.Equal("a\r\nb  # ample-ignore X1", SourceDiagnostics.SuppressHere("a\r\nb", 2, ["X1"]));
        Assert.Null(SourceDiagnostics.SuppressHere("a", 1, []));
        Assert.Null(SourceDiagnostics.SuppressHere("a", 9, ["X1"]));
    }

    [Fact]
    public void The_check_output_is_one_line_per_problem_in_order_and_says_so_when_there_are_none()
    {
        Diagnostic[] found = [D("L005", Severity.Warning, 7, 3, "too loud\nmore"), D("AMP1100", Severity.Error, 2, 1, "Unexpected text."), D("L001", Severity.Info, 7, 1)];
        Assert.Equal(
            "song.amplet:2:1: error AMP1100 Unexpected text.\nsong.amplet:7:1: info L001 something\nsong.amplet:7:3: warning L005 too loud",
            SourceDiagnostics.CheckOutput("song.amplet", found));
        Assert.Equal("song.amplet: no problems", SourceDiagnostics.CheckOutput("song.amplet", []));
    }

    [Fact]
    public void An_ignored_warning_hides_also_after_lines_above_moved_and_an_error_never_hides()
    {
        string before = "a\n  mix 25\n  bad";
        Diagnostic warning = D("L005", Severity.Warning, 2), error = D("AMP1", Severity.Error, 3);
        HashSet<string> ignored = [SourceDiagnostics.IgnoreKey(warning, before), SourceDiagnostics.IgnoreKey(error, before)];
        string after = "new line\na\n  mix 25\n  bad";
        IReadOnlyList<Diagnostic> shown = SourceDiagnostics.WithoutIgnored([D("L005", Severity.Warning, 3), D("AMP1", Severity.Error, 4)], after, ignored);
        Assert.Equal(["AMP1"], shown.Select(d => d.Code));
    }

    [Fact]
    public void The_fix_of_a_problem_counts_code_points_and_a_fix_that_does_not_fit_gives_null()
    {
        string text = "a\n  name \"🎵x\" mixx";   // a note emoji is two UTF-16 units but one code point
        Fix fix = new("Use mix", "replace", "mix", 2, 13, 17, false);   // columns in code points: "mixx" starts at 13
        Assert.Equal("a\n  name \"🎵x\" mix", SongLanguage.ApplyFix(text, fix));
        Assert.Null(SongLanguage.ApplyFix(text, new Fix("x", "replace", "y", 9, 1, 2, false)));
    }
}
