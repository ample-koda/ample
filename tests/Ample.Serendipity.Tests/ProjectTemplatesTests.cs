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
        return global::Ample.Testing.RepoRoot.Folder;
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
        string source = TemplateEdits.Extract(Song, new SongEditContext(Spec, _ => doc, () => new ParseOptions()), ["space", "mix"]).Text!;
        IReadOnlyList<(string Block, string From)> leftOut = TemplateEdits.LeftOut(doc, ["space", "mix"]);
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
    public void Settings_and_switches_are_written_as_the_web_writes_them_and_read_back()
    {
        const string Source = "synth tone at 1 for 4 {\n  gain -9 dB\n}\n\nsynth bed at 1 for 4 disabled {\n  gain -20\n}";
        var (made, settings, error) = ProjectTemplates.WithSettings(Source, [("tone", "gain", " Level "), ("gone", "gain", "x")], [("tone", ""), ("bed", "Background")]);
        Assert.Null(error);
        Assert.Equal("synth tone at 1 for 4{{use-tone}} {\n  gain {{tone-gain}}\n}\n\nsynth bed at 1 for 4{{use-bed}} {\n  gain -20\n}", made);
        Assert.Equal(Source, TemplateEdits.Fill(made!, settings));   // the defaults are the song as it was
        string json = ProjectTemplates.Make("Tones", string.Empty, [], made!, settings).Json!;
        using JsonDocument read = JsonDocument.Parse(json);
        Assert.Equal(
            "[{\"name\":\"tone-gain\",\"label\":\"Level\",\"default\":\"-9 dB\"},{\"name\":\"use-tone\",\"label\":\"tone\",\"kind\":\"switch\",\"off\":\" disabled\",\"default\":\"\"},"
            + "{\"name\":\"use-bed\",\"label\":\"Background\",\"kind\":\"switch\",\"off\":\" disabled\",\"default\":\" disabled\"}]",
            JsonSerializer.Serialize(read.RootElement.GetProperty("settings")));
        Assert.Equal(settings, ProjectTemplates.Read(json, "templates/tones.json")!.Settings);
    }

    [Fact]
    public void A_default_that_is_a_number_and_a_switch_without_its_text_are_read_as_the_web_reads_them()
    {
        ProjectTemplate t = ProjectTemplates.Read(
            "{\"format\":1,\"id\":\"a\",\"name\":\"A\",\"source\":\"volume v{{use}} {\\n  gain {{level}}\\n}\","
            + "\"settings\":[{\"name\":\"level\",\"default\":-6},{\"name\":\"use\",\"kind\":\"switch\",\"default\":\"disabled\"}]}",
            "templates/a.json")!;
        Assert.Equal([new("level", "level", "-6"), new("use", "use", "disabled", " disabled")], t.Settings);
        Assert.Equal("volume v disabled {\n  gain -6\n}", TemplateEdits.Fill(t.Source, t.Settings));
    }

    [Fact]
    public void A_template_from_a_song_with_Windows_line_ends_has_plain_ones()
    {
        string json = ProjectTemplates.Make("W", string.Empty, [], "volume v {\r\n}").Json!;
        Assert.Equal("volume v {\n}", ProjectTemplates.Read(json, "templates/w.json")!.Source);
    }

    [Fact]
    public void A_template_needs_a_name_and_blocks()
    {
        Assert.NotNull(ProjectTemplates.Make(" ", "", [], "x").Error);
        Assert.NotNull(ProjectTemplates.Make("name", "", [], " ").Error);
    }
}
