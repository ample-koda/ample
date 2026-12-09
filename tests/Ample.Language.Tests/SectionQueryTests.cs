namespace Ample.Language.Tests;

/// <summary>Hover, completion, go-to and the option check know the section at the cursor (plan instrument-depth D1, items 5 and 6).</summary>
public sealed class SectionQueryTests
{
    // a block type that takes sections, with the options of each section listed, for these tests only
    private static readonly SpecData Spec = Corpus.Spec.WithTemplates([new TemplateSpec(
        "voicebox", "Voice box", "stable", "2.0", false, null, [], [new PortSpec("audio", "audio", false)],
        new Dictionary<string, string> { ["level"] = "0" },
        new Dictionary<string, TemplateParameterSpec> { ["level"] = new("level", "Level", "text", "0", null, false, false) },
        "test")
    {
        Sections =
        [
            new SectionSpec("osc", "number", [new SectionSpec("unison", "none", [], Options: [new SectionOption("voices", "How many voices.", "number")])], "oscillators",
                [new SectionOption("wave", "The wave.", "choice", ["sine", "saw", "square"]), new SectionOption("level", "The level.", "number", Unit: "dB")]),
            new SectionSpec("mod", "number", [], Options: [new SectionOption("from", "The source."), new SectionOption("to", "The target path.")]),
        ],
        SectionsSince = "2.0",
    }]);

    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nvoicebox box {\n"
        + "  osc 1 {\n"
        + "    wave saw\n"
        + "    unison { voices 7 }\n"
        + "  }\n"
        + "  osc 2 { wave square  level -6 }\n"
        + "  mod 1 { from env2  to osc1.unison.voices }\n"
        + "  \n"
        + "}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        return Parser.Parse(text, Spec);
    }

    private static (int Line, int Col) Find(string needle, int occurrence = 0)
    {
        string[] lines = Song.Split('\n');
        int seen = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            for (int at = lines[i].IndexOf(needle, StringComparison.Ordinal); at >= 0; at = lines[i].IndexOf(needle, at + 1, StringComparison.Ordinal))
            {
                if (seen++ == occurrence) return (i + 1, at + 1);
            }
        }

