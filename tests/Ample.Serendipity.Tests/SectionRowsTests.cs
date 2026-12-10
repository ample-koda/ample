using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The sections of a block in the Properties panel (plan instrument-depth D1): a group per section with the listed and the written options, and an edit
/// of a row writes the path through the one section edit function, keeping the style of the song.</summary>
public sealed class SectionRowsTests
{
    private static readonly SpecData Spec = LoadSpec().WithTemplates([new TemplateSpec(
        "voicebox", "Voice box", "stable", "2.0", false, null, [], [new PortSpec("audio", "audio", false)],
        new Dictionary<string, string> { ["level"] = "0" },
        new Dictionary<string, TemplateParameterSpec> { ["level"] = new("level", "Level", "text", "0", null, false, false) },
        "test")
    {
        Sections =
        [
            new SectionSpec("osc", "number", [new SectionSpec("unison", "none", [], Options: [new SectionOption("voices", "How many voices.", "number")])], null,
                [new SectionOption("wave", "The wave.", "choice", ["sine", "saw"]), new SectionOption("level", "The level.", "number", Unit: "dB")]),
        ],
        SectionsSince = "2.0",
    }]);

    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nvoicebox box {\n  osc 1 { wave saw  unison { voices 7 } }\n  osc 2 {\n    level -6\n  }\n}\n";

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    public void Every_section_is_a_group_with_its_listed_and_written_options()
    {
        AmpleDocument doc = Parse(Song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        IReadOnlyList<SectionGroup> groups = SectionRows.Of(doc.Blocks.Single(b => b.Name == "box"), Spec.Templates["voicebox"]);
        Assert.Equal(["osc1", "osc1.unison", "osc2"], groups.Select(g => g.Path));
        Assert.Equal([0, 1, 0], groups.Select(g => g.Depth));
        SectionRow wave = groups[0].Rows[0];
        Assert.Equal(("wave", "osc1.wave", "saw", true), (wave.Name, wave.Path, wave.Value, wave.Written));
        Assert.Equal(["sine", "saw"], wave.Choices!);
        Assert.Equal(("level", false), (groups[0].Rows[1].Name, groups[0].Rows[1].Written));
        Assert.Equal(("osc1.unison.voices", "7"), (groups[1].Rows[0].Path, groups[1].Rows[0].Value));
    }

    [Fact]
    public void An_edit_of_a_row_writes_the_path_in_the_style_of_the_song()
    {
        AmpleDocument doc = Parse(Song);
        (string? oneLine, string? error) = BlockGraph.WithParameter(doc, Song, "box", "osc1.level", "-3");
        Assert.Null(error);
        Assert.Contains("  osc 1 { wave saw  unison { voices 7 }  level -3 }\n", oneLine, StringComparison.Ordinal);
        (string? lines, _) = BlockGraph.WithParameter(doc, Song, "box", "osc2.level", "-9");
        Assert.Contains("  osc 2 {\n    level -9\n  }\n", lines, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("compressor", "curve { type vintage  range 6 dB }\n  detector { mode rms }\n  time { hold 20 ms }\n  key { low-cut 100 Hz }\n  output { auto-gain on }",
        "curve,detector,time,key,output")]
    [InlineData("chorus", "voices { count 4 }\n  lfo { shape sine }\n  stereo { spread 50 % }\n  feedback { amount 10 % }\n  tone { low-cut 100 Hz }", "voices,lfo,stereo,feedback,tone")]
    public void The_compressor_and_chorus_sections_are_groups_with_every_option_of_the_template(string type, string body, string paths)
    {
        AmpleDocument doc = Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n" + type + " fx {\n  " + body + "\n}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        TemplateSpec template = Spec.Templates[type];
        IReadOnlyList<SectionGroup> groups = SectionRows.Of(doc.Blocks.Single(b => b.Name == "fx"), template);
        Assert.Equal(paths.Split(','), groups.Select(g => g.Path));
        foreach (SectionGroup group in groups)
        {
            SectionSpec spec = template.Sections!.Single(t => t.Kind == group.Path);
            Assert.Equal(spec.Options!.Select(o => o.Name), group.Rows.Select(r => r.Name));
            Assert.Contains(group.Rows, r => r.Written);
        }
    }

    [Fact]
    public void An_option_that_is_not_written_carries_the_value_the_build_uses()
    {
        AmpleDocument doc = Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nchorus fx {\n  mix 60 %\n  voices { count 4 }\n  lfo { shape sine }\n}\n");
        TemplateSpec template = Spec.Templates["chorus"];
        IReadOnlyList<SectionGroup> groups = SectionRows.Of(doc.Blocks.Single(b => b.Name == "fx"), template);
        SectionRow dry = groups[0].Rows.Single(r => r.Name == "dry");
        Assert.False(dry.Written);
        Assert.Equal("40 %", dry.Default);   // the sound itself is 100 % minus mix while dry is not written
        Assert.Equal("20 ms", groups[0].Rows.Single(r => r.Name == "delay").Default);
        Assert.Equal(string.Empty, groups[1].Rows.Single(r => r.Name == "rate").Default);
        Assert.Equal("sine", groups[1].Rows.Single(r => r.Name == "shape").Value);

        // no mix written: the template's own mix counts
        AmpleDocument plain = Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nchorus fx {\n  voices { count 2 }\n}\n");
        Assert.Equal("50 %", SectionRows.Of(plain.Blocks.Single(b => b.Name == "fx"), template)[0].Rows.Single(r => r.Name == "dry").Default);
    }

    [Fact]
    public void The_reduction_of_a_built_compressor_is_read_at_the_play_position()
    {
        // a curve that starts on bar 2 of a 2 s bar: 1000 values per second, thousandths of a dB
        ControlLine line = new(2, "dB", [0, 4000, 9000], 1000);
        Assert.Null(line.ValueAt(1.9, 2.0));
        Assert.Equal(0, line.ValueAt(2.0, 2.0));
        Assert.Equal(4.0, line.ValueAt(2.0015, 2.0));
        Assert.Equal(9.0, line.ValueAt(2.0025, 2.0));
        Assert.Null(line.ValueAt(2.01, 2.0));
    }
}
