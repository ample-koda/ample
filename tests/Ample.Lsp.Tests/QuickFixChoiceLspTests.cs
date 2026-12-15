using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Lsp.Tests;

/// <summary>
/// A problem with more than one fix gives one code action per fix, each with its own edit, in order (VS Code, the web Studio and Remix list them):
/// the second action is the second edit. data.autofix tells an autofix from a suggestion (AMP2049: Add tail, then Use auto span).
/// </summary>
public sealed class QuickFixChoiceLspTests
{
    private const string Uri = "file:///fixes.amplet";

    private const string Head = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n";

    private static async Task<List<JsonNode>> FixesAt(LspClient c, int line) => [.. ((JsonArray)(await c.RequestAsync("textDocument/codeAction", new
    {
        textDocument = new { uri = Uri },
        range = new { start = new { line, character = 0 }, end = new { line, character = 0 } },
        context = new { diagnostics = Array.Empty<object>() },
    }))!).Where(a => (string?)a!["kind"] == "quickfix").Select(a => a!)];

    private static string NewText(JsonNode action) => (string)action["edit"]!["changes"]![Uri]![0]!["newText"]!;

    [Fact]
    public async Task The_second_fix_of_the_default_kit_writes_the_second_kit()
    {
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, Head + "drums d at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n");
        List<JsonNode> fixes = await FixesAt(c, 1);
        Assert.Equal(["Write kit ample-circuit", "Write kit ample-legacy-v0.1.32"], fixes.Select(a => (string?)a["title"]));
        Assert.Equal("  kit ample-circuit\n", NewText(fixes[0]));
        Assert.Equal("  kit ample-legacy-v0.1.32\n", NewText(fixes[1]));
        Assert.All(fixes, a => Assert.True((bool)a["data"]!["autofix"]!));
    }

    [Fact]
    public async Task A_span_hint_offers_the_tail_as_the_autofix_and_for_auto_as_a_suggestion()
    {
        await using LspClient c = await LspClient.StartAsync();
        string song = Head + "midi-clip m {\n  notes 1:0:4:60:100 2:0:4:62:100\n}\nsynth s at 1 for 3 {\n  wave sine\n  from m.notes -> notes\n}\n";
        await c.DiagnosticsAfterOpenAsync(Uri, song);
        List<JsonNode> fixes = await FixesAt(c, 4);
        Assert.Equal(["Add tail 1bar", "Use auto span"], fixes.Select(a => (string?)a["title"]));
        Assert.Equal("  tail 1bar\n", NewText(fixes[0]));
        Assert.Equal("auto", NewText(fixes[1]));
        Assert.True((bool)fixes[0]["data"]!["autofix"]!);
        Assert.False((bool)fixes[1]["data"]!["autofix"]!);
        Assert.False((bool)fixes[1]["isPreferred"]!);
    }

    [Fact]
    public async Task A_song_without_a_version_offers_the_migration_first_and_the_plain_version_second()
    {
        // owner 2026-12-15: writing the current version alone can change the sound, so the migration (sound stays) comes first
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, "composition \"x\" { tempo 120  master-seed 1 }\n");
        List<JsonNode> fixes = await FixesAt(c, 0);
        Assert.Equal([$"Migrate to {AmpleVersions.Stated} (sound stays)", $"Add {AmpleVersions.Stated} (sound may change)"], fixes.Select(a => (string?)a["title"]));
        Assert.Contains(AmpleVersions.Stated, NewText(fixes[1]), StringComparison.Ordinal);
    }
}
