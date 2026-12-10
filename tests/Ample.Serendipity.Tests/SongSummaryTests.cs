using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The song itself in the Properties panel while no block is selected (plan/native-studio-gaps.md F3).</summary>
public sealed class SongSummaryTests
{
    private static AmpleDocument Parse(string text) => Parser.Parse(text, SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData());

    [Fact]
    public void The_summary_names_the_project_line_the_blocks_by_type_and_the_problems()
    {
        AmpleDocument song = Parse(File.ReadAllText(Path.Combine(StudioSession.FindAmpleRoot(), "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet")));
        IReadOnlyList<(string Label, string Value)> rows = SongSummary.Rows(song, song.Diagnostics);
        Assert.Equal(("Song", "Local sequencer preview"), rows[0]);
        Assert.Contains(("Tempo", "104 BPM"), rows);
        Assert.Contains(("Meter", "4/4"), rows);
        Assert.Contains(("Master seed", "5"), rows);
        Assert.Contains(("Blocks", "4"), rows);
        Assert.Contains(rows, r => r.Label == "Of which" && r.Value.Contains("1 sequencer", StringComparison.Ordinal) && r.Value.Contains("1 master", StringComparison.Ordinal));
        // the sample is written for AMPLE 1, so the parser warns once (AMP1133, #2367) that migrating to AMPLE 2 is possible
        Assert.Equal("AMP1133", Assert.Single(song.Diagnostics).Code);
        Assert.Equal("1 warning", rows.Single(r => r.Label == "Problems").Value);
    }

    [Fact]
    public void No_song_gives_no_rows_and_a_song_without_a_composition_line_says_so()
    {
        Assert.Empty(SongSummary.Rows(null, []));
        IReadOnlyList<(string Label, string Value)> rows = SongSummary.Rows(Parse("THIS IS NOT AMPLE\n"), Parse("THIS IS NOT AMPLE\n").Diagnostics);
        Assert.Equal(("Song", "no composition line yet"), rows[0]);
        Assert.Contains("error", rows.Single(r => r.Label == "Problems").Value, StringComparison.Ordinal);
    }

    private static Diagnostic D(string code, Severity severity) => new(code, severity, 3, 1, 2, code, string.Empty, null, null);

    [Fact]
    public void The_problems_are_counted_from_the_list_the_error_list_shows_not_from_the_parse()
    {
        // Z16: the parse has one information message (L001); the check adds the component's AMP2211, and the Error List shows both
        AmpleDocument song = Parse("composition \"t\" { ample 2 tempo 100 master-seed 1 }\n\nreverb r {\n  mix 25\n}\n");
        Diagnostic[] shown = [D("L001", Severity.Info), D("AMP2211", Severity.Info)];
        Assert.Equal("2 messages", SongSummary.Rows(song, shown).Single(r => r.Label == "Problems").Value);
        Assert.Equal("none", SongSummary.Rows(song, []).Single(r => r.Label == "Problems").Value);   // what was ignored in the list is not counted
    }

    [Theory]
    [InlineData(0, 0, 0, "none")]
    [InlineData(1, 0, 0, "1 error")]
    [InlineData(2, 1, 0, "2 errors, 1 warning")]
    [InlineData(0, 2, 1, "2 warnings, 1 message")]
    [InlineData(1, 1, 3, "1 error, 1 warning, 3 messages")]
    public void The_problems_read_as_the_three_buttons_of_the_error_list(int errors, int warnings, int messages, string expected)
    {
        List<Diagnostic> list = [];
        list.AddRange(Enumerable.Range(0, errors).Select(_ => D("AMP2003", Severity.Error)));
        list.AddRange(Enumerable.Range(0, warnings).Select(_ => D("L007", Severity.Warning)));
        list.AddRange(Enumerable.Range(0, messages).Select(_ => D("L001", Severity.Info)));
        Assert.Equal(expected, SongSummary.Problems(list));
    }
}
