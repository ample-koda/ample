using Ample.Core.Abstractions;
using Ample.Serendipity;

namespace Ample.Core.Tests.Serendipity;

/// <summary>The one dialog of the dangerous acts, without its window: when "Do it" is on, the backup, a plan that changed, and what a failure leaves.</summary>
public sealed class DangerousActModelTests
{
    private readonly List<(DangerPlan Plan, string Typed, string Reason)> runs = [];
    private readonly List<string> backups = [];
    private DangerPlan current = new("Drop the line 'mix'", ["one"], "make a backup", "drop mix");
    private string? folder = "/backups";
    private Exception? failure;

    [Fact]
    public async Task Do_it_stays_off_until_the_text_and_the_reason_are_right()
    {
        DangerousActModel model = Model();
        model.Answer("drop mix", "because");
        Assert.False(model.CanRun);   // there is no dry run to accept yet
        await model.PlanAsync();
        Assert.True(model.CanRun);
        model.Answer("drop mi", "because");
        Assert.False(model.CanRun);
        Assert.Contains("drop mix", model.Missing);
        Assert.False(await model.RunAsync());
        model.Answer("drop mix", " ");
        Assert.False(model.CanRun);
        Assert.False(await model.RunAsync());
        Assert.Empty(runs);

        model.Answer("drop mix", " because ");
        Assert.True(await model.RunAsync());
        Assert.Equal((current, "drop mix", "because"), Assert.Single(runs));
        Assert.True(model.Done);
        Assert.False(model.CanRun);   // once
        Assert.False(await model.RunAsync());
        Assert.Single(runs);
    }

    [Fact]
    public async Task An_act_that_is_not_possible_throws_before_a_window_opens()
    {
        DangerousActModel model = new(_ => throw new AmpleException("AMP5241", "no"), RunAsync, Backup, MakeAsync);
        await Assert.ThrowsAsync<AmpleException>(() => model.PlanAsync());
        Assert.Null(model.Plan);
        Assert.False(model.CanRun);
    }

    [Fact]
    public async Task A_plan_that_changed_is_shown_again_and_must_be_accepted_again()
    {
        DangerousActModel model = Model();
        await model.PlanAsync();
        model.Answer("drop mix", "because");
        failure = new AmpleException("AMP5245", "different now");
        current = current with { Impact = ["one", "two"] };
        Assert.False(await model.RunAsync());
        Assert.Equal(["one", "two"], model.Plan!.Impact);
        Assert.Equal(string.Empty, model.Typed);
        Assert.Equal("because", model.Reason);
        Assert.False(model.CanRun);
        Assert.Contains("different now", model.Status);
        failure = null;
        model.Answer("drop mix", "because");
        Assert.True(await model.RunAsync());
        Assert.Equal(["one", "two"], runs[^1].Plan.Impact);
    }

    [Fact]
    public async Task A_failure_is_said_and_the_act_can_be_tried_again()
    {
        DangerousActModel model = Model();
        await model.PlanAsync();
        model.Answer("drop mix", "because");
        failure = new IOException("the disk is full");
        Assert.False(await model.RunAsync());
        Assert.Equal("the disk is full", model.Status);
        Assert.False(model.Busy);
        Assert.False(model.Running);
        Assert.False(model.Done);
        Assert.True(model.CanRun);
    }

    [Fact]
    public async Task A_backup_goes_into_the_chosen_folder_and_the_plan_is_worked_out_again()
    {
        DangerousActModel model = Model();
        await model.PlanAsync();
        model.Answer("drop mix", "because");
        current = current with { BackupSuggestion = "just made" };
        await model.BackUpAsync();
        Assert.Equal(["/backups"], backups);
        Assert.Equal("made it", model.Status);
        Assert.Equal("just made", model.Plan!.BackupSuggestion);
        Assert.Equal("drop mix", model.Typed);
        folder = null;
        await model.PlanAsync();
        Assert.False(model.CanBackUp);
        await model.BackUpAsync();
        Assert.Single(backups);
    }

    [Fact]
    public async Task While_it_runs_nothing_else_can_start_and_the_window_is_told()
    {
        TaskCompletionSource gate = new();
        DangerousActModel model = new(_ => Task.FromResult(current), (_, _, _, _) => gate.Task, Backup, MakeAsync);
        int changed = 0;
        model.Changed += () => changed++;
        await model.PlanAsync();
        model.Answer("drop mix", "because");
        Task<bool> run = model.RunAsync();
        Assert.True(model.Running);
        Assert.False(model.CanRun);
        Assert.False(model.CanBackUp);
        Assert.False(await model.RunAsync());
        int before = changed;
        gate.SetResult();
        Assert.True(await run);
        Assert.False(model.Running);
        Assert.True(changed > before);
    }

    [Fact]
    public void The_window_says_what_happens_with_the_automatic_backup()
    {
        Assert.Null(new DangerBackup("today", "/b", false, false).AutoLine);
        Assert.Equal("A backup into /b is made first.", new DangerBackup("today", "/b", true, false).AutoLine);
        Assert.Contains("not chosen on this computer", new DangerBackup("today", null, false, true).AutoLine);
    }

    private DangerousActModel Model() => new(_ => Task.FromResult(current), RunAsync, Backup, MakeAsync);

    private Task RunAsync(DangerPlan plan, string typed, string reason, CancellationToken stop)
    {
        if (failure is not null) throw failure;
        runs.Add((plan, typed, reason));
        return Task.CompletedTask;
    }

    private DangerBackup Backup() => new("today", folder, false, false);

    private Task<string> MakeAsync(string into, CancellationToken stop)
    {
        backups.Add(into);
        return Task.FromResult("made it");
    }
}
