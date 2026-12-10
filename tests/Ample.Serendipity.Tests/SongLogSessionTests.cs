using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The song log's session switches and CLI output (Z10, as the web): the values, their checks, the session layer of one project and what ample check prints.</summary>
public sealed class SongLogSessionTests
{
    private static readonly Dictionary<string, string> None = new(StringComparer.Ordinal);

    private const string Header = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n";

    // a helper with an assert that is never true: AMP6004 only when the assertions are on
    private const string Checked = "helper checked(Notes n) -> Notes {\n  assert 1 > 2, \"never true\"\n  return n\n}\n\n" +
        "midi-clip melody at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip checkedclip at 2 for auto {\n  notes melody.notes |> checked()\n}\n";

    [Fact]
    public void A_choice_sets_the_option_and_as_the_song_takes_it_away_without_changing_the_values_in_use()
    {
        (IReadOnlyDictionary<string, string>? on, string? error) = SongLogSession.With(None, SongLogSession.Assertions, "on");
        Assert.Null(error);
        Assert.Equal("on", on![SongLogSession.Assertions]);
        Assert.Empty(None);   // a new dictionary: a check that runs keeps the values it started with
        (IReadOnlyDictionary<string, string>? level, _) = SongLogSession.With(on, SongLogSession.Level, "trace");
        Assert.Equal("trace", level![SongLogSession.Level]);
        Assert.Equal("on", level[SongLogSession.Assertions]);
        (IReadOnlyDictionary<string, string>? back, _) = SongLogSession.With(level, SongLogSession.Assertions, string.Empty);
        Assert.False(back!.ContainsKey(SongLogSession.Assertions));
        Assert.True(back.ContainsKey(SongLogSession.Level));
    }

    [Theory]
    [InlineData(SongLogSession.Assertions, "maybe")]
    [InlineData(SongLogSession.Level, "loud")]
    [InlineData("logging.secret", "on")]
    [InlineData("tempo", "120")]
    public void A_value_the_language_does_not_take_or_another_option_is_refused(string key, string value)
    {
        (IReadOnlyDictionary<string, string>? values, string? error) = SongLogSession.With(None, key, value);
        Assert.Null(values);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Every_offered_choice_is_a_value_the_language_takes()
    {
        foreach ((string value, _) in SongLogSession.AssertionChoices) Assert.NotNull(SongLogSession.With(None, SongLogSession.Assertions, value).Values);
        foreach ((string value, _) in SongLogSession.LevelChoices) Assert.NotNull(SongLogSession.With(None, SongLogSession.Level, value).Values);
    }

    [Fact]
    public async Task The_session_layer_reaches_the_check_of_its_own_project_only()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-songlog-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession one = await StudioSession.OpenAsync(Path.Combine(folder, "one"), StudioSession.FindAmpleRoot());
            using StudioSession two = await StudioSession.OpenAsync(Path.Combine(folder, "two"), StudioSession.FindAmpleRoot());
            Assert.DoesNotContain(one.Check(Header + Checked), d => d.Code == "AMP6004");
            one.ObservationSession = SongLogSession.With(one.ObservationSession, SongLogSession.Assertions, "on").Values!;
            Assert.Contains(one.Check(Header + Checked), d => d.Code == "AMP6004");
            Assert.DoesNotContain(two.Check(Header + Checked), d => d.Code == "AMP6004");   // the other project keeps the song's own values
            one.ObservationSession = SongLogSession.With(one.ObservationSession, SongLogSession.Assertions, string.Empty).Values!;
            Assert.DoesNotContain(one.Check(Header + Checked), d => d.Code == "AMP6004");
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void The_cli_output_prints_one_line_per_problem_as_ample_check_does()
    {
        Diagnostic[] problems =
        [
            new("AMP2003", Severity.Error, 4, 3, 9, "Unknown block type.\nMore text that is not printed.", string.Empty, null, null),
            new("L001", Severity.Info, 7, 1, 5, "The output of \"r\" is not used by any block.", string.Empty, null, null),
            new("L007", Severity.Warning, 7, 1, 5, "\"r\" never reaches the master.", string.Empty, null, null),
        ];
        Assert.Equal(
            "songs/a.amplet:4:3: error AMP2003 Unknown block type.\n"
            + "songs/a.amplet:7:1: info L001 The output of \"r\" is not used by any block.\n"
            + "songs/a.amplet:7:1: warning L007 \"r\" never reaches the master.",
            SongLogSession.CliText("songs/a.amplet", problems));
        Assert.Equal("songs/a.amplet: no problems", SongLogSession.CliText("songs/a.amplet", []));
    }

    [Fact]
    public void The_status_says_the_choice_is_for_this_session_only()
    {
        Assert.Contains("for this session only", SongLogSession.Said(SongLogSession.Assertions, "on"), StringComparison.Ordinal);
        Assert.Contains("as the song says", SongLogSession.Said(SongLogSession.Level, string.Empty), StringComparison.Ordinal);
    }
}
