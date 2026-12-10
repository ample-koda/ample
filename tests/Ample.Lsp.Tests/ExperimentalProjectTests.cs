using System.Text.Json.Nodes;

namespace Ample.Lsp.Tests;

/// <summary>The experimental list of the project settings reaches the language server: the same diagnostics as the command line (a shipped name changes nothing, an unknown one warns).</summary>
public sealed class ExperimentalProjectTests
{
    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nfilter f {\n  model ladder\n  cutoff 800 Hz\n}\n";

    private static async Task<string[]> CodesAsync(IReadOnlyList<string>? project)
    {
        await using LspClient client = await LspClient.StartAsync(projectExperimental: () => project);
        JsonArray found = await client.DiagnosticsAfterOpenAsync("file:///experimental.amplet", Song);
        return [.. found.Select(d => (string)d!["code"]!).Where(c => c.StartsWith("AMP60", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
    }

    // every feature ships (owner, 2026-12-10): with or without the setting the filter model parses without a gate code
    [Fact]
    public async Task A_shipped_name_in_the_project_setting_is_accepted_in_the_editor_and_changes_nothing() => Assert.Empty(await CodesAsync(["sections"]));

    [Fact]
    public async Task Without_the_setting_the_shipped_feature_is_on() => Assert.Empty(await CodesAsync(null));

    [Fact]
    public async Task An_unknown_name_is_a_warning_in_the_editor() => Assert.Contains("AMP6022", await CodesAsync(["sectons"]));
}

public sealed class ChokeSelfQuickFixTests
{
    [Fact]
    public async Task The_editor_offers_the_quick_fix_that_writes_self_on()
    {
        const string Text = "composition \"c\" { ample 1  tempo 120  master-seed 1 }\n\nsampler p at 1 for 1 {\n  zone 1 { file samples/a.wav }\n  choke { self }\n}\n";
        await using LspClient c = await LspClient.StartAsync(projectExperimental: () => ["sections"]);
        await c.DiagnosticsAfterOpenAsync("file:///choke.amplet", Text);
        JsonArray actions = (JsonArray)(await c.RequestAsync("textDocument/codeAction", new
        {
            textDocument = new { uri = "file:///choke.amplet" },
            range = new { start = new { line = 4, character = 0 }, end = new { line = 4, character = 0 } },
            context = new { diagnostics = Array.Empty<object>() },
        }))!;
        JsonNode fix = actions.First(a => (string?)a!["title"] == "Write \"self on\"")!;
        Assert.Equal("quickfix", (string?)fix["kind"]);
        Assert.Equal(" on", (string?)fix["edit"]!["changes"]!["file:///choke.amplet"]![0]!["newText"]);
    }
}
