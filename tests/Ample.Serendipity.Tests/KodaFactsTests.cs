using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What Koda is told, how its answer is shown and what AMPLE says about its proposal (plan/koda, K7 and K8).</summary>
public sealed class KodaFactsTests
{
    private static Diagnostic Problem(string code, Severity severity, int line, string message) => new(code, severity, line, 1, 2, message, string.Empty, null, null);

    private static AssistantChange Change(string path, string? text) => new(path, text is null ? "deleted" : "modified", 1, 0, string.Empty, string.Empty, text, "hash");

    [Fact]
    public void Only_what_is_known_is_said()
    {
        Assert.Equal(string.Empty, new KodaFacts().Text());
        string plain = new KodaFacts { File = "notes.amplec" }.Text();
        Assert.DoesNotContain("problems", plain, StringComparison.Ordinal);   // AMPLE did not check it, so nothing is claimed
        Assert.DoesNotContain("playing", plain, StringComparison.Ordinal);
        Assert.Contains("no problems", new KodaFacts { File = "a.amplet", Problems = [] }.Text(), StringComparison.Ordinal);
        string older = new KodaFacts { File = "a.amplet", Problems = [], ProblemsAreOlder = true }.Text();
        Assert.DoesNotContain("no problems", older, StringComparison.Ordinal);
        Assert.Contains("still checking", older, StringComparison.Ordinal);
    }

    [Fact]
    public void Problems_failed_blocks_and_listening_go_along_and_stay_bounded()
    {
        KodaFacts facts = new()
        {
            File = "song.amplet",
            Version = 4,
            Unsaved = true,
            Problems = [.. Enumerable.Range(1, 30).Select(i => Problem("L00" + i, Severity.Warning, i, "warning " + i)), Problem("AMP2003", Severity.Error, 40, new string('x', 5000))],
            Failed = [("bass", "no pack at /srv/songs/mine/kit\nsecond line")],
            PlayingBar = 5.7,
            Muted = ["drums"],
            Soloed = ["lead"],
        };
        string text = facts.Text("/srv/songs/mine");
        Assert.Contains("ample 4", text, StringComparison.Ordinal);
        Assert.Contains("not saved", text, StringComparison.Ordinal);
        Assert.Contains("1 error(s), 30 other", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("AMP2003", StringComparison.Ordinal) < text.IndexOf("L001:", StringComparison.Ordinal));   // the errors first
        Assert.Contains("and 19 more", text, StringComparison.Ordinal);
        Assert.Contains("block bass failed in the last build: no pack at ./project/kit second line", text, StringComparison.Ordinal);   // no folder of this computer
        Assert.Contains("around bar 5.", text, StringComparison.Ordinal);
        Assert.Contains("drums", text, StringComparison.Ordinal);
        Assert.Contains("lead", text, StringComparison.Ordinal);
        Assert.True(text.Length < 6000, $"{text.Length}");
    }

    [Theory]
    [InlineData("Short.", "", "Short.", "")]
    [InlineData("# The bass is too loud\nTurn it down.\n\nIt sits 6 dB above the kick.", "The bass is too loud", "Turn it down.", "It sits 6 dB above the kick.")]
    [InlineData("Title: Two blocks clash\r\nMove one.\r\n- bass\r\n- kick", "Two blocks clash", "Move one.", "- bass\n- kick")]
    [InlineData("# Only a title", "", "# Only a title", "")]
    [InlineData("", "", "", "")]
    public void An_answer_has_a_title_a_short_part_and_details(string answer, string title, string text, string more) =>
        Assert.Equal(new KodaAnswer(title, text, more), KodaAnswer.Of(answer));

    [Fact]
    public void One_long_piece_keeps_every_word()
    {
        string answer = string.Join(' ', Enumerable.Range(1, 12).Select(i => $"Sentence number {i} says something about the bass and the kick."));
        KodaAnswer parts = KodaAnswer.Of(answer);
        Assert.True(parts.Text.Length is > 0 and <= 320);
        Assert.Equal(answer, parts.Text + " " + parts.More);
    }

    [Fact]
    public void The_check_counts_only_what_the_proposal_adds()
    {
        Diagnostic old = Problem("AMP1", Severity.Error, 3, "was there");
        IReadOnlyList<Diagnostic>? Check(string path, string text) => !path.EndsWith(".amplet", StringComparison.Ordinal) ? null : text switch
        {
            "now" => [old],
            "same" => [old with { Line = 9 }],
            "twice" => [old, old with { Line = 9 }],
            _ => [old, Problem("AMP2", Severity.Warning, 1, "new warning")],
        };

        KodaCheck? Of(string path, string? text) => KodaCheck.Of([Change(path, text)], _ => "now", Check);
        Assert.Null(Of("notes.md", "same"));
        Assert.Null(Of("song.amplet", null));
        Assert.Contains("no new errors", Of("song.amplet", "same")!.Text, StringComparison.Ordinal);   // the same error on another line
        Assert.False(Of("song.amplet", "twice")!.Good);   // a second one of the same is new
        KodaCheck warned = Of("song.amplet", "warned")!;
        Assert.True(warned.Good);
        Assert.Contains("0 new error(s), 1 new warning(s)", warned.Text, StringComparison.Ordinal);
        Assert.False(KodaCheck.Of([Change("new.amplet", "same")], _ => null, Check)!.Good);   // a new file has nothing to compare with
        Assert.Contains("without the other files", KodaCheck.Of([Change("song.amplet", "same"), Change("a.amplec", "x")], _ => "now", Check)!.Text, StringComparison.Ordinal);
    }
}
