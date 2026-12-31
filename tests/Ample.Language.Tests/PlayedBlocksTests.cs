using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// The values a block of ample 1 to 4 is played with: the shared table spec-tests/played-blocks/cases.json, which web/lib/test/previews-as-played.test.mjs reads
/// too for the previews of the browser (playedNode).
/// </summary>
public sealed class PlayedBlocksTests
{
    [Fact]
    public void A_block_of_each_version_is_played_with_the_values_of_the_table()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec-tests", "played-blocks", "cases.json")));
        List<string> wrong = [];
        foreach (JsonElement c in doc.RootElement.GetProperty("blocks").EnumerateArray())
        {
            string type = c.GetProperty("type").GetString()!;
            int version = c.GetProperty("version").GetInt32();
            IEnumerable<string> lines = c.GetProperty("params").EnumerateObject().Select(p => "  " + p.Name + " " + p.Value.GetString());
            // a tied note reaches the blocks that take notes: a word for ties is written only then
            string from = Corpus.Spec.Templates[type].Inputs.Any(i => i.Name == "notes") ? "  from n.notes -> notes\n" : string.Empty;
            string song = $"composition \"c\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip n at 1 for 2 {{\n  notes \"1:3:1:60:96;tie=1 2:0:1:60:96;tie=1\"\n}}\n"
                + $"{type} v {{\n{from}{string.Join('\n', lines)}\n}}\n";
            BlockNode played = AmpleVersions.ForBuild(Parser.Parse(song, Corpus.Spec)).Blocks.Single(b => b.Name == "v");
            string expected = Sorted(c.GetProperty("played").EnumerateObject().Select(p => (p.Name, p.Value.GetString()!)));
            string made = Sorted(played.Parameters.Select(p => (p.Name, p.Value.Trim())));
            if (expected != made) wrong.Add($"{type}, ample {version}: the table says {expected}, the build plays {made}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    private static string Sorted(IEnumerable<(string Name, string Value)> values) => string.Join("; ", values.OrderBy(v => v.Name, StringComparer.Ordinal).Select(v => v.Name + " " + v.Value));
}
