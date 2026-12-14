using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// Choice words (issue 1837 steps 3 and 7): every template refuses a word a choice does not take in ample 2 (AMP2104); an ample 1 song keeps the reading of 0.1.32
/// (spec/old-choices.json) and its migration writes that choice. A word 0.1.32 refused stays refused.
/// </summary>
public sealed class OldChoicesTests
{
    [Fact]
    public void The_compiled_table_is_the_one_of_spec_old_choices_json() => Assert.Equal(
        File.ReadAllText(Path.Combine(Corpus.Root, "spec", "old-choices.json")).ReplaceLineEndings("\n").TrimEnd(),
        OldChoicesData.Json.ReplaceLineEndings("\n"));

    private static string Song(int version, string body) =>
        $"composition \"c\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nfade f {{\n  start 1\n  length 1\n{body}}}\n";

    // owner V2 (review of #2021): a form the renderer reads in every version and no choice word equals (vibrato 50, sync 3/8, unit oct)
    // is taken by an ample 2 song too, and the migration leaves it as written
    [Fact]
    public void A_kept_form_is_taken_in_ample_2_and_migrates_as_written()
    {
        static string Kept(int version) =>
            $"composition \"c\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nautotune a {{\n  method spectral\n  vibrato 50\n}}\n\n"
            + "tremolo t {\n  sync 3/8\n}\n\ncurve c {\n  unit oct\n}\n";
        foreach (int version in new[] { 1, 2 })
            Assert.DoesNotContain(Parser.Parse(Kept(version), Corpus.Spec).Diagnostics, d => d.Code == "AMP2104");
        Assert.Equal(Kept(2), AmpleMigration.Plan(Kept(1), Corpus.Spec, to: 2).Text);
        Assert.True(OldChoices.Keeps("autotune", "vibrato", "50"));
        Assert.False(OldChoices.Keeps("autotune", "vibrato", "wobble"));
        Assert.Contains(Parser.Parse(Kept(2).Replace("vibrato 50", "vibrato wobble", StringComparison.Ordinal), Corpus.Spec).Diagnostics, d => d.Code == "AMP2104");
    }

    [Fact]
    public void An_ample_1_fade_keeps_the_reading_of_0_1_32_and_migrates_to_it()
    {
        string old = Song(1, "  direction inn\n  shape linear\n");
        AmpleDocument doc = Parser.Parse(old, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Code == "AMP2104");
        BlockNode built = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "f");
        Assert.Equal("out", built.Parameters.Single(p => p.Name == "direction").Value);
        Assert.Equal("lin", built.Parameters.Single(p => p.Name == "shape").Value);
        string migrated = AmpleMigration.Plan(old, Corpus.Spec, to: 2).Text;
        Assert.Equal(Song(2, "  direction out\n  shape lin\n"), migrated);
        Assert.DoesNotContain(Parser.Parse(migrated, Corpus.Spec).Diagnostics, d => d.Code is "AMP2104" or "AMP1133");
    }

    [Fact]
    public void Ample_2_refuses_the_word_and_a_word_0_1_32_refused_stays_refused()
    {
        Assert.Equal(2, Parser.Parse(Song(2, "  direction inn\n  shape linear\n"), Corpus.Spec).Diagnostics.Count(d => d.Code == "AMP2104"));
        Assert.Contains(Parser.Parse(Song(1, "  shape curvy\n"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2104");
    }

    [Fact]
    public void A_template_that_came_after_0_1_32_is_strict_in_ample_1_too()
    {
        Assert.True(OldChoices.Strict(1, "ringmod", "shape"));
        Assert.True(OldChoices.Strict(1, "sampler", "ties"));
        Assert.False(OldChoices.Strict(1, "fade", "direction"));
        Assert.True(OldChoices.Strict(2, "fade", "direction"));
    }

    [Fact]
    public void Every_row_lists_the_choices_its_template_takes_now()
    {
        foreach ((string type, string name, OldChoices.Rule rule) in OldChoices.All)
        {
            Assert.Equal(Corpus.Spec.Templates[type].ParameterSpecs[name].Options, rule.Options);
            Assert.True(rule.Else is null || rule.Options.Contains(rule.Else), $"{type} {name}");
        }
    }

    [Fact]
    public void Every_shared_case_is_read_as_0_1_32_read_it()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "old-choices", "cases.json")));
        foreach (JsonElement row in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string type = row[0].GetString()!, name = row[1].GetString()!, word = row[2].GetString()!;
            BlockNode block = new() { Type = type, Name = "b" };
            foreach (JsonProperty other in row[3].EnumerateObject()) block.Parameters.Add(new Parameter(other.Name, other.Value.GetString()!, 0));
            string? expected = row[4].ValueKind == JsonValueKind.Null ? null : row[4].GetString();
            bool quoted = word.Length > 1 && word[0] == '"' && word[^1] == '"';   // a word in quotes is written with them
            Assert.True(expected == OldChoices.ReadAs(type, name, quoted ? word[1..^1] : word, block, quoted), $"{type} {name} {word}");
        }
    }
}
