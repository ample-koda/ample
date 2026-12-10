using System.IO;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The component menus of the board: the versions of an instance, the migration preview (impact first) and the internal graph of an Audio instance.</summary>
public sealed class ComponentMenusTests
{
    private static string DemoFolder()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "demo-projects", "components"))) dir = Path.GetDirectoryName(dir);
        return dir is null ? throw new DirectoryNotFoundException("demo-projects/components") : Path.Combine(dir, "demo-projects", "components");
    }

    private static SpecData Spec() => SpecRoot.At(Path.GetFullPath(Path.Combine(DemoFolder(), "..", ".."))).LoadSpecData();

    [Fact]
    public void An_instance_knows_its_versions_and_the_one_it_uses()
    {
        string root = DemoFolder();
        string text = File.ReadAllText(Path.Combine(root, "03-versions.amplet"));
        SpecData spec = Spec();
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock());
        ComponentFamilyOf family = ComponentMenus.FamilyOf(modules, text, spec, "oldWay")!;
        Assert.Equal(["1.0.0", "2.0.0"], family.Versions.Select(v => v.Version.ToString()));
        Assert.Equal("1.0.0", family.Current.Version.ToString());
        Assert.Equal("2.0.0", ComponentMenus.FamilyOf(modules, text, spec, "newWay")!.Current.Version.ToString());
        Assert.Null(ComponentMenus.FamilyOf(modules, text, spec, "riff"));   // a plain block
        Assert.Null(ComponentMenus.FamilyOf(modules, text, spec, "nope"));
    }

    [Fact]
    public void A_migration_preview_says_the_impact_first_and_changes_nothing()
    {
        string root = DemoFolder();
        string text = File.ReadAllText(Path.Combine(root, "03-versions.amplet"));
        SpecData spec = Spec();
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock());
        MigrationPreview preview = ComponentMenus.Preview(modules, text, spec, "oldWay", "2.0.0");
        Assert.True(preview.Plan.Ok, preview.Plan.Problem);
        IReadOnlyList<string> lines = ComponentMenus.PreviewLines(preview);
        Assert.StartsWith("Impact: ", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, l => l.StartsWith("Steps: 1.0.0 → 2.0.0", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("Notes: ", StringComparison.Ordinal));
        Assert.Contains("oldWay pinned@2", preview.Plan.Text, StringComparison.Ordinal);
        Assert.Equal(File.ReadAllText(Path.Combine(root, "03-versions.amplet")), text);   // the preview wrote nothing
        Assert.False(ComponentMenus.Preview(modules, text, spec, "oldWay", "9.0.0").Plan.Ok);
        Assert.Single(ComponentMenus.PreviewLines(ComponentMenus.Preview(modules, text, spec, "oldWay", "9.0.0")));
    }

    [Fact]
    public void The_internal_graph_of_an_audio_instance_lists_its_processors_and_outputs()
    {
        string root = DemoFolder();
        string text = File.ReadAllText(Path.Combine(root, "06-audio-dream-echo.amplet"));
        SpecData spec = Spec();
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock());
        (ComponentDefinition def, AudioGraph graph) = ComponentCatalog.GraphOf(modules, text, spec, "space");
        Assert.True(def.IsAudio);
        IReadOnlyList<string> lines = ComponentMenus.GraphLines(graph, "space");
        Assert.Contains(lines, l => l.Contains("block space__", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("output ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("latency ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_version_label_says_current_and_deprecated()
    {
        Assert.Equal("2.0.0 (current)", ComponentMenus.VersionLabel(new ComponentDefinition { Version = new SemVer(2, 0, 0, []), Current = true }));
        Assert.Equal("1.0.0", ComponentMenus.VersionLabel(new ComponentDefinition { Version = new SemVer(1, 0, 0, []) }));
    }
}
