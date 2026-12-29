namespace Ample.Language.Tests;

/// <summary>The keyword <c>default</c> of ample 2: the template's default, a reserved word that no template lists as a choice.</summary>
public sealed class DefaultKeywordTests
{
    private const string Song1 = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n";
    private const string Song2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static IEnumerable<string> Choices(IEnumerable<SectionSpec> specs, string path) =>
        specs.SelectMany(s => (s.Options ?? []).Where(o => (o.Choices ?? []).Contains(DefaultKeyword.Word)).Select(o => $"{path}{s.Kind}.{o.Name}")
            .Concat(Choices(s.Sections, $"{path}{s.Kind}.")));

    [Fact]
    public void No_template_lists_default_as_a_choice()
    {
        List<string> found = [];
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values)
        {
            found.AddRange(t.ParameterSpecs.Values.Where(p => (p.Options ?? []).Contains(DefaultKeyword.Word)).Select(p => $"{t.Id}.{p.Name}"));
            found.AddRange(Choices(t.Sections, t.Id + "."));
        }

        Assert.Empty(found);
    }

    [Fact]
    public void Default_reads_as_the_template_default_in_ample_2_and_as_the_word_in_ample_1()
    {
        const string body = "reverb r {\n  size default\n  mix \"default\"\n}\n";
        AmpleDocument one = Parse(Song1 + body);
        Assert.Equal("default", one.Blocks[0].Parameters.Single(p => p.Name == "size").Value);
        AmpleDocument two = Parse(Song2 + body);
        Parameter size = two.Blocks[0].Parameters.Single(p => p.Name == "size");
        Assert.Equal(Corpus.Spec.Templates["reverb"].Parameters["size"], size.Value);
        Assert.Equal("default", size.Written);
        Assert.Equal("default", two.Blocks[0].Parameters.Single(p => p.Name == "mix").Value);   // quoted: the plain word
    }

    [Fact]
    public void The_shared_corpus_reads_the_same_as_in_the_browser()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        string path = Path.Combine(Corpus.Root, "spec-tests", "statements", "default-cases.json");
        using System.Text.Json.JsonDocument corpus = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        foreach (System.Text.Json.JsonElement c in corpus.RootElement.EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            AmpleDocument doc = Parse(string.Join('\n', c.GetProperty("song").EnumerateArray().Select(l => l.GetString())) + "\n");
            BlockNode block = doc.Blocks.Single(b => b.Line == c.GetProperty("header").GetInt32());
            // the browser leaves an option written as default out and falls back to the option's default; here it carries that default with Written "default"
            string read = string.Join(" | ", block.Sections.Select(s => s.Path + ": " + string.Join(", ", s.Parameters.Where(p => p.Written != DefaultKeyword.Word)
                .Select(p => p.Name + "=" + p.Value))));
            string expected = string.Join(" | ", c.GetProperty("sections").EnumerateArray().Select(s => s[0].GetString() + ": "
                + string.Join(", ", s[1].EnumerateObject().Select(o => o.Name + "=" + o.Value.GetString()))));
            Assert.True(expected == read, $"{id}: expected {expected}, read {read}");
        }
    }

    [Fact]
    public void A_setting_without_a_template_default_is_left_out()
    {
        AmpleDocument two = Parse(Song2 + "speech s {\n  text \"hi\"\n  phonemes default\n}\n");
        Assert.DoesNotContain(two.Blocks[0].Parameters, p => p.Name == "phonemes");
    }

    [Fact]
    public void A_section_option_written_default_takes_the_option_default()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        AmpleDocument two = Parse(Song2 + "peq p {\n  band 3 { type default  hz 900 Hz }\n}\n");
        SectionNode band = Assert.Single(two.Blocks[0].Sections);
        Parameter type = band.Parameters.Single(p => p.Name == "type");
        Assert.Equal("auto", type.Value);
        Assert.Equal("default", type.Written);
        Assert.DoesNotContain(two.Diagnostics, d => d.Severity == Severity.Error);
    }
}

