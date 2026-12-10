using System.IO;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Save selection as template: the id, the source without outside links, and a file in the format the web reads.</summary>
public sealed class ProjectTemplatesTests
{
    private static readonly string Root = FindRoot();
    private static readonly SpecData Spec = SpecRoot.At(Root).LoadSpecData();
    private static readonly string Song = File.ReadAllText(Path.Combine(Root, "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Theory]
    [InlineData("My Groove!", "my-groove")]
    [InlineData("  ", "template")]
    [InlineData("Bass + Lead 2", "bass-lead-2")]
    [InlineData("--x--", "x")]
    public void The_id_is_made_as_the_web_makes_it(string name, string id) => Assert.Equal(id, ProjectTemplates.IdOf(name));

    [Fact]
    public void The_source_keeps_links_between_chosen_blocks_and_leaves_the_others_out()
    {
        AmpleDocument doc = Parser.Parse(Song, Spec);
        (string source, IReadOnlyList<(string Block, string From)> leftOut) = ProjectTemplates.SourceOf(doc, ["space", "mix"]);
        Assert.Contains("reverb space {", source, StringComparison.Ordinal);
        Assert.Contains("from space.audio -> audio2", source, StringComparison.Ordinal);
        Assert.DoesNotContain("from sq.", source, StringComparison.Ordinal);
        Assert.Equal([("space", "sq"), ("mix", "sq")], leftOut);
        Assert.DoesNotContain("sequencer sq", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_file_has_the_fields_the_web_reads()
    {
        (string? id, string? json, string? error) = ProjectTemplates.Make("Space mix", "a reverb into a mixer", ["fx", " ", "mix "], "reverb space {\n  mix 25\n}");
        Assert.Null(error);
        Assert.Equal("space-mix", id);
        Assert.EndsWith("}\n", json, StringComparison.Ordinal);
        using JsonDocument read = JsonDocument.Parse(json!);
        JsonElement t = read.RootElement;
        Assert.Equal(1, t.GetProperty("format").GetInt32());
        Assert.Equal("space-mix", t.GetProperty("id").GetString());
        Assert.Equal("Space mix", t.GetProperty("name").GetString());
        Assert.Equal("a reverb into a mixer", t.GetProperty("say").GetString());
        Assert.Equal(["fx", "mix"], t.GetProperty("tags").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("reverb space {\n  mix 25\n}", t.GetProperty("source").GetString());
        Assert.Equal(0, t.GetProperty("settings").GetArrayLength());
        Assert.Equal("templates/space-mix.json", ProjectTemplates.PathOf(id!));
    }

    [Fact]
    public void A_template_needs_a_name_and_blocks()
    {
        Assert.NotNull(ProjectTemplates.Make(" ", "", [], "x").Error);
        Assert.NotNull(ProjectTemplates.Make("name", "", [], " ").Error);
    }
}
