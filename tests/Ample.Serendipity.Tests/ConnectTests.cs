using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Connecting two blocks writes a from line into the song, whichever end of the link the person started from.</summary>
public sealed class ConnectTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "delay-llama d at 1 for 2 {\n}\n\n"
        + "piano p at 1 for 2 {\n}\n";

    private static (AmpleDocument Doc, SpecData Spec) Parse()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        SpecData spec = SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
        return (Parser.Parse(Song, spec, new ParseOptions { RequireProjectLine = false }), spec);
    }

    [Fact]
    public void A_note_output_connects_to_a_note_input()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        (string? text, string? error) = BlockGraph.Connected(doc, spec, Song, new GraphLink("c", "notes", "p", "notes"));
        Assert.Null(error);
        Assert.NotNull(text);
        Assert.Contains("from c.notes -> notes", text, StringComparison.Ordinal);
        AmpleDocument after = Parser.Parse(text, spec, new ParseOptions { RequireProjectLine = false });
        Assert.Contains(BlockGraph.From(after, spec).Links, l => l.From == "c" && l.To == "p");
    }

    [Fact]
    public void A_clip_connects_to_the_notes_input_of_the_delay_llama()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        (string? text, string? error) = BlockGraph.Connected(doc, spec, Song, new GraphLink("c", "notes", "d", "notes"));
        Assert.Null(error);
        Assert.Contains("from c.notes -> notes", text!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_that_starts_at_an_input_is_the_same_link_as_one_that_starts_at_the_output()
    {
        // the board turns a drag from an input port into a GraphLink(output block, output, input block, input): the text is the same either way
        (AmpleDocument doc, SpecData spec) = Parse();
        (string? fromOutput, _) = BlockGraph.Connected(doc, spec, Song, new GraphLink("c", "notes", "p", "notes"));
        GraphLink fromInputDrag = new("c", "notes", "p", "notes");
        (string? fromInput, _) = BlockGraph.Connected(doc, spec, Song, fromInputDrag);
        Assert.Equal(fromOutput, fromInput);
    }

    [Fact]
    public void A_link_to_a_port_that_does_not_exist_is_refused_with_a_reason()
    {
        (AmpleDocument doc, SpecData spec) = Parse();
        (string? text, string? error) = BlockGraph.Connected(doc, spec, Song, new GraphLink("c", "notes", "p", "no-such-port"));
        Assert.Null(text);
        Assert.False(string.IsNullOrEmpty(error));
    }
}

/// <summary>The mouse control scheme of the board: the Studio scheme or the web scheme, kept as a name and held to a known one.</summary>
public sealed class ControlSchemeTests
{
    [Theory]
    [InlineData("studio", false)]
    [InlineData("web", true)]
    [InlineData("WEB", false)]      // the names are exact: anything else is the Studio scheme
    [InlineData("", false)]
    [InlineData("nonsense", false)]
    public void Only_the_exact_web_name_gives_the_web_scheme(string name, bool web)
    {
        ControlSettings controls = new() { BoardScheme = name };
        controls.Normalize();
        Assert.Equal(web, controls.IsWeb);
        Assert.Contains(controls.BoardScheme, new[] { ControlSettings.StudioScheme, ControlSettings.WebScheme });
    }

    [Fact]
    public void The_scheme_is_a_choice_in_the_settings_that_defaults_to_the_studio_scheme_and_is_found_by_search()
    {
        SettingItem item = SettingsCatalog.Items.Single(i => i.Title == "Mouse in the editors");
        Assert.Equal(SettingKind.Choice, item.Kind);
        Assert.Equal([ControlSettings.StudioScheme, ControlSettings.WebScheme], item.Choices!().Select(c => c.Value));
        StudioSettings s = new();
        Assert.Equal(ControlSettings.StudioScheme, (string)item.Get(s));
        item.Set(s, "web");
        Assert.True(s.Controls.IsWeb);
        item.Set(s, "garbage");
        Assert.False(s.Controls.IsWeb);   // a value that is not a scheme falls back to the Studio scheme
        Assert.Contains(SettingsCatalog.Search("mouse"), i => i.Title == "Mouse in the editors");
    }

    [Fact]
    public void A_scheme_from_the_settings_file_is_held_to_a_known_one_on_load()
    {
        string path = Path.Combine(Path.GetTempPath(), "ample-scheme-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"controls\":{\"boardScheme\":\"xyz\"}}");
            Assert.False(StudioSettings.Load(path).Controls.IsWeb);
            File.WriteAllText(path, "{\"controls\":{\"boardScheme\":\"web\"}}");
            Assert.True(StudioSettings.Load(path).Controls.IsWeb);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
