using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Language.Tests;

/// <summary>Sections inside a block (plan instrument-depth D1): the shared corpus that web/lib/test/sections.test.mjs reads too, the parser and the one edit function.</summary>
public sealed class SectionsTests
{
    private static JsonDocument Read() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "sections", "cases.json")));

    private static string[] Lines(JsonElement e) => [.. e.EnumerateArray().Select(x => x.GetString()!)];

    private static int Indent(string[] lines) => lines[0].Length - lines[0].TrimStart().Length;

    private static JsonObject Shape(SectionNode s) => new()
    {
        ["kind"] = s.Kind,
        ["label"] = s.Label,
        ["path"] = s.Path,
        ["line"] = s.Line,
        ["closeLine"] = s.CloseLine,
        ["params"] = new JsonArray([.. s.Parameters.Select(p => (JsonNode)new JsonArray(p.Name, p.Value, p.Line, p.ValueColumn))]),
        ["sections"] = new JsonArray([.. s.Sections.Select(c => (JsonNode)Shape(c))]),
    };

    private static string Meaning(SectionNode s) =>
        s.Path + "(" + string.Join(';', s.Parameters.Select(p => p.Name + "=" + p.Value)) + ")[" + string.Join(',', s.Sections.Select(Meaning)) + "]";

    [Fact]
    public void Every_text_of_the_corpus_reads_to_the_same_tree_and_problems()
    {
        using Quotes.Scope ample4 = Quotes.For(4);   // the texts are pieces of a song, read by the rule of ample 4 (the web test says the same)
        using JsonDocument doc = Read();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string[] lines = Lines(c.GetProperty("lines"));
            List<SectionProblem> problems = [];
            (SectionNode section, int end) = Sections.Read(lines, 0, Indent(lines), problems);
            string id = c.GetProperty("id").GetString()!;
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(c.GetProperty("tree").GetRawText()), Shape(section)), id + ": " + Shape(section).ToJsonString());
            Assert.Equal(c.GetProperty("endLine").GetInt32(), end);
            Assert.Equal(c.GetProperty("problems").EnumerateArray().Select(p => p.GetString()), problems.Select(p => p.Id));
        }
    }

    [Fact]
    public void The_one_edit_function_writes_what_the_corpus_says()
    {
        using Quotes.Scope ample4 = Quotes.For(4);
        using JsonDocument doc = Read();
        foreach (JsonElement e in doc.RootElement.GetProperty("edits").EnumerateArray())
        {
            // the sections of the corpus stand in a block, as in a song, and as web/lib/test/sections.test.mjs gives them to the twin
            string[] bare = Lines(e.GetProperty("lines"));
            string[] lines = ["synth s {", .. bare, "}"];
            (SectionNode section, _) = Sections.Read(lines, 1, Indent(bare), []);
            SectionNode target = Sections.Find([section], e.GetProperty("path").GetString()!)!;
            int max = e.TryGetProperty("maxLine", out JsonElement m) ? m.GetInt32() : 140;
            IReadOnlyList<TextEdit> edits = Sections.SetOption(lines, target, e.GetProperty("name").GetString()!, e.GetProperty("value").GetString()!, max);
            string after = Edits.Apply(string.Join('\n', lines), edits);
            Assert.Equal(string.Join('\n', ["synth s {", .. Lines(e.GetProperty("expected")), "}"]), after);
        }
    }

    // a block type that takes sections, for these tests only (drum-voice of NT9 is the first real one)
    private static readonly SpecData Spec = Corpus.Spec.WithTemplates([new TemplateSpec(
        "voicebox", "Voice box", "stable", "2.0", false, null, [], [new PortSpec("audio", "audio", false)],
        new Dictionary<string, string> { ["level"] = "0" },
        new Dictionary<string, TemplateParameterSpec> { ["level"] = new("level", "Level", "text", "0", null, false, false) },
        "test")
    {
        Sections = [new SectionSpec("voice", "name", [new SectionSpec("layer", "number", [])]), new SectionSpec("amp", "none", [])],
        SectionsSince = "2.0",
    }]);

    private static AmpleDocument Parse(string body, string header = "voicebox box")
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        return Parser.Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n" + header + " {\n" + body + "}\n", Spec);
    }

    [Theory]
    [InlineData("  voice kick { preset 808  decay 900ms }\n")]
    [InlineData("  voice kick {\n    preset 808\n    decay 900ms\n  }\n")]
    [InlineData("  voice kick { preset 808\n\n    # a comment\n    decay 900ms   # and one here\n  }\n")]
    [InlineData("  # before\n  voice kick {\n    preset 808  decay 900ms }\n")]
    public void One_line_several_lines_and_mixed_are_the_same_section(string body)
    {
        AmpleDocument doc = Parse(body + "  level 3\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode b = doc.Blocks.Single();
        Assert.Equal("voice.kick(preset=808;decay=900ms)[]", Meaning(Assert.Single(b.Sections)));
        Assert.Equal("3", Assert.Single(b.Parameters).Value);   // the flat parameters stay as they were
    }

    [Fact]
    public void Nested_sections_have_paths_and_the_template_decides_what_is_allowed()
    {
        BlockNode b = Parse("  voice kick { layer 1 { wave sine }  layer 2 { wave noise } }\n  amp { attack 1ms }\n").Blocks.Single();
        Assert.Equal(["voice.kick", "voice.kick.layer1", "voice.kick.layer2", "amp"], b.Sections.SelectMany(s => s.All().Prepend(s)).Select(s => s.Path));
        Assert.Contains(Parse("  osc 1 { wave saw }\n").Diagnostics, d => d.Code == "AMP1125" && d.Message.Contains("no section \"osc\"", StringComparison.Ordinal));
        Assert.Contains(Parse("  voice { decay 1 }\n").Diagnostics, d => d.Code == "AMP1125");   // a voice needs a name
        Assert.Contains(Parse("  voice kick { decay 1 }\n  voice kick { decay 2 }\n").Diagnostics, d => d.Code == "AMP1125" && d.Message.Contains("twice", StringComparison.Ordinal));
        Assert.Contains(Parse("  voice kick { decay 1\n").Diagnostics, d => d.Code == "AMP1101");   // the brace of the block closes the section: the block is not closed
    }

    [Fact]
    public void A_block_that_takes_no_sections_refuses_them_clearly_and_a_known_parameter_stays_a_parameter()
    {
        AmpleDocument synth = Parse("  osc 1 { wave saw }\n  mix 30 %\n", "flanger lead");
        Assert.Contains(synth.Diagnostics, d => d.Code == "AMP1124");
        Assert.DoesNotContain(synth.Diagnostics, d => d.Code == "AMP2003" && d.Message.Contains("mix", StringComparison.Ordinal));
        Assert.Empty(synth.Blocks.Single().Sections);
        AmpleDocument pinned = Parse("  voice kick { decay 1 }\n", "voicebox box stable@1.0");
        Assert.Contains(pinned.Diagnostics, d => d.Code == "AMP1124" && d.Message.Contains("since version 2.0", StringComparison.Ordinal));
        Assert.Single(Parse("  voice kick { decay 1 }\n", "voicebox box stable@2.0").Blocks.Single().Sections);
    }

    [Fact]
    public void Without_the_feature_switch_a_section_is_a_clear_not_supported_yet()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped & ~SyntaxFeatures.Sections);   // sections ship; a gate without them still refuses
        AmpleDocument doc = Parser.Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nvoicebox box {\n  voice kick { decay 1 }\n}\n", Spec);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP6020");
        Assert.Empty(doc.Blocks.Single().Sections);
    }

    [Fact]
    public void An_option_of_a_numbered_section_the_song_does_not_have_yet_adds_the_section_in_order()
    {
        const string body = "  band2_hz 300 Hz\n  band 1 { slope 24 }\n  band 3 { gain 2 dB }\n  output { gain -1 dB }\n";
        AmpleDocument doc = Parse(body, "peq p");
        string text = string.Join('\n', doc.Lines);
        EditResult add = Edits.SetParameter(doc, "p", "band7.hz", "5000 Hz", Spec);
        Assert.True(add.Ok, add.Error);
        string next = Edits.Apply(text, add.Edits);
        // after the last band section of a lower number, as one line; the rest of the block is untouched
        Assert.Contains("  band 3 { gain 2 dB }\n  band 7 { hz 5000 Hz }\n  output { gain -1 dB }", next, StringComparison.Ordinal);
        // the next option goes into the section that now exists
        AmpleDocument again = Parse("  band 1 { slope 24 }\n  band 7 { hz 5000 Hz }\n", "peq p");
        EditResult more = Edits.SetParameter(again, "p", "band7.gain", "3 dB", Spec);
        Assert.Contains("  band 7 { hz 5000 Hz  gain 3 dB }", Edits.Apply(string.Join('\n', again.Lines), more.Edits), StringComparison.Ordinal);
        // band 2 goes between band 1 and band 3
        EditResult two = Edits.SetParameter(doc, "p", "band2.gain", "-3 dB", Spec);
        Assert.Contains("  band 1 { slope 24 }\n  band 2 { gain -3 dB }\n  band 3", Edits.Apply(text, two.Edits), StringComparison.Ordinal);
        // not a section of the template, an option the section does not have, and an empty value add nothing
        Assert.False(Edits.SetParameter(doc, "p", "wing7.hz", "5000 Hz", Spec).Ok);
        Assert.False(Edits.SetParameter(doc, "p", "band7.nonsense", "1", Spec).Ok);
        Assert.Empty(Edits.SetParameter(doc, "p", "band7.hz", string.Empty, Spec).Edits);
    }

    [Fact]
    public void The_edits_of_every_writer_go_through_the_section_edit_function()
    {
        const string body = "  # a comment\n  voice kick { preset 808  decay 900ms }\n  voice snare {\n    tone 200\n  }\n  level 1\n";
        AmpleDocument doc = Parse(body);
        string text = string.Join('\n', doc.Lines);
        EditResult set = Edits.SetParameter(doc, "box", "voice.kick.decay", "1.5 s");
        Assert.True(set.Ok, set.Error);
        Assert.Contains("  voice kick { preset 808  decay 1.5 s }", Edits.Apply(text, set.Edits), StringComparison.Ordinal);
        EditResult add = Edits.SetParameter(doc, "box", "voice.snare.noise", "on");
        Assert.Contains("    tone 200\n    noise on\n  }", Edits.Apply(text, add.Edits), StringComparison.Ordinal);
        EditResult removed = Edits.RemoveParameter(doc, "box", "voice.kick.preset");
        Assert.Contains("  voice kick { decay 900ms }", Edits.Apply(text, removed.Edits), StringComparison.Ordinal);
        EditResult flat = Edits.SetParameter(doc, "box", "level", "2");
        string flatText = Edits.Apply(text, flat.Edits);
        Assert.Contains("  level 2", flatText, StringComparison.Ordinal);
        Assert.Contains("  voice kick { preset 808  decay 900ms }", flatText, StringComparison.Ordinal);   // a flat edit leaves the sections byte for byte
        Assert.False(Edits.SetParameter(doc, "box", "voice.hat.decay", "1").Ok);
        // the formatter keeps the author's layout of the sections
        string formatted = Formatter.Format(text, Spec);
        Assert.Contains("  voice kick { preset 808  decay 900ms }", formatted, StringComparison.Ordinal);
        Assert.Contains("  voice snare {\n    tone 200\n  }", formatted, StringComparison.Ordinal);
    }
}
