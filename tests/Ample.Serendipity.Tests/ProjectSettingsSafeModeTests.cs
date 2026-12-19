using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>The Safe mode check box of the project settings window: the form rules (no window).</summary>
public sealed class ProjectSettingsSafeModeTests
{
    [Fact]
    public void The_form_shows_the_default_as_off_and_round_trips_the_option()
    {
        ProjectSettings start = ProjectSettings.Default;
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(start);
        Assert.False(form.SafePluginMode);
        (ProjectSettings? on, string? error) = ProjectSettingsRules.Apply(start, form with { SafePluginMode = true });
        Assert.Null(error);
        Assert.True(on!.SafePluginMode);
        Assert.True(ProjectSettingsRules.ToForm(on).SafePluginMode);
        (ProjectSettings? off, _) = ProjectSettingsRules.Apply(on, ProjectSettingsRules.ToForm(on) with { SafePluginMode = false });
        Assert.False(off!.SafePluginMode);
    }

    [Fact]
    public void A_form_that_does_not_ask_leaves_the_option_as_it_was()
    {
        ProjectSettings safe = ProjectSettings.Default with { SafePluginMode = true };
        (ProjectSettings? kept, _) = ProjectSettingsRules.Apply(safe, ProjectSettingsRules.ToForm(safe) with { SafePluginMode = null });
        Assert.True(kept!.SafePluginMode);
    }

    [Fact]
    public void The_note_under_the_option_is_the_agreed_text()
    {
        Assert.Equal("Safe mode keeps a fixed, longer buffer for live plugins. Without it the buffer is short and grows after a dropout.", PluginSafeModeText.Note);
    }
}
