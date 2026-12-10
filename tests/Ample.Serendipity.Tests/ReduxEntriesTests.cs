using Ample.Storage.BlackBox;

namespace Ample.Serendipity.Tests;

/// <summary>What the Redux tab reads from a record and the one rule of what it shows (group, file and search together).</summary>
public sealed class ReduxEntriesTests
{
    private static JournalRecord Record(long seq, string kind, string payload) =>
        new(seq, "prev", DateTimeOffset.UnixEpoch, "ui", kind, "ok", "group", payload, null, null);

    private static ReduxEntry Step(long seq, ReduxKind kind, string path, string description) =>
        ReduxEntry.From(Record(seq, "studio.step." + kind.ToString().ToLowerInvariant(), System.Text.Json.JsonSerializer.Serialize(new { path, description, kind = kind.ToString() })));

    [Fact]
    public void A_studio_step_shows_its_number_kind_file_and_description()
    {
        ReduxEntry entry = Step(12, ReduxKind.ReplaceAll, "songs/a.amplet", "Replaced tempo with pace (3)");
        Assert.Equal("AR-12", entry.ArId);
        Assert.Equal(ReduxKind.ReplaceAll, entry.StudioKind);
        Assert.Equal("Replace all", entry.Kind);
        Assert.Equal("songs/a.amplet", entry.Path);
        Assert.Equal("Replaced tempo with pace (3)", entry.Description);
    }

    [Fact]
    public void A_record_of_another_part_of_ample_or_a_damaged_payload_still_shows()
    {
        ReduxEntry other = ReduxEntry.From(Record(3, "command.save", "{\"path\":\"x.amplet\"}"));
        Assert.Null(other.StudioKind);
        Assert.Equal("command.save", other.Kind);
        Assert.Equal("ok", other.Description);
        Assert.True(other.IsIn(ReduxFilter.Other));
        ReduxEntry broken = ReduxEntry.From(Record(4, "studio.step.typing", "{not json"));
        Assert.Equal(ReduxKind.Typing, broken.StudioKind);
        Assert.Equal(string.Empty, broken.Path);
        ReduxEntry unknown = ReduxEntry.From(Record(5, "studio.step.nonsense", "[]"));
        Assert.Null(unknown.StudioKind);
    }

    [Theory]
    [InlineData(ReduxKind.Save, ReduxFilter.Moments)]
    [InlineData(ReduxKind.Paste, ReduxFilter.Moments)]
    [InlineData(ReduxKind.Project, ReduxFilter.Moments)]
    [InlineData(ReduxKind.Typing, ReduxFilter.Steps)]
    [InlineData(ReduxKind.Edit, ReduxFilter.Steps)]
    [InlineData(ReduxKind.UndoRedo, ReduxFilter.UndoRedo)]
    public void Each_kind_is_in_its_group_and_in_everything_but_not_in_the_others(ReduxKind kind, ReduxFilter group)
    {
        ReduxEntry entry = Step(1, kind, "a.amplet", "x");
        Assert.True(entry.IsIn(ReduxFilter.All));
        foreach (ReduxFilter f in Enum.GetValues<ReduxFilter>().Where(f => f != ReduxFilter.All)) Assert.Equal(f == group, entry.IsIn(f));
    }

    [Theory]
    [InlineData("AR-12", true)]
    [InlineData("ar-12", true)]
    [InlineData("AR-0000000000000012", true)]
    [InlineData("AR-120", false)]
    [InlineData("AR-1", false)]
    [InlineData("tempo PACE", true)]
    [InlineData("tempo nothing", false)]
    [InlineData("songs/a", true)]
    [InlineData("replace all", true)]
    [InlineData("", true)]
    public void The_search_finds_an_ar_number_exactly_and_words_anywhere(string search, bool found) =>
        Assert.Equal(found, Step(12, ReduxKind.ReplaceAll, "songs/a.amplet", "Replaced tempo with pace (3)").Matches(search));

    [Fact]
    public void Group_file_and_search_must_all_agree()
    {
        ReduxEntry entry = Step(7, ReduxKind.Typing, "songs/A.amplet", "Typed at line 2 (+1 characters)");
        Assert.True(ReduxView.Wanted(entry, ReduxFilter.Steps, "line 2", "songs/a.amplet"));
        Assert.False(ReduxView.Wanted(entry, ReduxFilter.Moments, "line 2", null));
        Assert.False(ReduxView.Wanted(entry, ReduxFilter.All, "line 2", "songs/b.amplet"));
        Assert.False(ReduxView.Wanted(entry, ReduxFilter.All, "line 3", null));
    }
}
