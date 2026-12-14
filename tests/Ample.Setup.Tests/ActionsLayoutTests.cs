using System.Drawing;

namespace Ample.Setup.Tests;

public class ActionsLayoutTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_tray_hub_line_the_switch_and_the_restart_note_never_overlap(bool bothStudios)
    {
        Rectangle hub = ActionsLayout.StartHub(bothStudios);
        Rectangle tray = ActionsLayout.TrayAtLogin(bothStudios);
        Rectangle note = ActionsLayout.RestartNote();
        Assert.False(hub.IntersectsWith(tray));
        Assert.False(hub.IntersectsWith(note));
        Assert.False(tray.IntersectsWith(note));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Everything_stays_on_the_page(bool bothStudios)
    {
        Rectangle page = new(0, 0, ActionsLayout.PageWidth, ActionsLayout.PageHeight);
        foreach (Rectangle r in new[] { ActionsLayout.StartHub(bothStudios), ActionsLayout.TrayAtLogin(bothStudios), ActionsLayout.RestartNote() })
            Assert.True(page.Contains(r), r.ToString());
    }

    // #2562: every combination of what is installed, with every warning the page shows for it (ActionsLayout.Shown is what Wizard.BuildActions adds)
    [Fact]
    public void Every_setup_shows_its_controls_without_overlap_and_on_the_page()
    {
        Rectangle page = new(0, 0, ActionsLayout.PageWidth, ActionsLayout.PageHeight);
        List<string> wrong = [];
        foreach (bool both in new[] { false, true })
        foreach (bool web in new[] { false, true })
        foreach (bool hub in new[] { false, true })
        foreach (bool native in new[] { false, true })
        foreach (bool runtime in new[] { false, true })
        {
            List<KeyValuePair<string, Rectangle>> shown = ActionsLayout.Shown(both, web, hub, native, runtime);
            string setup = $"both={both} web={web} hub={hub} native={native} runtime={runtime}";
            for (int i = 0; i < shown.Count; i++)
            {
                if (!page.Contains(shown[i].Value)) wrong.Add($"{setup}: {shown[i].Key} leaves the page");
                for (int j = i + 1; j < shown.Count; j++)
                {
                    if (shown[i].Value.IntersectsWith(shown[j].Value)) wrong.Add($"{setup}: {shown[i].Key} covers {shown[j].Key}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // #2562: the lines are AutoSize and the rows are RowHeight apart. The setup is not DPI-aware (no manifest, no SetProcessDPIAware or SetHighDpiMode), so Windows
    // scales the whole window as a picture and a line keeps its 96-dpi height. If the setup ever becomes DPI-aware, lay the rows out from measured heights first.
    [Fact]
    public void The_setup_is_not_dpi_aware_so_its_rows_keep_their_height()
    {
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Setup");
        string project = File.ReadAllText(Path.Combine(folder, "Ample.Setup.csproj"));
        string code = string.Join("\n", Directory.GetFiles(folder, "*.cs").Select(File.ReadAllText));
        Assert.DoesNotContain("ApplicationManifest", project, StringComparison.Ordinal);
        Assert.DoesNotContain("ApplicationHighDpiMode", project, StringComparison.Ordinal);
        Assert.DoesNotContain("SetProcessDPIAware", code, StringComparison.Ordinal);
        Assert.DoesNotContain("SetHighDpiMode", code, StringComparison.Ordinal);
        Assert.DoesNotContain("AutoScaleMode", code, StringComparison.Ordinal);
    }
}
