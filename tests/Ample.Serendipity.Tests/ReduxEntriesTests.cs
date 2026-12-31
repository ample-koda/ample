using System.IO;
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

    [Fact]
    public void An_act_of_the_history_is_one_line_in_words()
    {
        static ReduxEntry Of(long seq, string kind, string phase, string payload, string? error = null) =>
            ReduxEntry.From(new JournalRecord(seq, "prev", DateTimeOffset.UnixEpoch, "ui", kind, phase, "group", payload, null, error));
        const string Kick = "{\"message\":\"Busier kick\",\"line\":\"garage\"}";
        ReduxEntry start = Of(7, "history.checkpoint", "start", Kick), end = Of(8, "history.checkpoint", "ok", Kick);
        Assert.Equal(("Checkpoint", "Busier kick"), (start.Kind, start.Description));
        Assert.True(ReduxView.Wanted(start, ReduxFilter.All, null, null));   // the checkpoint names the record of its start
        Assert.False(ReduxView.Wanted(end, ReduxFilter.All, "kick", null));
        Assert.True(ReduxView.Wanted(end, ReduxFilter.All, "AR-8", null));
        ReduxEntry failed = Of(9, "history.go", "failed", "{\"line\":\"mix\"}", "the disk is full");
        Assert.Equal(("Go to branch", "mix · failed: the disk is full"), (failed.Kind, failed.Description));
        Assert.True(ReduxView.Wanted(failed, ReduxFilter.All, null, null));
        ReduxEntry tag = Of(10, "dangerous:history.tag.change", "tombstone", "{\"title\":\"Remove the tag 'v1'\",\"reason\":\"wrong\"}");
        Assert.Equal(("Tag changed", "Remove the tag 'v1' (wrong)", true), (tag.Kind, tag.Description, tag.Repeats));
        Assert.Equal(string.Empty, Of(11, "history.fork", "start", "{broken").Description);
    }

    [Fact]
    public void Every_act_that_the_history_records_has_words_of_its_own()
    {
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Storage", "History");
        string[] kinds = [.. Directory.GetFiles(folder, "*.cs").SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\"(history\\.[a-z.]+)\""))
            .Select(m => m.Groups[1].Value).Where(k => k is not ("history.db" or "history.lock")).Distinct()];   // those two are names of files, not acts
        Assert.Contains("history.checkpoint", kinds);
        Assert.All(kinds, k => Assert.NotEqual(k, ReduxEntry.From(Record(1, k, "{}")).Kind));
        ReduxEntry restored = ReduxEntry.From(Record(2, "history.restore", "{\"node\":\"node:0123456789\"}"));
        Assert.Equal(("Checkpoint restored", "01234567"), (restored.Kind, restored.Description));
    }

    [Fact]
    public void Writing_a_file_is_one_line_with_its_name()
    {
        static ReduxEntry Of(long seq, string phase, string? error = null) =>
            ReduxEntry.From(new JournalRecord(seq, "prev", DateTimeOffset.UnixEpoch, "ui", "file.write", phase, "group", "{\"path\":\"song.amplet\",\"length\":3}", null, error));
        ReduxEntry start = Of(1, "start");
        Assert.Equal(("File written", "song.amplet", string.Empty), (start.Kind, start.Path, start.Description));
        Assert.True(ReduxView.Wanted(start, ReduxFilter.All, null, null));
        Assert.False(ReduxView.Wanted(Of(2, "ok"), ReduxFilter.All, null, null));
        Assert.True(ReduxView.Wanted(Of(2, "ok"), ReduxFilter.All, "AR-2", null));
        ReduxEntry failed = Of(3, "failed", "the disk is full");
        Assert.Equal("failed: the disk is full", failed.Description);
        Assert.True(ReduxView.Wanted(failed, ReduxFilter.All, null, null));
    }

    [Fact]
    public void Every_command_on_the_files_of_a_project_is_one_line_in_words()
    {
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Storage", "BlackBox");
        string[] kinds = [.. Directory.GetFiles(folder, "*.cs").SelectMany(f => File.ReadLines(f)).Where(l => l.Contains("string Kind => ", StringComparison.Ordinal))
            .SelectMany(l => System.Text.RegularExpressions.Regex.Matches(l, "\"([a-z]+\\.[a-z.]+)\"")).Select(m => m.Groups[1].Value).Distinct()];
        Assert.Contains("file.delete", kinds);
        Assert.Contains("folder.move", kinds);
        static ReduxEntry Of(string kind, string phase, string payload = "{\"path\":\"idea.txt\"}") =>
            ReduxEntry.From(new JournalRecord(1, "prev", DateTimeOffset.UnixEpoch, "ui", kind, phase, "group", payload, null, null));
        Assert.All(kinds, k => Assert.NotEqual(k, Of(k, "start").Kind));
        Assert.All(kinds, k => Assert.True(Of(k, "ok").Repeats, k));
        ReduxEntry deleted = Of("file.delete", "start");
        Assert.Equal(("File deleted", "idea.txt", string.Empty, false), (deleted.Kind, deleted.Path, deleted.Description, deleted.Repeats));
        ReduxEntry moved = Of("file.move", "start", "{\"source\":\"a.txt\",\"destination\":\"b/a.txt\",\"directory\":false}");
        Assert.Equal(("File moved", "b/a.txt", "from a.txt"), (moved.Kind, moved.Path, moved.Description));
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
