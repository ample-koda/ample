using Ample.Core.Abstractions;
using Ample.Serendipity;

namespace Ample.Core.Tests.Serendipity;

/// <summary>The steps of the wizard that turns source control on.</summary>
public sealed class SourceControlWizardModelTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "songs", "one");
    private readonly AmpleSourceControl ample = new();
    private readonly FakeSourceControl fake = new();
    private readonly List<SourceControlSetup> turnedOn = [];
    private readonly List<ISourceControlProvider> planned = [];
    private SourceControlPlan plan = new(["song.amplet", "notes.txt"], ["Samples"], "garage", [], 0);
    private Func<Action<string>?, CancellationToken, Task> work = (_, _) => Task.CompletedTask;

    [Fact]
    public async Task Nothing_changes_before_the_last_button_and_the_choices_arrive_there()
    {
        SourceControlWizardModel model = Make(new(true, null, false), ample);
        await model.TurnOnAsync();   // not on this step
        model.Back();
        Assert.Equal(SourceControlStep.System, model.Step);
        await model.NextAsync();
        Assert.Equal(SourceControlStep.Project, model.Step);
        Assert.Contains("no history yet", model.AboutHistory());
        Assert.Contains("2 files", model.AboutHistory());

        model.FirstCheckpoint = "  ";
        await model.NextAsync();
        Assert.Equal((SourceControlStep.Project, "Give the first checkpoint a name."), (model.Step, model.Problem));
        model.FirstCheckpoint = " Before the mix ";
        await model.NextAsync();
        Assert.Equal((SourceControlStep.Preferences, null), (model.Step, model.Problem));

        model.Preferences = new(false, Path.Combine(Root, "backups"), true);
        await model.NextAsync();
        Assert.Contains("inside the project", model.Problem);
        Assert.Equal(SourceControlStep.Preferences, model.Step);
        string backups = Path.Combine(Path.GetTempPath(), "backups");
        model.Preferences = model.Preferences with { BackupFolder = backups + " " };
        await model.NextAsync();
        Assert.Equal(SourceControlStep.Summary, model.Step);
        IReadOnlyList<string> summary = model.Summary();
        Assert.Contains(summary, l => l.Contains("AMPLE history, for the project \"one\"", StringComparison.Ordinal));
        Assert.Contains("Name of the first checkpoint: Before the mix", summary);
        Assert.Contains("Backup folder: " + backups, summary);
        Assert.Contains("New projects start with source control on.", summary);
        await model.NextAsync();   // there is no next
        Assert.Empty(turnedOn);

        await model.TurnOnAsync();
        Assert.True(model.Done);
        Assert.Equal(new SourceControlSetup(ample, "Before the mix", false, backups, true), Assert.Single(turnedOn));
        await model.TurnOnAsync();
        Assert.Single(turnedOn);
    }

    [Fact]
    public async Task A_history_that_is_there_is_named_and_no_first_checkpoint_is_asked()
    {
        plan = plan with { Branches = ["garage", "studio"], Revisions = 23 };
        SourceControlWizardModel model = Make(new(true, null, true), ample);
        model.FirstCheckpoint = string.Empty;
        await model.NextAsync();
        Assert.Equal(
            "This project has a history already: 23 checkpoints, branches garage and studio. It is kept and you go on from there, on the branch garage.", model.AboutHistory());
        await model.NextAsync();
        await model.NextAsync();
        Assert.DoesNotContain(model.Summary(), l => l.StartsWith("Name of the first", StringComparison.Ordinal));
        Assert.Null(model.Setup().NewProjects);   // it was on already: nothing to write
        Assert.Null(model.Setup().BackupFolder);
    }

    [Fact]
    public async Task Another_system_can_be_chosen_and_the_project_is_looked_at_again()
    {
        SourceControlWizardModel model = Make(new(true, null, false), ample, fake);
        await model.NextAsync();
        model.Back();
        model.Provider = fake;
        Assert.Null(model.Planned);
        fake.Why = "the program is missing";
        await model.NextAsync();
        Assert.Equal((SourceControlStep.System, "the program is missing"), (model.Step, model.Problem));
        fake.Why = null;
        await model.NextAsync();
        Assert.Equal(new ISourceControlProvider[] { ample, fake }, planned);
        await model.NextAsync();
        await model.NextAsync();
        await model.TurnOnAsync();
        Assert.Same(fake, Assert.Single(turnedOn).Provider);
    }

    [Fact]
    public async Task A_failure_stays_in_the_wizard_and_a_second_try_can_succeed()
    {
        SourceControlWizardModel model = await LastStepAsync();
        work = (_, _) => throw new AmpleException("AMP5201", "another program has this project open");
        await model.TurnOnAsync();
        Assert.False(model.Done);
        Assert.False(model.Busy);
        Assert.Contains("another program", model.Problem);
        Assert.Equal(SourceControlStep.Summary, model.Step);
        work = (_, _) => Task.CompletedTask;
        await model.TurnOnAsync();
        Assert.True(model.Done);
        Assert.Null(model.Problem);
    }

    [Fact]
    public async Task While_it_works_only_cancel_does_something()
    {
        SourceControlWizardModel model = await LastStepAsync();
        TaskCompletionSource going = new();
        work = async (report, stop) =>
        {
            report!("Making the history ready…");
            await going.Task.WaitAsync(stop);
        };
        Task running = model.TurnOnAsync();
        Assert.True(model.Busy);
        Assert.Equal("Making the history ready…", model.Progress);
        model.Back();
        model.Provider = fake;
        await model.TurnOnAsync();
        Assert.Equal(SourceControlStep.Summary, model.Step);
        Assert.Same(ample, model.Provider);
        Assert.Single(turnedOn);
        model.Cancel();
        await running;
        Assert.False(model.Busy);
        Assert.False(model.Done);
        Assert.Equal("Stopped. Source control is off.", model.Problem);
        Assert.Null(model.Progress);
    }

    private async Task<SourceControlWizardModel> LastStepAsync()
    {
        SourceControlWizardModel model = Make(new(true, null, false), ample);
        for (int i = 0; i < 3; i++) await model.NextAsync();
        Assert.Equal(SourceControlStep.Summary, model.Step);
        return model;
    }

    private SourceControlWizardModel Make(SourceControlPreferences start, params ISourceControlProvider[] systems) => new(systems, start, Root)
    {
        Unavailable = p => p == fake ? fake.Why : null,
        Plan = (p, _) =>
        {
            planned.Add(p);
            return Task.FromResult(plan);
        },
        TurnOn = (setup, report, stop) =>
        {
            turnedOn.Add(setup);
            return work(report, stop);
        },
    };
}
