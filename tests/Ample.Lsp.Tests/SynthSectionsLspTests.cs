using System.Text.Json.Nodes;

namespace Ample.Lsp.Tests;

/// <summary>A plain synth becomes one with sections from the source: the way of Lite, which has no window for a synth.</summary>
public sealed class SynthSectionsLspTests
{
    private const string Uri = "file:///synth.amplet";

    private const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\nsynth lead {\n  wave square\n  gain -9 dB\n}\n\nsynth big {\n  osc 1 { wave saw }\n}\n";

    private static async Task<JsonNode?> ActionAt(LspClient c, int line) => ((JsonArray)(await c.RequestAsync("textDocument/codeAction", new
    {
        textDocument = new { uri = Uri },
        range = new { start = new { line, character = 0 }, end = new { line, character = 0 } },
        context = new { diagnostics = Array.Empty<object>() },
    }))!).FirstOrDefault(a => (string?)a!["data"]?["id"] == "synth.sections");

    [Fact]
    public async Task The_line_of_a_plain_synth_offers_it_with_a_question_and_a_synth_with_sections_does_not()
    {
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, Song);
        JsonNode action = (await ActionAt(c, 2))!;
        Assert.Contains("can change a little", (string?)action["data"]!["question"], StringComparison.Ordinal);
        Assert.Equal("Make it", (string?)action["data"]!["go"]);
        JsonNode edit = action["edit"]!["changes"]![Uri]![0]!;
        Assert.Equal(2, (int)edit["range"]!["start"]!["line"]!);
        Assert.Equal(5, (int)edit["range"]!["end"]!["line"]!);
        string made = (string)edit["newText"]!;
        Assert.StartsWith("synth lead {\n  gain -9 dB\n  osc 1 { wave square", made, StringComparison.Ordinal);
        Assert.EndsWith("\n}", made, StringComparison.Ordinal);
        Assert.Null(await ActionAt(c, 7));
    }
}