        throw new InvalidOperationException(needle);
    }

    [Fact]
    public void The_song_has_no_problem_and_an_unknown_option_is_an_error()
    {
        Assert.DoesNotContain(Parse(Song).Diagnostics, d => d.Severity == Severity.Error);
        Diagnostic bad = Assert.Single(Parse(Song.Replace("wave square", "wav square", StringComparison.Ordinal)).Diagnostics, d => d.Code == "AMP1125");
        Assert.Contains("no option \"wav\"", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_shows_the_path_of_a_section_and_of_an_option_with_its_doc()
    {
        AmpleDocument doc = Parse(Song);
        (int line, int col) = Find("osc 1");
        Assert.StartsWith("`osc1`: a osc section of voicebox box. holds unison; options wave, level; at most `limits.oscillators`", Queries.HoverAt(doc, Spec, line, col + 1));
        (line, col) = Find("voices 7");
        Assert.Equal("`osc1.unison.voices`: How many voices.", Queries.HoverAt(doc, Spec, line, col + 2));
        (line, col) = Find("level -6");
        Assert.Equal("`osc2.level`: The level. Unit: dB.", Queries.HoverAt(doc, Spec, line, col + 1));
    }

    [Fact]
    public void Completion_inside_a_section_offers_only_what_that_section_takes()
    {
        AmpleDocument doc = Parse(Song.Replace("    wave saw\n", "    wave saw\n    \n", StringComparison.Ordinal));
        string[] labels = [.. Queries.CompletionAt(doc, Spec, 6, 5).Select(c => c.Label)];
        Assert.Equal(["level"], labels);   // wave is written, unison too; osc takes no other sections

        AmpleDocument inUnison = Parse(Song.Replace("unison { voices 7 }", "unison {  }", StringComparison.Ordinal));
        (int line, int col) = (6, Song.Split('\n')[5].IndexOf('{', StringComparison.Ordinal) + 3);
        Assert.Equal(["voices"], Queries.CompletionAt(inUnison, Spec, line, col).Select(c => c.Label));

        AmpleDocument choice = Parse(Song.Replace("    wave saw\n", "    wave \n", StringComparison.Ordinal));
        Assert.Equal(["sine", "saw", "square"], Queries.CompletionAt(choice, Spec, 5, 10).Select(c => c.Label));
    }

    [Fact]
    public void Completion_at_the_block_level_offers_the_next_numbered_section()
    {
        AmpleDocument doc = Parse(Song);
        CompletionItem osc = Assert.Single(Queries.CompletionAt(doc, Spec, 10, 3), c => c.Label == "osc");
        Assert.Equal("osc 3 {  }", osc.Insert);
        Assert.Contains(Queries.CompletionAt(doc, Spec, 10, 3), c => c.Label == "mod" && c.Insert == "mod 2 {  }");
        Assert.Contains(Queries.CompletionAt(doc, Spec, 10, 3), c => c.Label == "level");
    }

    [Fact]
    public void Go_to_jumps_from_a_path_to_the_section_and_to_the_option()
    {
        AmpleDocument doc = Parse(Song);
        (int line, int col) = Find("osc1.unison.voices");
        Location? option = Queries.FindDefinition(doc, line, col + 14);
        (int vLine, int vCol) = Find("voices 7");
        Assert.Equal(new Location(vLine, vCol, vCol + 6), option);

        AmpleDocument section = Parse(Song.Replace("to osc1.unison.voices", "to osc2", StringComparison.Ordinal));
        string[] lines = Song.Replace("to osc1.unison.voices", "to osc2", StringComparison.Ordinal).Split('\n');
        int modLine = Array.FindIndex(lines, l => l.Contains("to osc2", StringComparison.Ordinal)) + 1;
        Location? header = Queries.FindDefinition(section, modLine, lines[modLine - 1].IndexOf("osc2", StringComparison.Ordinal) + 2);
        (int oLine, int oCol) = Find("osc 2");
        Assert.Equal(new Location(oLine, oCol, oCol + 3), header);
    }

    [Fact]
    public void The_next_number_is_the_highest_written_plus_one()
    {
        // osc 1 and osc 3 are written: the next one is osc 4, never osc 3 again
        AmpleDocument doc = Parse(Song.Replace("osc 2 {", "osc 3 {", StringComparison.Ordinal));
        Assert.Equal("osc 4 {  }", Assert.Single(Queries.CompletionAt(doc, Spec, 10, 3), c => c.Label == "osc").Insert);
    }

    [Fact]
    public void Go_to_finds_the_option_name_from_its_own_position_not_the_first_equal_text()
    {
        // "mod 1 { to osc1.level  level 0.3 }": the path osc1.level contains the word level, the option of mod1 is the second one
        string song = Song.Replace("mod 1 { from env2  to osc1.unison.voices }", "mod 1 { to osc1.level  level 0.3 }", StringComparison.Ordinal)
            .Replace("  osc 2 { wave square  level -6 }", "  osc 2 { wave square  level -6 }\n  mod 2 { from mod1.level }", StringComparison.Ordinal);
        AmpleDocument doc = Parse(song);
        string[] lines = song.Split('\n');
        int line = Array.FindIndex(lines, l => l.Contains("from mod1.level", StringComparison.Ordinal)) + 1;
        Location? at = Queries.FindDefinition(doc, line, lines[line - 1].IndexOf("mod1.level", StringComparison.Ordinal) + 8);
        int modLine = Array.FindIndex(lines, l => l.Contains("to osc1.level  level 0.3", StringComparison.Ordinal)) + 1;
        int want = lines[modLine - 1].IndexOf("level 0.3", StringComparison.Ordinal) + 1;
        Assert.Equal(new Location(modLine, want, want + 5), at);
    }
}
