using System.Text.Json.Nodes;

namespace Ample.Lsp.Tests;

/// <summary>The line actions (Ample.Language.LineActions) as code actions: what the web editor and Remix show in their quick actions and run from the gutter.</summary>
public sealed class NoteLineActionsLspTests
{
    private const string Uri = "file:///notes.amplet";

    private const string Song = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes 1:0:1:45:100 1:2:1:45:90\n  bars 2\n}\n";

    private static async Task<JsonArray> ActionsAt(LspClient c, int line) => (JsonArray)(await c.RequestAsync("textDocument/codeAction", new
    {
        textDocument = new { uri = Uri },
        range = new { start = new { line, character = 4 }, end = new { line, character = 4 } },
        context = new { diagnostics = Array.Empty<object>() },
    }))!;

    [Fact]
    public async Task A_notes_line_offers_expand_with_its_id_count_and_question_and_an_edit_of_the_whole_line()
    {
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, Song);
        JsonNode expand = (await ActionsAt(c, 3)).First(a => (string?)a!["data"]?["id"] == "notes.expand")!;
        Assert.Equal("Expand notes", (string?)expand["title"]);
        Assert.Equal("refactor.rewrite", (string?)expand["kind"]);
        Assert.Equal(2, (int)expand["data"]!["items"]!);
        Assert.Equal("Expand 2 notes into 2 lines?", (string?)expand["data"]!["question"]);
        JsonNode edit = expand["edit"]!["changes"]![Uri]![0]!;
        Assert.Equal(3, (int)edit["range"]!["start"]!["line"]!);
        Assert.Equal(0, (int)edit["range"]!["start"]!["character"]!);
        Assert.Equal(3, (int)edit["range"]!["end"]!["line"]!);
        Assert.Equal("  notes 1:0:1:45:100 1:2:1:45:90".Length, (int)edit["range"]!["end"]!["character"]!);
        Assert.Equal("  notes {\n    note A2  at 1:0  len 1  vel 100\n    note A2  at 1:2  len 1  vel 90\n  }", (string?)edit["newText"]);
    }

    [Fact]
    public async Task An_expanded_block_offers_collapse_from_a_note_line()
    {
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, Song.Replace("  notes 1:0:1:45:100 1:2:1:45:90", "  notes {\n    note A2  at 1:0  len 1  vel 100\n  }", StringComparison.Ordinal));
        JsonNode collapse = (await ActionsAt(c, 4)).First(a => (string?)a!["data"]?["id"] == "notes.collapse")!;
        JsonNode edit = collapse["edit"]!["changes"]![Uri]![0]!;
        Assert.Equal(3, (int)edit["range"]!["start"]!["line"]!);
        Assert.Equal(5, (int)edit["range"]!["end"]!["line"]!);
        Assert.Equal("  notes 1:0:1:45:100", (string?)edit["newText"]);
    }
}
