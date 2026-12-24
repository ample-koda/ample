using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Serendipity;
using Ample.Storage.Backup;
using Ample.Storage.History;

namespace Ample.Core.Tests.Serendipity;

/// <summary>The rules around the acts of the history that need no project: names, the acceptance, unsaved work, drafts, the reload and the backup folder.</summary>
public sealed class HistoryRulesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-rules-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void A_name_is_one_line_that_is_not_taken()
    {
        Assert.Null(HistoryNames.Problem(" mix ", "branch", ["studio"]));
        Assert.Equal("Give the tag a name.", HistoryNames.Problem("  ", "tag", []));
        Assert.Equal("There is already a branch called mix.", HistoryNames.Problem(" mix", "branch", ["mix"]));
        Assert.Null(HistoryNames.Problem("Mix", "branch", ["mix"]));   // names differ by case, as in the history
        Assert.NotNull(HistoryNames.Problem("a\nb", "branch", []));
        Assert.Equal("mix", HistoryNames.Need(" mix ", "branch"));
        Assert.Throws<AmpleException>(() => HistoryNames.Need(null, "branch"));
    }

    [Fact]
    public void The_suggested_branch_is_never_one_that_exists()
    {
        Assert.Equal("garage-3", HistoryNames.NextBranch([Line("studio"), Line("garage")]));
        Assert.Equal("garage-5", HistoryNames.NextBranch([Line("studio"), Line("garage"), Line("garage-4")]));
    }

    [Theory]
    [InlineData("drop mix", "drop mix", "because", true)]
    [InlineData("drop mix", "drop mix ", "because", false)]
    [InlineData("drop mix", "Drop mix", "because", false)]
    [InlineData("drop mix", "", "because", false)]
    [InlineData("drop mix", "drop mix", " \t", false)]
    public void An_act_runs_only_with_the_exact_text_and_a_reason(string acceptance, string typed, string reason, bool runs) =>
        Assert.Equal(runs, DangerAnswer.Problem(acceptance, typed, reason) is null);

    [Fact]
    public void A_plan_is_the_same_only_when_every_part_is()
    {
        DangerPlan plan = new("Drop", ["a", "b"], "make one", "drop mix");
        plan.EnsureSame(new DangerPlan("Drop", ["a", "b"], "make one", "drop mix"));
        DangerPlan[] others =
        [
            plan with { Title = "x" }, plan with { Impact = ["a"] }, plan with { Impact = ["b", "a"] },
            plan with { BackupSuggestion = "x" }, plan with { Acceptance = "x" },
        ];
        foreach (DangerPlan other in others)
        {
            Assert.Equal("AMP5245", Assert.Throws<AmpleException>(() => plan.EnsureSame(other)).DiagnosticCode);
        }
    }

    [Fact]
    public void Unsaved_work_is_every_open_change_and_every_draft_whose_text_is_not_in_its_file()
    {
        Dictionary<string, string> files = new() { ["a"] = "a0", ["b"] = "b1", ["c"] = "c9", ["d"] = "d0" };
        RecoveryDraft Draft(string path, string saved, string text) => new(path, ReduxPatch.Hash(saved), text, DateTimeOffset.UnixEpoch);
        IReadOnlyList<UnsavedItem> found = UnsavedWork.Find(
            ["d"],
            [Draft("a", "a0", "a1"), Draft("b", "b0", "b1"), Draft("c", "c0", "c1"), Draft("d", "d0", "d1"), Draft("gone", "g0", "g1")],
            path => files.GetValueOrDefault(path));
        Assert.Equal(["a", "c", "d", "gone"], found.Select(i => i.Path));   // b is in its file already
        Assert.Equal([false, true, false, true], found.Select(i => i.Conflict));
        Assert.Null(found[2].Draft);   // the open file has the newest text itself
        Assert.Equal("c1", found[1].Draft!.Text);
    }

    [Fact]
    public void The_question_about_unsaved_work_is_the_one_of_the_web()
    {
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "history-model", "unsaved-message.json");
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllText(file));
        Assert.NotEqual(0, cases.RootElement.GetArrayLength());
        foreach (JsonElement one in cases.RootElement.EnumerateArray())
        {
            UnsavedItem[] items = [.. one.GetProperty("paths").EnumerateArray().Select(p => new UnsavedItem(p.GetString()!))];
            string text = one.GetProperty("action").GetString() is { } action ? UnsavedWork.Message(items, action) : UnsavedWork.Message(items);
            Assert.Equal(one.GetProperty("text").GetString(), text);
        }
    }

    [Theory]
    [InlineData("x", "x", false, ReloadStep.Keep)]
    [InlineData("x", "x", true, ReloadStep.MarkSaved)]
    [InlineData("new", "x", false, ReloadStep.Load)]
    [InlineData("new", "x", true, ReloadStep.Load)]
    [InlineData(null, "x", false, ReloadStep.Close)]
    [InlineData(null, "x", true, ReloadStep.Close)]
    public void An_open_file_follows_what_is_on_the_disk(string? disk, string text, bool dirty, ReloadStep step) =>
        Assert.Equal(step, ReloadRules.Decide(disk, text, dirty));

    [Fact]
    public void All_drafts_are_listed_but_not_one_under_the_name_of_another_file()
    {
        RecoveryDrafts drafts = new(folder);
        Assert.Empty(drafts.All());
        Assert.True(drafts.Save("songs/b.amplet", "0", "b", DateTimeOffset.UnixEpoch));
        Assert.True(drafts.Save("a.amplet", "0", "a", DateTimeOffset.UnixEpoch));
        string first = Directory.GetFiles(folder, "*.json")[0];
        File.Copy(first, Path.Combine(folder, "0123.json"));   // the name of a draft is the hash of its path
        File.WriteAllText(Path.Combine(folder, "bad.json"), "{");
        Assert.Equal(["a.amplet", "songs/b.amplet"], drafts.All().Select(d => d.Path));
    }

    [Fact]
    public void The_backup_folder_is_kept_per_project_and_never_inside_it()
    {
        string studio = Path.Combine(folder, "studio"), one = Path.Combine(folder, "one"), target = Path.Combine(folder, "backups");
        BackupFolders mine = new(studio, one);
        Assert.Null(mine.Read());
        mine.Write(target);
        Assert.Equal(target, new BackupFolders(studio, one).Read());
        Assert.Null(new BackupFolders(studio, Path.Combine(folder, "two")).Read());
        mine.Write(Path.Combine(one, "inside"));
        Assert.Null(mine.Read());
        File.WriteAllText(Directory.GetFiles(Path.Combine(studio, "backup-folders"))[0], "not json");
        Assert.Null(mine.Read());
    }

    [Fact]
    public void Prune_works_out_its_plan_once()
    {
        string root = Path.Combine(folder, "p"), target = Path.Combine(folder, "t");
        Directory.CreateDirectory(root);
        global::Ample.Testing.FakeClock clock = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        BackupStore store = new(target, clock);
        for (int i = 0; i < 2; i++)
        {
            File.WriteAllText(Path.Combine(root, "a.amplet"), "text " + i);
            store.Create(root, Guid.NewGuid(), "p");
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        PruneBackupsAct act = new(store, new PruneRules(1, 0));
        Assert.Equal("prune 1 backups", act.Acceptance);
        File.WriteAllText(Path.Combine(root, "a.amplet"), "later");
        store.Create(root, Guid.NewGuid(), "p");
        Assert.Equal("prune 1 backups", act.Acceptance);
    }

    private static LineInfo Line(string name) => new(name, "work", "n", false);
}
