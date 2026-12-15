using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The parameters of a plugin as lines of its block: checked while typing, and the same rule for the build and the controls.</summary>
public sealed class PluginSchemaTests
{
    private static readonly InstalledPlugin Plugin = new(
        "a.b", "AB", "1.0.0", "MIT", "folder", "program",
        [new PluginParam("decay", "Decay", 0, 5, 1) { Unit = "s" }, new PluginParam("voice", "Voice", 0, 1, 0, ["Molly", "Luna"]), new PluginParam("gain", "Gain", 0, 1, 0.5)],
        new Dictionary<string, IReadOnlyDictionary<string, double>> { ["Slow"] = new Dictionary<string, double> { ["decay"] = 3 } }, null);

    private static IReadOnlyList<Diagnostic> Check(string lines, bool known = true)
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        string song = "composition \"s\" { " + Ample.Language.AmpleVersions.Stated + "  tempo 100  master-seed 1  features { plugins on } }\nmidi-clip m at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
            + "plugin-instrument cat {\n  plugin \"a.b\"\n" + lines + "  from m.notes -> notes\n}\n";
        PluginSchema schema = PluginCatalog.SchemaOf(Plugin);
        ParseOptions options = new() { InstalledPlugins = new HashSet<string> { "a.b" } };
        if (known) options.PluginSchema = (id, _) => id == "a.b" ? schema : null;
        return Parser.Parse(song, spec, options).Diagnostics;
    }

    [Theory]
    [InlineData("  version \"1\"\n", true)]
    [InlineData("  version \"1\"\n  hash \"sha256:0000000000000000000000000000000000000000000000000000000000000000\"\n", false)]
    [InlineData("  version \"1\"\n  hash \"sha256:abc\"\n", true)]
    [InlineData("", false)]
    public void A_version_without_a_valid_hash_is_a_warning(string lines, bool warned)
    {
        IReadOnlyList<Diagnostic> found = Check(lines);
        Assert.Equal(warned, found.Any(d => d.Code == "AMP5007" && d.Severity == Severity.Warning));
        Assert.DoesNotContain(found, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_parameter_the_plugin_does_not_have_in_a_song_ui_line_is_said_once()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        string song = "composition \"s\" { " + Ample.Language.AmpleVersions.Stated + "  tempo 100  master-seed 1  features { plugins on } }\n"
            + "ui \"a.b\" { decay fader; deacy knob }\n"
            + "plugin-instrument one {\n  plugin \"a.b\"\n}\nplugin-instrument two {\n  plugin \"a.b\"\n}\n";
        PluginSchema schema = PluginCatalog.SchemaOf(Plugin);
        ParseOptions options = new() { InstalledPlugins = new HashSet<string> { "a.b" }, PluginSchema = (id, _) => id == "a.b" ? schema : null };
        IReadOnlyList<Diagnostic> found = Parser.Parse(song, spec, options).Diagnostics;
        Diagnostic only = Assert.Single(found, d => d.Code == "AMP5005");
        Assert.Contains("deacy", only.Message, StringComparison.Ordinal);
        Assert.Equal(Severity.Warning, only.Severity);
    }

    [Theory]
    [InlineData("ui \"a.b\" { decay fader max 3 }\n", "  settings {\n    decay 4\n  }\n", true)]
    [InlineData("ui \"a.b\" { decay fader max 3 }\n", "  settings {\n    decay 2\n  }\n", false)]
    [InlineData("", "  settings {\n    decay 4\n  }\n", false)]
    [InlineData("ui \"a.b\" { decay fader max 3 }\n", "  ui {\n    decay max 5\n  }\n  settings {\n    decay 4\n  }\n", false)]
    public void A_settings_value_outside_the_range_of_a_ui_line_is_said(string songUi, string lines, bool said)
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        string song = "composition \"s\" { " + Ample.Language.AmpleVersions.Stated + "  tempo 100  master-seed 1  features { plugins on } }\n"
            + songUi + "plugin-instrument one {\n  plugin \"a.b\"\n" + lines + "}\n";
        PluginSchema schema = PluginCatalog.SchemaOf(Plugin);
        ParseOptions options = new() { InstalledPlugins = new HashSet<string> { "a.b" }, PluginSchema = (id, _) => id == "a.b" ? schema : null };
        IReadOnlyList<Diagnostic> found = Parser.Parse(song, spec, options).Diagnostics;
        Assert.Equal(said, found.Any(d => d.Code == "AMP5005" && d.Message.Contains("range of its ui line", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("  decay 2.5\n  voice Luna\n  param-gain 0.4\n  preset \"Slow\"\n", null)]
    [InlineData("  deacy 2\n", "AMP2003")]
    [InlineData("  decay fast\n", "AMP5351")]
    [InlineData("  decay 9\n", "AMP2021")]
    [InlineData("  voice Tom\n", "AMP5351")]
    [InlineData("  preset \"Fast\"\n", "AMP5351")]
    [InlineData("  settings \"nope=1\"\n", "AMP5351")]
    public void A_line_is_checked_against_the_plugin(string lines, string? code)
    {
        IReadOnlyList<Diagnostic> found = Check(lines);
        if (code is null) Assert.DoesNotContain(found, d => d.Severity != Severity.Info);
        else Assert.Contains(found, d => d.Code == code);
    }

    [Fact]
    public void Without_the_plugin_its_lines_are_left_alone() => Assert.DoesNotContain(Check("  decay 2\n  whatever 1\n", known: false), d => d.Severity == Severity.Error);

    [Fact]
    public void The_line_wins_over_settings_over_preset_over_default()
    {
        Dictionary<string, string> lines = new() { ["preset"] = "Slow" };
        double Decay() => PluginValues.Resolve(Plugin, name => lines.GetValueOrDefault(name, string.Empty))["decay"];
        Assert.Equal(3, Decay());
        lines["settings"] = "decay=2";
        Assert.Equal(2, Decay());
        lines["decay"] = "4";
        Assert.Equal(4, Decay());
    }

    [Theory]
    [InlineData("  settings {\n    decay 2.5\n    voice Luna\n    gain 0.4\n  }\n", null)]
    [InlineData("  settings {\n    decay 2.5 s\n  }\n", null)]
    [InlineData("  settings {\n    deacy 2\n  }\n", "AMP1125")]
    [InlineData("  settings {\n    decay fast\n  }\n", "AMP5351")]
    [InlineData("  settings {\n    decay 9\n  }\n", "AMP2021")]
    [InlineData("  settings {\n    voice Tom\n  }\n", "AMP5351")]
    public void The_settings_section_is_checked_against_the_plugin(string lines, string? code)
    {
        IReadOnlyList<Diagnostic> found = Check(lines);
        if (code is null) Assert.DoesNotContain(found, d => d.Severity != Severity.Info);
        else Assert.Contains(found, d => d.Code == code);
    }

    [Theory]
    [InlineData("  ui {\n    decay fader alt label \"Decay time\" min 0.5 max 4\n    voice rotary\n    gain knob standard\n  }\n", null)]
    [InlineData("  ui {\n    decay scale 1.25 group \"Envelope\"\n    gain scale 2\n  }\n", "AMP5005")]
    [InlineData("  ui {\n    decay scale 1.25 group \"Envelope\"\n    gain scale 0.8\n  }\n", null)]
    [InlineData("  ui {\n    decay color cyan\n    gain color \"#FF8800\" fader\n  }\n", null)]
    [InlineData("  ui {\n    decay default\n    gain default color cyan\n  }\n", null)]
    [InlineData("  ui {\n    decay color mauve\n  }\n", "AMP5005")]
    [InlineData("  ui {\n    decay dial\n  }\n", "AMP5005")]
    [InlineData("  ui {\n    decay rotary\n  }\n", "AMP5005")]
    [InlineData("  ui {\n    voice fader\n  }\n", "AMP5005")]
    [InlineData("  ui {\n    voice toggle alt\n  }\n", null)]
    [InlineData("  ui {\n    decay fader min 4 max 1\n  }\n", "AMP5005")]
    [InlineData("  ui {\n    deacy fader\n  }\n", "AMP1125")]
    public void The_ui_section_is_checked_against_the_plugin(string lines, string? code)
    {
        IReadOnlyList<Diagnostic> found = Check(lines);
        if (code is null) Assert.DoesNotContain(found, d => d.Severity != Severity.Info);
        else Assert.Contains(found, d => d.Code == code);
    }

    [Fact]
    public void A_ui_line_that_cannot_be_used_is_a_warning_not_an_error()
    {
        Diagnostic d = Assert.Single(Check("  ui {\n    decay dial\n  }\n"), x => x.Code == "AMP5005");
        Assert.Equal(Severity.Warning, d.Severity);
    }

    [Theory]
    [InlineData("fader alt label \"Decay time\" min 0.5 max 4", "fader", "alt", "Decay time", 0.5, 4.0)]
    [InlineData("alt wave", "wave", "alt", null, null, null)]
    [InlineData("slider", "fader", null, null, null, null)]
    public void A_ui_line_is_read_in_any_order(string text, string? kind, string? style, string? label, double? min, double? max)
    {
        UiSpec spec = PluginUi.Parse(text, out string? problem);
        Assert.Null(problem);
        Assert.Equal((kind, style, label, min, max), (spec.Kind, spec.Style, spec.Label, spec.Min, spec.Max));
    }

    [Fact]
    public void A_value_in_the_settings_section_is_read_like_a_line_of_the_block()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        string song = "composition \"s\" { " + Ample.Language.AmpleVersions.Stated + "  tempo 100  master-seed 1  features { plugins on } }\n"
            + "plugin-instrument cat {\n  plugin \"a.b\"\n  settings {\n    decay 2.5 s\n    gain 0.4\n  }\n}\n";
        BlockNode block = Parser.Parse(song, spec).Blocks.Single();
        Assert.Equal("2.5 s", StandardHost.Value(block, "decay"));
        Assert.Equal("0.4", StandardHost.Value(block, "param-gain"));
        Assert.Equal(string.Empty, StandardHost.Value(block, "gain"));   // the gain line of the block is the output level, not the parameter
        double Decay() => PluginValues.Resolve(Plugin, name => StandardHost.Value(block, name))["decay"];
        Assert.Equal(2.5, Decay());
    }
}
