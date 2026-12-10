using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Language.Tests;

/// <summary>The sections the parser gives a synth block when other text shares their lines (#1815): the corpus spec-tests/block-sections/cases.json,
/// which web/lib/test/block-sections.test.mjs reads for the editor's reader of the web (blockSections).</summary>
public sealed class BlockSectionsCorpusTests
{
    private const string Head = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nsynth lead {\n";

    [Fact]
    public void The_parser_gives_the_sections_the_corpus_lists()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "block-sections", "cases.json")));
        List<string> wrong = [];
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string body = string.Join('\n', c.GetProperty("body").EnumerateArray().Select(l => l.GetString())) + "\n";
            AmpleDocument song;
            using (SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections)) song = Parser.Parse(Head + body + "}\n", Corpus.Spec);
            BlockNode block = song.Blocks.Single(b => b.Name == "lead");
            const int header = 2;
            JsonArray got = [.. block.Sections.Select(s => (JsonNode)new JsonArray(s.Path, s.Line - header, s.CloseLine - header))];
            if (!JsonNode.DeepEquals(JsonNode.Parse(c.GetProperty("sections").GetRawText()), got)) wrong.Add(c.GetProperty("id").GetString() + ": " + got.ToJsonString());
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }
}
