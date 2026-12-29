namespace Ample.Language.Tests;

/// <summary>The sections of a block in a module play from ample 4 on (<see cref="ModuleSections"/>); an older module file sounds as it did, and the check says what is left out.</summary>
[Trait("Category", "Modules")]
public sealed class ModuleSectionsTests
{
    private static ExpandedSong Expand(int moduleVersion, string sections, string param = "")
    {
        string module = $"ample {moduleVersion}\nmodule pad version 1.0\n{param}input tune\noutput audio lead.audio\n\nsynth lead {{\n  gain -6 dB\n{sections}  from in.tune -> notes\n}}\n";
        const string Song = "composition \"demo\" { ample 4  tempo 92  master-seed 4 }\nmidi-clip tune at 1 for 1 {\n  melody C4:1\n}\n"
            + "use pad as intro {\n  from tune.notes -> tune\n}\nmaster out {\n  from intro.audio -> audio\n}\n";
        return ModuleExpander.Expand(Song, Corpus.Spec, name => name == "pad" ? new ModuleSource("pad", module, "test") : null);
    }

    private static BlockNode Lead(ExpandedSong song)
    {
        AmpleDocument doc = Parser.Parse(song.Text, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Blocks.Single(b => b.Name == "intro/lead");
    }

    [Theory]
    [InlineData("  osc 1 { wave saw  level -3 dB }\n  amp { release 800 ms }\n")]
    [InlineData("  osc 1 {\n    wave saw\n    level -3 dB\n  }\n  amp {\n    release 800 ms\n  }\n")]
    public void A_module_of_ample_4_plays_its_sections(string sections)
    {
        ExpandedSong song = Expand(4, sections);
        Assert.Empty(song.Diagnostics);
        BlockNode lead = Lead(song);
        Assert.Equal(["osc", "amp"], lead.Sections.Select(s => s.Kind));
        Assert.Equal("800 ms", lead.Sections[1].Parameters.Single(p => p.Name == "release").Value);
        Assert.Equal("1", lead.Sections[0].Label);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void An_older_module_plays_without_them_and_says_so_once(int version)
    {
        ExpandedSong song = Expand(version, "  osc 1 { wave saw }\n  amp { release 800 ms }\n");
        ModuleDiagnostic said = Assert.Single(song.Diagnostics);
        Assert.Equal(("AMP2294", Severity.Warning), (said.Code, said.Severity));
        Assert.Contains("(osc, amp)", said.Message, StringComparison.Ordinal);
        Assert.Empty(Lead(song).Sections);
    }

    [Fact]
    public void A_parameter_of_the_module_is_filled_in_inside_a_section() =>
        Assert.Equal("300 ms", Lead(Expand(4, "  amp { release $length }\n", "param length 300 ms\n")).Sections.Single().Parameters.Single().Value);

    [Fact]
    public void A_section_that_cannot_be_read_is_reported()
    {
        ExpandedSong song = Expand(4, "  amp { releaze 800 ms }\n");
        Assert.True(song.Diagnostics.Any(d => d.Severity == Severity.Error) || Parser.Parse(song.Text, Corpus.Spec).Diagnostics.Any(d => d.Severity == Severity.Error));
    }
}
