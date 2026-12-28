using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// The 1.x ranges of compressor, chorus, gate and limiter without sections: an ample 1 song keeps the cut of 0.1.32 (warning AMP2021), its migration writes the
/// cut value, an ample 2 song is refused at build (AMP5351). spec-tests/old-ranges/cuts.json is shared with web/lib/test/old-ranges.test.mjs.
/// </summary>
public sealed class OldRangesTests
{
    private static string Song(int version, string body) =>
        $"composition \"r\" {{ ample {version}  tempo 120  master-seed 1 }}\n\ncompressor c {{\n{body}}}\n";

    [Fact]
    public void Every_row_of_the_shared_table_is_cut_the_same()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "old-ranges", "cuts.json")));
        foreach (JsonElement row in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string type = row[0].GetString()!, name = row[1].GetString()!, value = row[2].GetString()!;
            (_, double min, double max) = OldRanges.Of(type).Single(r => r.Name == name);
            Assert.Equal(row[3].ValueKind == JsonValueKind.Null ? null : row[3].GetString(), OldRanges.Cut(value, min, max));
        }
    }

    [Fact]
    public void An_ample_1_song_is_warned_builds_the_cut_and_migrates_to_it()
    {
        string old = Song(1, "  ratio 30\n  attack 600 ms\n");
        AmpleDocument doc = Parser.Parse(old, Corpus.Spec);
        Assert.Equal(2, doc.Diagnostics.Count(d => d.Code == "AMP2021"));   // ratio 30 is inside the 2.0 range (0.4 to 30), but not inside 1 to 20
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1133");
        BlockNode built = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "c");
        Assert.Equal("20", built.Parameters.Single(p => p.Name == "ratio").Value);
        Assert.Equal("500 ms", built.Parameters.Single(p => p.Name == "attack").Value);
        string migrated = AmpleMigration.Plan(old, Corpus.Spec, to: 2).Text;
        Assert.Equal(Song(2, "  ratio 20\n  attack 500 ms\n"), migrated);
        Assert.DoesNotContain(Parser.Parse(migrated, Corpus.Spec).Diagnostics, d => d.Code is "AMP2021" or "AMP1133");
    }

    [Fact]
    public void An_ample_2_song_is_told_before_the_build_refuses_it()
    {
        Diagnostic refused = Assert.Single(Parser.Parse(Song(2, "  ratio 30\n"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2291");
        Assert.Equal(Severity.Error, refused.Severity);
        Assert.Contains("1 to 20", refused.Message, StringComparison.Ordinal);
        Assert.Single(Parser.Parse(Song(4, "  attack 600 ms\n"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2291");
        string chorus = "composition \"r\" { ample 4  tempo 120  master-seed 1 }\n\nchorus c {\n  depth 25\n}\n";
        Assert.Single(Parser.Parse(chorus, Corpus.Spec).Diagnostics, d => d.Code == "AMP2291");
        Assert.DoesNotContain(Parser.Parse(chorus.Replace("25", "15", StringComparison.Ordinal), Corpus.Spec).Diagnostics, d => d.Code == "AMP2291");
        Assert.DoesNotContain(Parser.Parse(Song(1, "  ratio 30\n"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2291");   // ample 1 plays the cut
        Assert.DoesNotContain(Parser.Parse(Song(2, "  enabled off\n  ratio 30\n"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2291");
        Assert.DoesNotContain(Parser.Parse(Song(2, "  ratio auto(1:30, 2:2)\n"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2291");   // a curve is not refused
    }

    /// <summary>A block of a component or module file follows the version of that file, for the build and so for the check.</summary>
    [Theory]
    [InlineData(4, 1, false)]   // an old file in a new song: the build cuts the value
    [InlineData(4, 2, true)]
    [InlineData(1, 2, true)]    // a newer file in an old song: the build refuses it
    [InlineData(1, 1, false)]
    public void The_check_follows_the_version_of_the_file_a_block_came_from(int song, int file, bool refused)
    {
        ParseOptions options = new() { BlockVersions = new Dictionary<string, int> { ["c"] = file } };
        Assert.Equal(refused, Parser.Parse(Song(song, "  ratio 30\n"), Corpus.Spec, options).Diagnostics.Any(d => d.Code == "AMP2291"));
    }

    [Fact]
    public void The_cut_is_left_alone_in_ample_2_with_sections_or_when_the_block_is_off()
    {
        Assert.DoesNotContain(Parser.Parse(Song(2, "  ratio 30\n"), Corpus.Spec).Diagnostics, d => d.Code == "AMP2021");   // ample 2: the build refuses it
        string off = Song(1, "  enabled off\n  ratio 30\n");
        Assert.Equal("30", AmpleVersions.ForBuild(Parser.Parse(off, Corpus.Spec)).Blocks.Single(b => b.Name == "c").Parameters.Single(p => p.Name == "ratio").Value);
    }
}
