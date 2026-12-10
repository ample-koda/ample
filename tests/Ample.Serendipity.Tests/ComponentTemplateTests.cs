using System.IO;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Engine.Modules;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Component blocks are shown with the template of the version they are pinned to, with the demo of two versions side by side.</summary>
public sealed class ComponentTemplateTests
{
    private static string RepoRoot() => Path.GetFullPath(Path.Combine(DemoFolder(), "..", ".."));

    private static string DemoFolder()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "demo-projects", "components"))) dir = Path.GetDirectoryName(dir);
        return dir is null ? throw new DirectoryNotFoundException("demo-projects/components") : Path.Combine(dir, "demo-projects", "components");
    }

    private static (AmpleDocument Doc, SpecData Spec) Parse()
    {
        string root = DemoFolder();
        string text = File.ReadAllText(Path.Combine(root, "03-versions.amplet"));
        SpecData spec = SpecRoot.At(RepoRoot()).LoadSpecData();
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock());
        (IReadOnlyList<ComponentDefinition> components, _) = modules.ComponentsForEditors(text, spec);
        AmpleDocument doc = Parser.Parse(text, spec, new ParseOptions { Components = components });
        return (doc, doc.Spec ?? spec);
    }

    [Fact]
    public void Each_pinned_instance_shows_the_properties_of_its_own_version()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        BlockNode old = doc.Blocks.Single(b => b.Name == "oldWay"), fresh = doc.Blocks.Single(b => b.Name == "newWay");
        string[] oldNames = [.. ComponentTemplates.For(doc, old, spec)!.Parameters.Select(p => p.Key)];
        string[] newNames = [.. ComponentTemplates.For(doc, fresh, spec)!.Parameters.Select(p => p.Key)];
        Assert.Contains("copies", oldNames);
        Assert.DoesNotContain("repeats", oldNames);
        Assert.Contains("repeats", newNames);
        Assert.DoesNotContain("copies", newNames);
    }

    [Fact]
    public void A_version_that_does_not_exist_shows_no_template_instead_of_another_version()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        BlockNode ghost = new() { Name = "ghost", Type = doc.Blocks.Single(b => b.Name == "oldWay").Type, Class = "pinned", Version = "9.0" };
        Assert.Null(ComponentTemplates.For(doc, ghost, spec));
    }

    [Fact]
    public void The_board_shows_component_ports_and_does_not_throw()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        BlockGraph graph = BlockGraph.From(doc, spec);
        GraphNode node = graph.Nodes.Single(n => n.Name == "oldWay");
        Assert.Contains("source", node.Inputs);
        Assert.Contains("notes", node.Outputs);
    }

    [Fact]
    public void An_added_instance_can_be_pinned_to_an_older_version()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        string text = File.ReadAllText(Path.Combine(DemoFolder(), "03-versions.amplet"));
        string type = doc.Blocks.Single(b => b.Name == "oldWay").Type;
        (string? next, string? error, string? name) = BlockGraph.Added(doc, spec, text, type, 0, 0, "1.0.0");
        Assert.Null(error);
        Assert.Contains("pinned@1.0.0", next);
        Assert.NotNull(name);
    }

    [Fact]
    public void A_component_that_needs_an_import_lands_where_it_was_dropped()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        string text = File.ReadAllText(Path.Combine(DemoFolder(), "03-versions.amplet"));
        // the same steps the Studio takes: an import and a block at the end, then the place of the drop
        string withoutImport = text.Replace("import \"components/swing-line.amplec\"", string.Empty, StringComparison.Ordinal);
        ComponentImportAdd added = ComponentEmbedding.AddImport(withoutImport, "components/swing-line.amplec", "koda.notes.swingLine", true, spec);
        Assert.True(added.Ok);
        Assert.NotNull(added.Block);
        string placed = BlockGraph.Placed(added.SongText, added.Block, 640, 330, t => ParseWithComponents(t, DemoFolder(), spec));
        Assert.Contains("layout " + added.Block + " 530 300", placed, StringComparison.Ordinal);   // the middle of the card minus half its width (220), snapped to the grid
        Assert.NotEqual(added.SongText, placed);
    }

    [Fact]
    public void A_place_that_cannot_be_written_leaves_the_text_as_it_was()
    {
        (AmpleDocument _, SpecData spec) = Parse();
        string text = File.ReadAllText(Path.Combine(DemoFolder(), "03-versions.amplet"));
        Assert.Equal(text, BlockGraph.Placed(text, "no-such-block", 100, 100, t => ParseWithComponents(t, DemoFolder(), spec)));
    }

    private static AmpleDocument ParseWithComponents(string text, string root, SpecData spec)
    {
        using ModuleService modules = ModuleService.WithUserLibrary(root, new SystemClock());
        (IReadOnlyList<ComponentDefinition> components, _) = modules.ComponentsForEditors(text, spec);
        return Parser.Parse(text, spec, new ParseOptions { Components = components });
    }

    [Fact]
    public void An_import_with_a_version_writes_the_pin_on_the_new_block()
    {
        (AmpleDocument _, SpecData spec) = Parse();
        ComponentImportAdd added = ComponentEmbedding.AddImport("composition \"x\" { ample 1 }\n", "components/swing-line.amplec", "koda.notes.swingLine", true, spec, version: "1.0.0");
        Assert.True(added.Ok);
        Assert.Contains("koda.notes.swingLine swingLine pinned@1.0.0 {", added.SongText);
    }
}