/// <summary>From ample 2, <c>default</c> names no block and no section (AMP1141); migrating renames it with every line that reads it.</summary>
public sealed class DefaultNameTests
{
    // with a seed of its own: without one the name is what the drums draw from, and the migration refuses the rename (AmpleMigrationReviewTests)
    private const string Wired = "drums default at 1 for 4 {\n  kit 808\n  seed 5\n}\nreverb r {\n  from default.audio -> audio\n}\n"
        + "master master {\n  from r.audio -> audio\n}\nlayout default 10 20\n";

    private const string Song1 = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    [Fact]
    public void A_block_named_default_is_an_error_in_ample_2_only()
    {
        Assert.DoesNotContain(Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n" + Wired).Diagnostics, d => d.Code == "AMP1141");
        Diagnostic d = Assert.Single(Parse("composition \"x\" { ample 2  tempo 100  master-seed 1 }\n" + Wired).Diagnostics, d => d.Code == "AMP1141");
        Assert.Equal(2, d.Line);
    }

    [Fact]
    public void A_section_named_default_is_an_error_in_ample_2()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        AmpleDocument two = Parse("composition \"x\" { ample 2  tempo 100  master-seed 1 }\ndrums d at 1 for 1 {\n  pattern \"default:x...\"\n"
            + "  voice default { preset 808-kick }\n}\n");
        Assert.Contains(two.Diagnostics, d => d.Code == "AMP1141" && d.Line == 4);
    }

    [Fact]
    public void Migrating_renames_a_block_named_default_and_every_line_that_reads_it()
    {
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n" + Wired;
        AmpleDocument before = Parse(song);
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.Contains("drums default-1 at 1 for 4 {", plan.Text, StringComparison.Ordinal);
        Assert.Contains("  from default-1.audio -> audio", plan.Text, StringComparison.Ordinal);
        Assert.Contains("layout default-1 10 20", plan.Text, StringComparison.Ordinal);
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(AmpleVersions.Current, AmpleVersions.Of(after));
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(before.Blocks.Select(b => b.Froms.Count), after.Blocks.Select(b => b.Froms.Count));
        Assert.Equal("default-1", after.Blocks[1].Froms.Single().Block);
    }

    // ample 1 reads a value written default as the word: speech says "default", a section choice that does not take the word is AMP1125;
    // the migration writes "default", which ample 2 reads as the same word, so the song reads (and fails) as before
    [Theory]
    [InlineData("speech s at 1 for 1 {\n  text default\n}\n", "  text \"default\"")]
    [InlineData("speech s at 1 for 1 {\n  phonemes default\n}\n", "  phonemes \"default\"")]
    [InlineData("sampler p at 1 for 1 {\n  file samples/x.wav\n  loop { mode default }\n}\n", "  loop { mode \"default\" }")]
    [InlineData("synth s at 1 for 1 {\n  osc 1 { wave default  level -6 dB }\n}\n", "  osc 1 { wave \"default\"  level -6 dB }")]
    [InlineData("chorus c at 1 for 1 {\n  rate default\n}\n", "  rate \"default\"")]
    public void Migrating_writes_a_value_written_default_as_the_quoted_word(string block, string line)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        string song = Song1 + block;
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.Contains(line + "\n", plan.Text, StringComparison.Ordinal);
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(AmpleVersions.Current, AmpleVersions.Of(after));
        string[] errors1 = [.. Parse(song).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code).Order(StringComparer.Ordinal)];
        Assert.Equal(errors1, after.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_migrated_speech_text_default_says_the_word()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Song1 + "speech s at 1 for 1 {\n  text default\n}\n", Corpus.Spec);
        Assert.Equal("default", Parse(plan.Text).Blocks.Single().Parameters.Single(p => p.Name == "text").Value.Trim());
    }
}
