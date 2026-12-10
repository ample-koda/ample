using System.Text.Json.Nodes;

namespace Ample.Lsp.Tests;

/// <summary>The drum line actions (Ample.Language.DrumLineActions) as code actions, and the folding range of an expanded pattern.</summary>
public sealed class DrumLineActionsLspTests
{
    private const string Uri = "file:///drums.amplet";

    private const string Song = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n  pattern kick:x...x... snare:....x...\n}\n";

    private const string Expanded = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n  pattern {\n"
        + "    #      1    2\n    kick   x... x...\n    snare  .... x...\n  }\n}\n";

    private static async Task<JsonArray> ActionsAt(LspClient c, int line) => (JsonArray)(await c.RequestAsync("textDocument/codeAction", new
    {
        textDocument = new { uri = Uri },
        range = new { start = new { line, character = 4 }, end = new { line, character = 4 } },
        context = new { diagnostics = Array.Empty<object>() },
    }))!;

    [Fact]
    public async Task A_pattern_line_offers_expand_and_the_expanded_pattern_collapse_and_the_separator()
    {
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, Song);
        JsonNode expand = (await ActionsAt(c, 3)).First(a => (string?)a!["data"]?["id"] == "drums.expand")!;
        Assert.Equal("Expand pattern", (string?)expand["title"]);
        Assert.Equal(Expanded.Split('\n')[3..8], ((string)expand["edit"]!["changes"]![Uri]![0]!["newText"]!).Split('\n'));

        await c.DiagnosticsAfterOpenAsync(Uri, Expanded);
        JsonArray inside = await ActionsAt(c, 5);
        JsonNode collapse = inside.First(a => (string?)a!["data"]?["id"] == "drums.collapse")!;
        Assert.Equal("  pattern kick:x...x... snare:....x...", (string?)collapse["edit"]!["changes"]![Uri]![0]!["newText"]);
        Assert.Contains(inside, a => (string?)a!["title"] == "Beats split by |");
    }

    [Fact]
    public async Task An_expanded_pattern_folds_on_its_own()
    {
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, Expanded);
        JsonArray folds = (JsonArray)(await c.RequestAsync("textDocument/foldingRange", new { textDocument = new { uri = Uri } }))!;
        Assert.Contains(folds, f => (int)f!["startLine"]! == 3 && (int)f["endLine"]! == 6);
    }
}
