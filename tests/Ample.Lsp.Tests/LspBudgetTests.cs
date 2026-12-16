using System.Diagnostics;

namespace Ample.Lsp.Tests;

[CollectionDefinition(LspBudgetTests.Alone, DisableParallelization = true)]
public sealed class LspBudgetGroup
{
}

/// <summary>
/// The editor's real-time budgets (issue 2530): wall-clock limits that state what the person waits for, so they run alone (no other test class beside them)
/// and are tagged Performance, which the quick suite leaves out; a busy runner then cannot fail them through the tests around them.
/// </summary>
[Collection(Alone)]
[Trait("Category", "Performance")]
public sealed class LspBudgetTests
{
    public const string Alone = "LSP budgets (measured alone)";

    private const string Uri = "file:///song.amplet";

    private static object At(int line, int ch) => new { textDocument = new { uri = Uri }, position = new { line, character = ch } };

    [Fact]
    public async Task Budgets_for_a_five_thousand_line_song()
    {
        List<string> parts = ["composition \"big\" { ample 1  tempo 100  master-seed 1 }"];
        for (int i = 0; i < 400; i++)
        {
            parts.Add($"drums d{i} at 1 for 16 {{\n  kit kit/tape\n  pattern beat-A\n  bars 16\n  from p{i}.audio -> trigger\n}}\n"
                + $"piano p{i} pinned@2.0 {{\n  set felt-piano\n  velocity natural\n}}\n"
                + $"midi-clip c{i} {{\n  chords Am F C G\n}}\nbass b{i} {{\n  from c{i}.notes -> notes\n}}\n");
        }

        string big = string.Join('\n', parts);
        Assert.True(big.Count(ch => ch == '\n') > 5000);
        await using LspClient c = await LspClient.StartAsync();
        await c.DiagnosticsAfterOpenAsync(Uri, big);
        Stopwatch sw = Stopwatch.StartNew();
        var where = new { line = 3, character = 0 };
        var edit = new { range = new { start = where, end = where }, text = "  " };
        await c.NotifyAsync("textDocument/didChange", new { textDocument = new { uri = Uri, version = 2 }, contentChanges = new[] { edit } });
        await c.NextAsync("textDocument/publishDiagnostics");
        long diag = sw.ElapsedMilliseconds;
        sw.Restart();
        await c.RequestAsync("textDocument/completion", At(2, 2));
        long completion = sw.ElapsedMilliseconds;
        Console.WriteLine($"5,000-line song: diagnostics after an edit {diag} ms, completion {completion} ms");
        Assert.True(diag < 1000, $"diagnostics took {diag} ms");
        Assert.True(completion < 500, $"completion took {completion} ms");
    }
}
