using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>A ui line can move a parameter under another group.</summary>
public sealed class PluginControlsRegroupTests
{
    private static readonly InstalledPlugin Plugin = new(
        "a.b", "AB", "1.0.0", "MIT", "folder", "program",
        [new PluginParam("a", "A", 0, 1, 0) { Group = "One" }, new PluginParam("b", "B", 0, 1, 0) { Group = "One" }, new PluginParam("c", "C", 0, 1, 0) { Group = "Two" }],
        new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

    private static readonly PluginSection[] Sections = [new("One", ["a", "b"], []), new("Two", ["c"], [])];

    [Fact]
    public void Without_a_group_the_sections_stay_as_they_are()
    {
        Assert.Same(Sections, PluginControls.Regroup(Plugin, Sections, new Dictionary<string, UiSpec> { ["a"] = new(Kind: "fader") }));
        Assert.Same(Sections, PluginControls.Regroup(Plugin, Sections, null));
    }

    [Fact]
    public void A_group_moves_a_parameter_and_keeps_the_order()
    {
        IReadOnlyList<PluginSection> grouped = PluginControls.Regroup(Plugin, Sections, new Dictionary<string, UiSpec> { ["b"] = new(Group: "Two"), ["a"] = new(Group: "New") });
        Assert.Equal(["New", "Two"], grouped.Select(s => s.Title));
        Assert.Equal(["a"], grouped[0].Params);
        Assert.Equal(["b", "c"], grouped[1].Params);
    }

    private static string SongWith(string uiLine) => "composition \"s\" { " + AmpleVersions.Stated + "  tempo 100  master-seed 1  features { plugins on } }\n" + uiLine
        + "plugin-instrument cat {\n  plugin \"a.b\"\n}\n";

    [Fact]
    public void A_ui_line_of_the_song_is_read_and_the_block_goes_on_top_of_it()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        AmpleDocument doc = Parser.Parse(SongWith("ui \"a.b\" { a fader alt color cyan; b knob group \"X;Y\" }\n"), spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("fader alt color cyan", doc.ParameterUi["a.b"]["a"]);
        Assert.Equal("knob group \"X;Y\"", doc.ParameterUi["a.b"]["b"]);
        IReadOnlyDictionary<string, UiSpec> ui = PluginControls.UiOf(doc.Blocks.Single(), doc);
        Assert.Equal(("fader", "alt", "cyan"), (ui["a"].Kind, ui["a"].Style, ui["a"].Color));
        Assert.Equal("X;Y", ui["b"].Group);
    }

    [Fact]
    public void A_bad_word_in_a_song_ui_line_is_a_warning_and_the_line_is_ignored()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        AmpleDocument doc = Parser.Parse(SongWith("ui \"a.b\" { a dial; b knob }\n"), spec);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP5005" && d.Severity == Severity.Warning);
        Assert.False(doc.ParameterUi["a.b"].ContainsKey("a"));
        Assert.True(doc.ParameterUi["a.b"].ContainsKey("b"));
    }

    [Fact]
    public void The_word_default_in_the_upper_layer_drops_the_lower_one()
    {
        UiSpec merged = PluginUi.Merge(new UiSpec(Kind: "fader", Color: "pink"), new UiSpec(Reset: true, Style: "alt"));
        Assert.Equal((null, "alt", null), (merged.Kind, merged.Style, merged.Color));
        Assert.Equal("fader", PluginUi.Merge(new UiSpec(Kind: "fader"), new UiSpec(Color: "cyan")).Kind);
    }

    [Fact]
    public void The_project_is_the_lowest_layer_then_the_song_then_the_block()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        AmpleDocument doc = Parser.Parse(SongWith("ui \"a.b\" { a fader color cyan; b default }\n"), spec);
        Dictionary<string, string> project = new() { ["a.b/a"] = "alt color pink scale 1.25", ["a.b/b"] = "wave", ["x.y/a"] = "toggle" };
        IReadOnlyDictionary<string, UiSpec> ui = PluginControls.UiOf(doc.Blocks.Single(), doc, project);
        Assert.Equal(("fader", "alt", "cyan", 1.25), (ui["a"].Kind, ui["a"].Style, ui["a"].Color, ui["a"].Scale));
        Assert.Null(ui["b"].Kind);   // default in the song drops the project
        Assert.Equal(2, ui.Count);
    }

    [Fact]
    public void The_song_ui_line_is_added_changed_and_removed_parameter_by_parameter()
    {
        string song = "composition \"s\" { " + AmpleVersions.Stated + "  tempo 100 }\n\nplugin-instrument cat {\n}\n";
        string one = PluginUi.WithSongLine(song, "a.b", "a", "fader alt");
        Assert.Equal("ui \"a.b\" { a fader alt }", one.Split('\n')[1]);
        string two = PluginUi.WithSongLine(one, "a.b", "b", "knob group \"X;Y\"");
        Assert.Equal("ui \"a.b\" { a fader alt; b knob group \"X;Y\" }", two.Split('\n')[1]);
        string changed = PluginUi.WithSongLine(two, "a.b", "a", "default");
        Assert.Equal("ui \"a.b\" { a default; b knob group \"X;Y\" }", changed.Split('\n')[1]);
        Assert.Equal(song, PluginUi.WithSongLine(PluginUi.WithSongLine(two, "a.b", "a", null), "a.b", "b", null));
        Assert.Equal("ui \"c.d\" { a toggle }", PluginUi.WithSongLine(two, "c.d", "a", "toggle").Split('\n')[1]);
        Assert.Contains("\r\n", PluginUi.WithSongLine(song.Replace("\n", "\r\n"), "a.b", "a", "fader"), StringComparison.Ordinal);
    }
}
