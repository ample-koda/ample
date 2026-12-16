using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>The look of the editors' buttons in the project settings (<c>settings.look</c>).</summary>
public sealed class EditorLookTests
{
    private static ProjectManifest With(ProjectSettings settings) => new(Guid.Empty, "p", DateTimeOffset.UnixEpoch, 1, 0, settings);

    [Fact]
    public void The_default_is_left_out_of_the_file_and_reads_back_as_the_default()
    {
        string json = ProjectFile.Serialize(With(ProjectSettings.Default));
        Assert.DoesNotContain("\"look\"", json, StringComparison.Ordinal);
        Assert.Equal(json, ProjectFile.Serialize(With(ProjectSettings.Default with { Look = ProjectLooks.Default })));   // writing the default equals leaving it out
        Assert.Equal(ProjectLooks.Default, ProjectFile.Parse(json).Settings.Look);
    }

    [Fact]
    public void Metal_is_written_and_read_back()
    {
        string json = ProjectFile.Serialize(With(ProjectSettings.Default with { Look = ProjectLooks.Metal }));
        Assert.Contains("\"look\": \"metal\"", json, StringComparison.Ordinal);
        Assert.Equal(ProjectLooks.Metal, ProjectFile.Parse(json).Settings.Look);
    }

    [Fact]
    public void An_unknown_look_in_the_file_reads_as_the_default()
    {
        string json = ProjectFile.Serialize(With(ProjectSettings.Default with { Look = ProjectLooks.Metal })).Replace("\"metal\"", "\"chrome\"", StringComparison.Ordinal);
        Assert.Equal(ProjectLooks.Default, ProjectFile.Parse(json).Settings.Look);
    }

    [Fact]
    public void The_settings_form_takes_a_known_look_and_refuses_another()
    {
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(ProjectSettings.Default);
        Assert.Equal(ProjectLooks.Default, form.Look);
        (ProjectSettings? metal, string? none) = ProjectSettingsRules.Apply(ProjectSettings.Default, form with { Look = ProjectLooks.Metal });
        Assert.Null(none);
        Assert.Equal(ProjectLooks.Metal, metal!.Look);
        (ProjectSettings? refused, string? error) = ProjectSettingsRules.Apply(ProjectSettings.Default, form with { Look = "chrome" });
        Assert.Null(refused);
        Assert.Contains("metal", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_looks_make_a_style_for_buttons_and_toggle_buttons()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { Check(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);

        static void Check()
        {
            foreach (string look in ProjectLooks.All)
            {
                System.Windows.Controls.Border host = new();
                EditorButtons.Apply(host, look);
                Assert.IsType<System.Windows.Style>(host.Resources[typeof(System.Windows.Controls.Button)]);
                Assert.IsType<System.Windows.Style>(host.Resources[typeof(System.Windows.Controls.Primitives.ToggleButton)]);
                Assert.NotNull(EditorButtons.Primary(look));
                foreach (System.Windows.Controls.Control c in new System.Windows.Controls.Control[]
                    { new System.Windows.Controls.Button { Content = "x" }, new System.Windows.Controls.Primitives.ToggleButton { Content = "x", IsChecked = true } })
                {
                    c.Style = (System.Windows.Style)host.Resources[c.GetType()];
                    c.Measure(new System.Windows.Size(200, 50));   // the template is made and laid out: a bad template part throws here
                    Assert.True(c.DesiredSize.Height > 0);
                }

                System.Windows.Controls.Primitives.ToggleButton key = new() { Content = "auto", IsChecked = true };
                System.Windows.Controls.Border strip = EditorButtons.Strip([key]);
                strip.Measure(new System.Windows.Size(300, 50));
                Assert.InRange(strip.DesiredSize.Height, 10, 30);   // compact: no 40 px keys
                System.Windows.Controls.Primitives.ToggleButton power = EditorButtons.Power();
                power.IsChecked = true;
                power.Measure(new System.Windows.Size(50, 50));
                Assert.Equal(22, power.DesiredSize.Height, 1);
            }
        }
    }
}
