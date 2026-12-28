using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>M2: the project settings form follows the limits of the server and keeps what it does not ask.</summary>
public sealed class ProjectSettingsRulesTests
{
    private static readonly ProjectSettings Start = ProjectSettings.Default with { BuildParallelism = 3 };

    [Fact]
    public void The_form_shows_the_defaults_and_reads_back_to_the_same_settings()
    {
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(Start);
        Assert.Equal(("10", "90", "365", string.Empty, string.Empty), (form.BudgetGb, form.FullDetailDays, form.ThinnedDays, form.ArchivedLeafDays, form.DefaultEngine));
        (ProjectSettings? settings, string? error) = ProjectSettingsRules.Apply(Start, form);
        Assert.Null(error);
        Assert.Equal(Start.BlackBox, settings!.BlackBox);
        Assert.Equal(3, settings.BuildParallelism);   // what the form does not ask stays
    }

    [Theory]
    [InlineData(1_572_864_000L)]
    [InlineData(3L * 1024 * 1024)]
    [InlineData(123_456_789_012L)]
    public void A_budget_that_is_left_as_it_is_keeps_its_bytes(long bytes)
    {
        ProjectSettings old = Start with { BlackBox = Start.BlackBox with { BudgetBytes = bytes } };
        (ProjectSettings? settings, string? error) = ProjectSettingsRules.Apply(old, ProjectSettingsRules.ToForm(old));
        Assert.Null(error);
        Assert.Equal(bytes, settings!.BlackBox.BudgetBytes);
    }

    [Fact]
    public void A_change_reaches_the_settings_and_an_empty_leaf_or_engine_clears_them()
    {
        (ProjectSettings? settings, _) = ProjectSettingsRules.Apply(Start, new ProjectSettingsForm("2,5", "30", "60", "120", "ace-step"));
        Assert.Equal((long)(2.5 * 1024 * 1024 * 1024), settings!.BlackBox.BudgetBytes);
        Assert.Equal((30, 60, 120, "ace-step"), (settings.BlackBox.FullDetailDays, settings.BlackBox.ThinnedDays, settings.Cleanup.ArchivedLeafDays, settings.DefaultEngine));
        (ProjectSettings? cleared, _) = ProjectSettingsRules.Apply(settings, new ProjectSettingsForm("2,5", "30", "60", "", ""));
        Assert.Null(cleared!.Cleanup.ArchivedLeafDays);
        Assert.Null(cleared.DefaultEngine);
    }

    [Theory]
    [InlineData("0", "90", "365", "", "")]
    [InlineData("x", "90", "365", "", "")]
    [InlineData("10", "0", "365", "", "")]
    [InlineData("10", "90", "30", "", "")]
    [InlineData("10", "90", "365", "0", "")]
    [InlineData("10", "90", "365", "", "bad name!")]
    [InlineData("10", "-1", "365", "", "")]
    public void A_value_the_server_would_refuse_is_refused_with_a_reason(string budget, string full, string thinned, string leaf, string engine)
    {
        (ProjectSettings? settings, string? error) = ProjectSettingsRules.Apply(Start, new ProjectSettingsForm(budget, full, thinned, leaf, engine));
        Assert.Null(settings);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
