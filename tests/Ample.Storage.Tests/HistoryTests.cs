using Ample.Audio.Random;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.History;

namespace Ample.Core.Tests;

[Trait("Category", "History")]
public sealed class HistoryTests
{
    [Fact]
    public async Task A_new_project_has_studio_and_garage_and_you_work_on_garage_and_checkpoints_only_happen_when_something_changed()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        Assert.Equal("garage", r.History.CurrentLine);
        Assert.Equal(["garage", "studio"], r.History.Lines().Select(l => l.Name));
        Assert.Null(await r.History.CheckpointAsync("nothing"));

        r.Write("song.amplet", "two");
        Assert.True(await r.History.IsDirtyAsync());
        NodeInfo? n = await r.History.CheckpointAsync("changed");
        Assert.NotNull(n);
        Assert.Equal("two", (await r.History.PeekAsync(n.NodeId))["song.amplet"]);
        Assert.Equal(r.History.LineOf("garage").Head, n.NodeId);
        Assert.NotEqual(r.History.LineOf("studio").Head, n.NodeId);
        Assert.False(await r.History.IsDirtyAsync());
        Assert.Equal(["changed", "first snapshot"], r.History.Log("garage").Select(x => x.Message));
    }

    [Fact]
    public async Task Checkpoints_include_editable_text_files()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"), ("notes.txt", "before"));
        r.Write("notes.txt", "recovered notes");

        NodeInfo? checkpoint = await r.History.CheckpointAsync("drafts saved");

        Assert.NotNull(checkpoint);
        Assert.Equal("recovered notes", (await r.History.PeekAsync(checkpoint.NodeId))["notes.txt"]);
    }

    [Fact]
    [Trait("Tracker", "P-09")]
    public async Task Every_save_of_a_tracker_text_comes_back()
    {
        const string Path = "trackers/tune.ampletracker";
        static string Text(int note) => $"tracker 1\npattern 0 \"A\" rows 1 {{\n   0  1 C-{note} 01 v64\n}}\n";
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"), (Path, Text(1)));
        List<(string Node, string Text)> saved = [(r.History.LineOf("garage").Head, Text(1))];
        for (int i = 2; i <= 4; i++)
        {
            r.Write(Path, Text(i));
            Assert.True(await r.History.IsDirtyAsync());
            NodeInfo? node = await r.History.CheckpointAsync("save " + i);
            Assert.NotNull(node);
            saved.Add((node.NodeId, Text(i)));
        }

        foreach ((string node, string text) in saved) Assert.Equal(text, (await r.History.PeekAsync(node))[Path]);
    }

    [Fact]
    public async Task Checkpoints_include_project_modules_and_going_back_restores_them()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"), ("modules/verse.module", "module v1"));
        string first = r.History.LineOf("garage").Head;

        r.Write("modules/verse.module", "module v2");
        Assert.True(await r.History.IsDirtyAsync());
        NodeInfo? moduleOnly = await r.History.CheckpointAsync("module only");
        Assert.NotNull(moduleOnly);
        Assert.Equal("module v2", (await r.History.PeekAsync(moduleOnly.NodeId))["modules/verse.module"]);

        r.Write("song.amplet", "song v2");
        r.Write("modules/verse.module", "module v3");
        NodeInfo? both = await r.History.CheckpointAsync("song and module");
        Assert.NotNull(both);
        IReadOnlyDictionary<string, string> peek = await r.History.PeekAsync(both.NodeId);
        Assert.Equal("song v2", peek["song.amplet"]);
        Assert.Equal("module v3", peek["modules/verse.module"]);

        await r.History.ForkAsync("older", first);
        await r.History.GoAsync("older");
        Assert.Equal("module v1", r.Read("modules/verse.module"));
    }

    [Fact]
    public async Task Going_gives_back_the_automatic_checkpoint_it_made()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"));
        await r.History.ForkAsync("mix");
        r.Write("song.amplet", "song v2");
        NodeInfo? kept = await r.History.GoAsync("mix");
        Assert.Equal(("auto", r.History.LineOf("garage").Head), (kept?.Kind, kept?.NodeId));
        Assert.Null(await r.History.GoAsync("garage"));
    }

    [Fact]
    public async Task A_line_is_dropped_in_one_step_under_the_same_rule_as_the_act()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"));
        await r.History.ForkAsync("idea");
        await r.History.DropLineAsync("idea", "a check");
        Assert.True(r.History.LineOf("idea").Archived);
        foreach ((string name, string code) in new[] { ("studio", "AMP5241"), ("garage", "AMP5242"), ("idea", "AMP5242") })
        {
            Assert.Equal(code, (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.DropLineAsync(name, "a check"))).DiagnosticCode);
            Assert.Equal(code, (await Assert.ThrowsAsync<AmpleException>(async () =>
                await new DropLineAct(r.History, name).DryRunAsync(null!, default))).DiagnosticCode);
        }

        await r.History.RestoreLineAsync("idea", "a check");
        Assert.False(r.History.LineOf("idea").Archived);
    }

    [Fact]
    public async Task Going_back_to_a_revision_without_a_module_never_deletes_the_module()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"));
        string first = r.History.LineOf("garage").Head;
        r.Write("modules/verse.module", "module v1");
        r.Write("song.amplet", "song v2");
        await r.History.CheckpointAsync("song and a new module");

        await r.History.ForkAsync("older", first);
        await r.History.GoAsync("older");

        Assert.Equal("song", r.Read("song.amplet"));
        Assert.Equal("module v1", r.Read("modules/verse.module"));
    }

    [Fact]
    public async Task Go_saves_unsaved_work_first_restores_the_target_and_peek_changes_nothing()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "studio text"));
        r.Write("song.amplet", "garage work");
        r.Write("lyrics/chorus.amplelrc", "la la");
        await r.History.CheckpointAsync("garage state");
        await r.History.ForkAsync("experiment");
        r.Write("song.amplet", "unsaved edit on garage");

        IReadOnlyDictionary<string, string> peek = await r.History.PeekAsync("studio");
        Assert.Equal("studio text", peek["song.amplet"]);
        Assert.Equal("unsaved edit on garage", r.Read("song.amplet"));
        Assert.Equal("garage", r.History.CurrentLine);

        await r.History.GoAsync("studio");
        Assert.Equal("studio", r.History.CurrentLine);
        Assert.Equal("studio text", r.Read("song.amplet"));
        Assert.Null(r.Read("lyrics/chorus.amplelrc"));

        NodeInfo auto = r.History.Log("garage")[0];
        Assert.Equal("auto", auto.Kind);
        Assert.Equal("unsaved edit on garage", (await r.History.PeekAsync(auto.NodeId))["song.amplet"]);

        await r.History.GoAsync("garage");
        Assert.Equal("unsaved edit on garage", r.Read("song.amplet"));
        Assert.Equal("la la", r.Read("lyrics/chorus.amplelrc"));
        Assert.Contains(await r.Journal.ReadAllAsync(), x => x.Kind == "history.go");
    }

    [Fact]
    public async Task Promote_previews_the_changes_replaces_studio_and_keeps_the_old_studio_in_the_history()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        string oldStudio = r.History.LineOf("studio").Head;
        r.Write("song.amplet", "v2");
        r.Write("new.amplet", "added");
        await r.History.CheckpointAsync("work");

        Assert.Equal([new FileChange("new.amplet", "added"), new FileChange("song.amplet", "changed")], r.History.PreviewPromote());
        NodeInfo promoted = await r.History.PromoteAsync();
        Assert.Equal(promoted.NodeId, r.History.LineOf("studio").Head);
        Assert.Equal(oldStudio, promoted.ParentId);
        Assert.Equal("Made garage the main branch", promoted.Message);
        Assert.Equal("v2", (await r.History.PeekAsync("studio"))["song.amplet"]);
        Assert.Empty(r.History.PreviewPromote());
        Assert.Contains(r.History.Log("studio"), n => n.NodeId == oldStudio);
        Assert.Equal("v1", (await r.History.PeekAsync(oldStudio))["song.amplet"]);
    }

    [Fact]
    public async Task Replacing_another_branch_than_studio_says_whose_files_it_got()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "v2");
        await r.History.CheckpointAsync("work");
        Assert.Equal("garage got the files of studio", (await r.History.PromoteAsync("studio", "garage")).Message);
    }

    [Fact]
    public async Task A_switch_that_fails_halfway_puts_back_the_files_it_had_changed_and_stays_on_the_old_line()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"), ("a.txt", "A1"));
        string first = r.History.LineOf("garage").Head;
        r.Write("a.txt", "A2");
        r.Write("blocked/x.txt", "X");
        await r.History.CheckpointAsync("second state");
        await r.History.ForkAsync("older", first);
        await r.History.GoAsync("older");
        Assert.Equal("A1", r.Read("a.txt"));

        // the folder of a file of the second state is now a file that is not tracked, so writing that file fails
        Directory.Delete(Path.Combine(r.Root, "blocked"), true);
        File.WriteAllText(Path.Combine(r.Root, "blocked"), "in the way");

        await Assert.ThrowsAnyAsync<Exception>(async () => await r.History.GoAsync("garage"));

        Assert.Equal("older", r.History.CurrentLine);
        Assert.Equal("A1", r.Read("a.txt"));
        Assert.Equal("song", r.Read("song.amplet"));
        Assert.Equal("in the way", File.ReadAllText(Path.Combine(r.Root, "blocked")));
    }

    [Fact]
    public async Task Promote_while_studio_is_open_saves_its_unsaved_edits_into_its_history_first()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "garage v2");
        await r.History.CheckpointAsync("garage work");
        await r.History.GoAsync("studio");
        Assert.Equal("studio", r.History.CurrentLine);
        r.Write("song.amplet", "unsaved studio edit");
        string oldStudio = r.History.LineOf("studio").Head;

        NodeInfo promoted = await r.History.PromoteAsync();

        Assert.Equal("garage v2", r.Read("song.amplet"));
        NodeInfo saved = r.History.Log("studio").Single(n => n.Kind == "auto");
        Assert.Equal("unsaved studio edit", (await r.History.PeekAsync(saved.NodeId))["song.amplet"]);
        Assert.Equal(oldStudio, saved.ParentId);
        Assert.Equal("Automatic checkpoint before making garage the main branch", saved.Message);
        Assert.Equal(saved.NodeId, promoted.ParentId);
        Assert.Equal(promoted.NodeId, r.History.LineOf("studio").Head);
    }

    [Fact]
    public async Task Promote_while_studio_is_open_and_saved_adds_no_extra_checkpoint()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "garage v2");
        await r.History.CheckpointAsync("garage work");
        await r.History.GoAsync("studio");

        await r.History.PromoteAsync();

        Assert.DoesNotContain(r.History.Log("studio"), n => n.Kind == "auto");
        Assert.Equal("garage v2", r.Read("song.amplet"));
    }

    [Fact]
    public async Task Promote_from_another_open_line_leaves_its_unsaved_edits_alone()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "garage v2");
        await r.History.CheckpointAsync("garage work");
        r.Write("song.amplet", "unsaved garage edit");

        await r.History.PromoteAsync();

        Assert.Equal("garage", r.History.CurrentLine);
        Assert.Equal("unsaved garage edit", r.Read("song.amplet"));
        Assert.DoesNotContain(r.History.Log("studio"), n => n.Kind == "auto");
    }

    [Fact]
    public async Task Tags_are_locked_and_changing_them_is_a_dangerous_act_with_a_tombstone()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        await r.History.TagAsync("release-1", "studio", "first release");
        Assert.Equal("AMP5240", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.TagAsync("release-1", "garage", "again"))).DiagnosticCode);
        Assert.Equal("AMP5243", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.TagAsync("x", "no-such-thing", "r"))).DiagnosticCode);

        r.Write("song.amplet", "v2");
        await r.History.CheckpointAsync("v2");
        RetagAct act = new(r.History, "release-1", "garage");
        Assert.Equal("AMP5232", (await Assert.ThrowsAsync<AmpleException>(async () => await act.RunAsync(r.Journal, r.Context, "user", "yes", "because"))).DiagnosticCode);
        await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "the first release was wrong");
        Assert.Equal(r.History.LineOf("garage").Head, r.History.Tags().Single().NodeId);
        Assert.Equal("tag-changed", r.History.Tombstones().Single().Kind);

        RetagAct remove = new(r.History, "release-1", null);
        await remove.RunAsync(r.Journal, r.Context, "user", remove.Acceptance, "not needed");
        Assert.Empty(r.History.Tags());
    }

    [Fact]
    public async Task Dropping_a_line_follows_the_rules_is_recoverable_and_cannot_touch_studio_or_the_current_line()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        await r.History.ForkAsync("idea");
        Assert.Equal("AMP5241", (await Assert.ThrowsAsync<AmpleException>(async () => await new DropLineAct(r.History, "studio").DryRunAsync(r.Context, CancellationToken.None))).DiagnosticCode);
        Assert.Equal("AMP5242", (await Assert.ThrowsAsync<AmpleException>(async () => await new DropLineAct(r.History, "garage").DryRunAsync(r.Context, CancellationToken.None))).DiagnosticCode);

        DropLineAct act = new(r.History, "idea");
        Assert.Equal("AMP5232", (await Assert.ThrowsAsync<AmpleException>(async () => await act.RunAsync(r.Journal, r.Context, "user", "idea", "x"))).DiagnosticCode);
        await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "an idea that went nowhere");
        Assert.True(r.History.LineOf("idea").Archived);
        Assert.Equal("AMP5242", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.GoAsync("idea"))).DiagnosticCode);

        await r.History.RestoreLineAsync("idea", "I changed my mind");
        Assert.False(r.History.LineOf("idea").Archived);
        Assert.Equal(["line-dropped", "line-restored"], r.History.Tombstones().Select(t => t.Kind));
    }

    [Fact]
    public async Task Cleanup_removes_only_content_that_no_active_line_and_no_tag_can_reach()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "base"));
        await r.History.ForkAsync("experiment");
        await r.History.GoAsync("experiment");
        r.Write("song.amplet", "only on experiment");
        await r.History.CheckpointAsync("experiment work");
        NodeInfo experimentNode = r.History.Log("experiment")[0];
        r.Write("song.amplet", "tagged work");
        NodeInfo tagged = (await r.History.CheckpointAsync("tagged"))!;
        await r.History.TagAsync("keep", tagged.NodeId, "protected");
        r.Write("song.amplet", "orphan work");
        NodeInfo orphan = (await r.History.CheckpointAsync("orphan"))!;
        await r.History.GoAsync("garage");
        r.Write("song.amplet", "garage moves on");
        await r.History.CheckpointAsync("garage work");

        Assert.Empty(r.History.PlanCleanup().Blobs);
        DropLineAct drop = new(r.History, "experiment");
        await drop.RunAsync(r.Journal, r.Context, "user", drop.Acceptance, "done with it");

        CleanupPlan plan = r.History.PlanCleanup();
        Assert.Contains(orphan.NodeId, plan.Nodes);
        Assert.DoesNotContain(tagged.NodeId, plan.Nodes);
        Assert.DoesNotContain(experimentNode.NodeId, plan.Nodes);
        Assert.Single(plan.Blobs);
        Assert.True(plan.Bytes > 0);

        CleanupAct act = new(r.History);
        Assert.Equal("AMP5232", (await Assert.ThrowsAsync<AmpleException>(async () => await act.RunAsync(r.Journal, r.Context, "user", "ok", "r"))).DiagnosticCode);
        await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "reclaim space");

        Assert.Equal("tagged work", (await r.History.PeekAsync("keep"))["song.amplet"]);
        Assert.Equal("base", (await r.History.PeekAsync("studio"))["song.amplet"]);
        Assert.False(r.Bank.DataExists(plan.Blobs[0]));
        Assert.Empty(r.History.PlanCleanup().Nodes);
        Assert.Equal("cleanup", r.History.Tombstones()[^1].Kind);
        Assert.Contains(await r.Journal.ReadAllAsync(), x => x.Kind == "dangerous:history.cleanup" && x.Phase == "tombstone");
    }

    [Fact]
    public async Task Whatever_the_order_of_operations_tagged_history_survives_and_going_never_loses_work()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "start"));
        StableRng rng = new(50);
        List<string> lines = ["garage", "studio"];
        for (int i = 0; i < 60; i++)
        {
            switch (rng.NextUInt(8))
            {
                case 0:
                case 1:
                    r.Write(rng.NextUInt(2) == 0 ? "song.amplet" : "lyrics/l.amplelrc", "text " + i);
                    break;
                case 2:
                    await r.History.CheckpointAsync("cp " + i);
                    break;
                case 3 when lines.Count < 6:
                    string name = "line" + i;
                    await r.History.ForkAsync(name, lines[(int)rng.NextUInt((ulong)lines.Count)]);
                    lines.Add(name);
                    break;
                case 4:
                    string target = lines[(int)rng.NextUInt((ulong)lines.Count)];
                    if (!r.History.LineOf(target).Archived)
                    {
                        bool dirty = await r.History.IsDirtyAsync();
                        string? before = r.Read("song.amplet");
                        await r.History.GoAsync(target);
                        Assert.False(await r.History.IsDirtyAsync());
                        if (dirty)
                        {
                            Assert.Contains(await Task.WhenAll(r.History.Lines().SelectMany(l => r.History.Log(l.Name, 200)).DistinctBy(n => n.NodeId).Select(async n => (await r.History.PeekAsync(n.NodeId)).GetValueOrDefault("song.amplet"))), t => t == before);
                        }
                    }

                    break;
                case 5:
                    string tagName = "tag" + i;
                    await r.History.TagAsync(tagName, lines[(int)rng.NextUInt((ulong)lines.Count)], "random");
                    break;
                case 6 when lines.Count > 2:
                    string drop = lines[2 + (int)rng.NextUInt((ulong)lines.Count - 2)];
                    if (r.History.CurrentLine != drop && !r.History.LineOf(drop).Archived)
                    {
                        DropLineAct act = new(r.History, drop);
                        await act.RunAsync(r.Journal, r.Context, "user", act.Acceptance, "random");
                    }

                    break;
                default:
                    CleanupAct cleanup = new(r.History);
                    await cleanup.RunAsync(r.Journal, r.Context, "user", cleanup.Acceptance, "random");
                    break;
            }

            foreach ((string tag, string nodeId, _) in r.History.Tags())
            {
                for (string? id = nodeId; id is not null; id = r.History.Node(id).ParentId)
                {
                    Assert.All(r.History.Node(id).Files.Values, b => Assert.True(r.Bank.DataExists(b), $"after step {i}: content of a node reachable from tag {tag} is gone"));
                }
            }
        }
    }

    [Fact]
    public async Task A_name_that_is_both_a_line_and_a_tag_is_not_guessed_and_can_be_qualified()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"), ("a.txt", "A1"));
        string first = r.History.LineOf("garage").Head;
        r.Write("a.txt", "A2");
        NodeInfo second = (await r.History.CheckpointAsync("second state"))!;
        await r.History.ForkAsync("x", first);
        await r.History.TagAsync("x", second.NodeId, "the second state");

        AmpleException ambiguous = Assert.Throws<AmpleException>(() => r.History.Resolve("x"));
        Assert.Equal("AMP5243", ambiguous.DiagnosticCode);
        Assert.Contains("line:x", ambiguous.Message);
        Assert.Equal(first, r.History.Resolve("line:x").NodeId);
        Assert.Equal(second.NodeId, r.History.Resolve("tag:x").NodeId);
        Assert.Equal(first, r.History.Resolve(first).NodeId);
        Assert.Equal("AMP5243", Assert.Throws<AmpleException>(() => r.History.Resolve("tag:nothing")).DiagnosticCode);
        Assert.Equal("AMP5243", Assert.Throws<AmpleException>(() => r.History.Resolve("line:nothing")).DiagnosticCode);
    }

    [Fact]
    public async Task A_line_and_a_tag_with_the_same_name_at_the_same_revision_resolve_to_it()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "song"));
        string head = r.History.LineOf("garage").Head;
        await r.History.ForkAsync("same", head);
        await r.History.TagAsync("same", head, "here");

        Assert.Equal(head, r.History.Resolve("same").NodeId);
    }

    [Fact]
    public async Task Promote_with_the_revision_that_was_shown_makes_it_the_main_branch()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "garage v2");
        await r.History.CheckpointAsync("garage work");
        string shown = r.History.LineOf("garage").Head;

        NodeInfo promoted = await r.History.PromoteAsync(expectedHead: shown);

        Assert.Equal(promoted.NodeId, r.History.LineOf("studio").Head);
        Assert.Equal("garage v2", (await r.History.PeekAsync("studio"))["song.amplet"]);
    }

    [Fact]
    public async Task Promote_names_the_work_that_only_the_replaced_line_has_and_not_what_an_earlier_promote_brought()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "garage v2");
        await r.History.CheckpointAsync("garage work");
        Assert.Empty(r.History.OnlyOnPromoted());
        await r.History.PromoteAsync();
        r.Write("song.amplet", "garage v3");
        await r.History.CheckpointAsync("more garage work");
        Assert.Empty(r.History.OnlyOnPromoted());   // studio has a revision of its own (the promote), and no work of its own

        await r.History.GoAsync("studio");
        r.Write("song.amplet", "better snare");
        await r.History.CheckpointAsync("better snare");
        r.Write("song.amplet", "better snare and hat");
        await r.History.CheckpointAsync("better hat");
        Assert.Equal(["better hat", "better snare"], r.History.OnlyOnPromoted().Select(n => n.Message));

        await r.History.PromoteAsync();
        Assert.Empty(r.History.OnlyOnPromoted());
    }

    [Fact]
    public async Task Promote_refuses_a_dropped_line_and_makes_nothing_when_both_hold_the_same_files()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        string studio = r.History.LineOf("studio").Head;
        Assert.Equal(studio, (await r.History.PromoteAsync()).NodeId);
        Assert.Single(r.History.AllNodes());

        r.Write("song.amplet", "v2");
        await r.History.CheckpointAsync("garage work");
        await r.History.GoAsync("studio");
        DropLineAct drop = new(r.History, "garage");
        await drop.RunAsync(r.Journal, r.Context, "user", drop.Acceptance, "not needed");
        Assert.Equal("AMP5242", Assert.Throws<AmpleException>(() => r.History.PreviewPromote()).DiagnosticCode);
        Assert.Equal("AMP5242", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.PromoteAsync())).DiagnosticCode);
        Assert.Equal(studio, r.History.LineOf("studio").Head);
    }

    [Fact]
    public async Task Dropping_a_line_counts_only_the_revisions_that_nothing_else_reaches()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "v2");
        await r.History.CheckpointAsync("garage work");
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        foreach (string text in new[] { "a", "b", "c" })
        {
            r.Write("song.amplet", text);
            await r.History.CheckpointAsync(text);
        }

        await r.History.GoAsync("garage");
        DryRunResult plan = await new DropLineAct(r.History, "idea").DryRunAsync(r.Context, CancellationToken.None);
        Assert.StartsWith("3 ", plan.Impact[1], StringComparison.Ordinal);
        await r.History.TagAsync("keep", r.History.Log("idea")[1].NodeId, "x");
        plan = await new DropLineAct(r.History, "idea").DryRunAsync(r.Context, CancellationToken.None);
        Assert.StartsWith("1 ", plan.Impact[1], StringComparison.Ordinal);   // the tag keeps the two before it
    }

    [Fact]
    public async Task Promote_refuses_when_the_branch_has_a_newer_revision_than_the_one_that_was_shown()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "garage v2");
        await r.History.CheckpointAsync("garage work");
        string shown = r.History.LineOf("garage").Head;
        string studioBefore = r.History.LineOf("studio").Head;
        r.Write("song.amplet", "garage v3");
        await r.History.CheckpointAsync("arrived after the preview");

        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(async () => await r.History.PromoteAsync(expectedHead: shown));

        Assert.Equal("AMP5244", refused.DiagnosticCode);
        Assert.Equal(studioBefore, r.History.LineOf("studio").Head);
    }

    [Fact]
    public async Task Promote_without_an_expected_revision_still_takes_the_tip_of_the_branch()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "v1"));
        r.Write("song.amplet", "garage v2");
        await r.History.CheckpointAsync("garage work");

        NodeInfo promoted = await r.History.PromoteAsync();

        Assert.Equal(promoted.NodeId, r.History.LineOf("studio").Head);
    }

    [Fact]
    public async Task The_look_for_changes_reads_a_file_that_another_program_has_open_and_a_checkpoint_does_not()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("a.amplet", "a1"));
        r.Write("a.amplet", "a2");
        using FileStream writer = new(Path.Combine(r.Root, "a.amplet"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        Assert.Equal(["a.amplet changed"], (await r.History.WorkingChangesAsync()).Select(c => $"{c.Path} {c.Change}"));
        Assert.True(await r.History.IsDirtyAsync());
        if (OperatingSystem.IsWindows()) await Assert.ThrowsAsync<IOException>(async () => await r.History.CheckpointAsync("half written"));
    }

    [Fact]
    public async Task A_checkpoint_of_some_files_leaves_the_others_changed()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("a.amplet", "a1"), ("b.amplet", "b1"), ("c.amplet", "c1"));
        r.Write("a.amplet", "a2");
        r.Write("b.amplet", "b2");
        r.Write("new.amplet", "n");
        File.Delete(Path.Combine(r.Root, "c.amplet"));
        NodeInfo? made = await r.History.CheckpointAsync("half", ["a.amplet", "c.amplet", "../outside.amplet", "not there.amplet"]);
        Assert.NotNull(made);
        IReadOnlyDictionary<string, string> kept = await r.History.PeekAsync(made.NodeId);
        Assert.Equal(["a.amplet=a2", "b.amplet=b1"], kept.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}={f.Value}"));
        Assert.Equal(["b.amplet changed", "new.amplet added"], (await r.History.WorkingChangesAsync()).Select(c => $"{c.Path} {c.Change}"));
        Assert.Null(await r.History.CheckpointAsync("nothing", ["a.amplet"]));
        Assert.Equal(made.NodeId, r.History.LineOf("garage").Head);
    }

    [Fact]
    public async Task A_module_that_a_branch_removed_does_not_come_back_when_you_switch_to_it()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("part.module", "module"));
        await r.History.ForkAsync("sketch");
        await r.History.GoAsync("sketch");
        File.Delete(Path.Combine(r.Root, "part.module"));
        await r.History.CheckpointAsync("without the module");
        await r.History.GoAsync("garage");
        Assert.Equal("module", r.Read("part.module"));

        await r.History.GoAsync("sketch");

        Assert.Null(r.Read("part.module"));
    }

    [Fact]
    public async Task A_module_made_on_one_branch_does_not_go_along_to_another_that_keeps_modules()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("part.module", "module"));
        await r.History.ForkAsync("sketch");
        r.Write("extra.module", "of garage");   // not in a checkpoint yet: the go makes one first
        int sketch = r.History.Log("sketch").Count;

        await r.History.GoAsync("sketch");

        Assert.Null(r.Read("extra.module"));
        Assert.Equal("module", r.Read("part.module"));
        Assert.False(await r.History.IsDirtyAsync());
        Assert.Equal(sketch, r.History.Log("sketch").Count);
        await r.History.GoAsync("garage");
        Assert.Equal("of garage", r.Read("extra.module"));
    }

    // a restore does not make a branch forget a module it held: a branch from the state with the module takes it back, and it does not go along to the first one
    [Fact]
    public async Task A_module_made_and_removed_before_a_restore_does_not_go_back_along()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("part.module", "module"));
        string before = (await r.History.CheckpointAsync("w"))?.NodeId ?? r.History.Log("garage")[0].NodeId;
        r.Write("extra.module", "made");
        string with = (await r.History.CheckpointAsync("made"))!.NodeId;
        File.Delete(Path.Combine(r.Root, "extra.module"));
        await r.History.CheckpointAsync("removed");
        await r.History.RestoreRevisionAsync(before);
        await r.History.ForkAsync("sketch", with);

        await r.History.GoAsync("sketch");
        Assert.Equal("made", r.Read("extra.module"));
        await r.History.GoAsync("garage");

        Assert.Null(r.Read("extra.module"));
        Assert.Equal("module", r.Read("part.module"));
    }

    [Fact]
    public async Task A_module_that_a_branch_never_knew_stays_when_you_switch_to_it()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.History.ForkAsync("sketch");
        r.Write("part.module", "module");
        await r.History.CheckpointAsync("a module after the fork");

        await r.History.GoAsync("sketch");

        Assert.Equal("module", r.Read("part.module"));
    }

    [Fact]
    public async Task An_older_revision_comes_back_as_a_new_checkpoint_and_nothing_is_lost()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"), ("old.amplet", "old"));
        string first = r.History.LineOf("garage").Head;
        r.Write("song.amplet", "two");
        r.Write("later.amplet", "later");
        r.Write("part.module", "module");
        File.Delete(Path.Combine(r.Root, "old.amplet"));
        NodeInfo second = (await r.History.CheckpointAsync("second"))!;
        r.Write("song.amplet", "not in a checkpoint");

        NodeInfo? made = await r.History.RestoreRevisionAsync(first);

        Assert.NotNull(made);
        Assert.Equal("garage", r.History.CurrentLine);
        Assert.Equal(("one", "old", null), (r.Read("song.amplet"), r.Read("old.amplet"), r.Read("later.amplet")));
        Assert.Equal("module", r.Read("part.module"));   // a module is never deleted by going back
        Assert.False(await r.History.IsDirtyAsync());
        IReadOnlyList<NodeInfo> log = r.History.Log("garage");
        Assert.Equal(["checkpoint", "auto", "checkpoint", "start"], log.Select(n => n.Kind));
        Assert.Equal(made.NodeId, log[0].NodeId);
        Assert.Equal("Restored: " + log[3].Message, log[0].Message);
        Assert.Equal("not in a checkpoint", (await r.History.PeekAsync(log[1].NodeId))["song.amplet"]);
        Assert.Equal(second.NodeId, log[2].NodeId);
        Assert.Null(await r.History.RestoreRevisionAsync(first));   // the files are the same already
        Assert.Equal(4, r.History.Log("garage").Count);
    }

    [Fact]
    public async Task A_branch_gets_another_name_with_its_checkpoints_and_stays_the_open_one()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await r.History.ForkAsync("idea");
        await r.History.ForkAsync("other");
        await r.History.GoAsync("idea");
        r.Write("song.amplet", "two");
        string head = (await r.History.CheckpointAsync("second"))!.NodeId;
        Assert.Equal(head, (await r.History.RenameLineAsync("idea", "bridge")).Head);
        Assert.Equal("bridge", r.History.CurrentLine);
        Assert.Equal(["bridge", "garage", "other", "studio"], r.History.Lines().Select(l => l.Name));
        await r.History.RenameLineAsync("other", "third");
        Assert.Equal("bridge", r.History.CurrentLine);   // another branch than the open one
        foreach ((string from, string to) in new[] { ("bridge", "garage"), ("garage", "x"), ("studio", "x") })
        {
            Assert.Equal("AMP5241", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.RenameLineAsync(from, to))).DiagnosticCode);
        }

        Assert.Equal("AMP5243", (await Assert.ThrowsAsync<AmpleException>(async () => await r.History.RenameLineAsync("nope", "x"))).DiagnosticCode);
        Assert.Equal(["bridge", "garage", "studio", "third"], r.History.Lines().Select(l => l.Name));
    }

    // Pins: on a disk that takes Song.amplet and song.amplet for one file (Windows, macOS), going to a branch that holds the file under the other name wrote the file and
    // then deleted "the other name", which was the file it had just written: the song was gone from the folder
    [Fact]
    public async Task Going_to_a_branch_that_holds_a_file_under_a_name_in_another_case_leaves_the_file()
    {
        using HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "of garage"));
        await r.History.CheckpointAsync("start");
        await r.History.ForkAsync("idea");
        await r.History.GoAsync("idea");
        File.Delete(Path.Combine(r.Root, "song.amplet"));
        r.Write("Song.amplet", "of idea");
        await r.History.CheckpointAsync("other case");
        string[] Songs() => [.. Directory.GetFiles(r.Root, "*.amplet").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];
        Assert.Equal(["Song.amplet"], Songs());

        await r.History.GoAsync("garage");
        Assert.Equal(["song.amplet"], Songs());
        Assert.Equal("of garage", r.Read("song.amplet"));
        Assert.False(await r.History.IsDirtyAsync());

        await r.History.GoAsync("idea");
        Assert.Equal(["Song.amplet"], Songs());
        Assert.Equal("of idea", r.Read("Song.amplet"));
        Assert.False(await r.History.IsDirtyAsync());
    }
}
