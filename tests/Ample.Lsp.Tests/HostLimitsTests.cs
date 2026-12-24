using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Lsp.Tests;

/// <summary>The language server for strangers (security finding 164): it computes in the turn of the host, with an allowance, and keeps to the size of a text.</summary>
public sealed class HostLimitsTests
{
    private const string Uri = "file:///song.amplet";

    private const string Heavy = """
        composition "t" { ample 4  tempo 120  master-seed 1 }
        settings {
          limits.fuel 100000000
        }
        helper work(Notes s) -> Notes {
          var x = 0
          for i in 0..9000 {
            for j in 0..9000 {
              x = x + 1
            }
          }
          return s
        }
        midi-clip theme at 1 for 1 {
          notes 1:0:1:60:100
        }
        midi-clip high at 1 for auto {
          notes theme.notes |> work()
        }
        """;

    private sealed class Turns
    {
        public int Held;
        public int Taken;

        public Task<IDisposable> Enter(CancellationToken cancellation)
        {
            Interlocked.Increment(ref Held);
            Interlocked.Increment(ref Taken);
            return Task.FromResult<IDisposable>(new Back(this));
        }

        private sealed class Back(Turns turns) : IDisposable
        {
            public void Dispose() => Interlocked.Decrement(ref turns.Held);
        }
    }

    private static LspHostLimits Limits(Turns turns) =>
        new(turns.Enter, () => new EvaluationAllowance(200_000, TimeSpan.FromHours(1), 1L << 40), MaxQueued: 4, MaxTextLength: 2_000, MaxOpenText: 3_000, "AMPL905");

    private static object Open(string uri, string text) => new { textDocument = new { uri, languageId = "amplet", version = 1, text } };

    private static string[] Codes(JsonNode published) => [.. published["diagnostics"]!.AsArray().Select(d => (string)d!["code"]!)];

    [Fact]
    public async Task A_song_that_never_ends_gets_its_answer_and_the_connection_lives_on()
    {
        Turns turns = new();
        await using LspClient client = await LspClient.StartAsync(hostLimits: Limits(turns));
        await client.NotifyAsync("textDocument/didOpen", Open(Uri, Heavy));
        Assert.Contains("AMP5701", Codes(await client.DiagnosticsAsync(Uri)));
        Assert.NotNull(await client.RequestAsync("textDocument/documentSymbol", new { textDocument = new { uri = Uri } }));
        Assert.True(turns.Taken >= 3);   // initialize, the document, the symbols
        Assert.Equal(0, turns.Held);
    }

    [Fact]
    public async Task The_turn_is_given_back_before_anything_is_sent()
    {
        Turns turns = new();
        int heldWhileSending = 0;
        await using LspClient client = await LspClient.StartAsync(hostLimits: Limits(turns), sending: () => Interlocked.Add(ref heldWhileSending, Volatile.Read(ref turns.Held)));
        await client.NotifyAsync("textDocument/didOpen", Open(Uri, "composition \"t\" { ample 4  tempo 120  master-seed 1 }"));
        await client.DiagnosticsAsync(Uri);
        await client.RequestAsync("textDocument/documentSymbol", new { textDocument = new { uri = Uri } });
        Assert.Equal(0, heldWhileSending);
    }

    [Fact]
    public async Task A_text_over_the_limit_is_not_checked_until_it_fits()
    {
        await using LspClient client = await LspClient.StartAsync(hostLimits: Limits(new Turns()));
        await client.NotifyAsync("textDocument/didOpen", Open(Uri, new string('#', 2_001)));
        Assert.Equal(["AMPL905"], Codes(await client.DiagnosticsAsync(Uri)));
        Assert.Null(await client.RequestAsync("textDocument/hover", new { textDocument = new { uri = Uri }, position = new { line = 0, character = 0 } }));

        object[] whole = [new { text = "composition \"t\" { ample 4  tempo 120  master-seed 1 }" }];
        await client.NotifyAsync("textDocument/didChange", new { textDocument = new { uri = Uri, version = 2 }, contentChanges = whole });
        Assert.DoesNotContain("AMPL905", Codes(await client.DiagnosticsAsync(Uri)));
    }

    [Fact]
    public async Task All_open_texts_together_have_a_limit_too()
    {
        await using LspClient client = await LspClient.StartAsync(hostLimits: Limits(new Turns()));
        await client.NotifyAsync("textDocument/didOpen", Open(Uri, new string('#', 1_900)));
        Assert.DoesNotContain("AMPL905", Codes(await client.DiagnosticsAsync(Uri)));
        await client.NotifyAsync("textDocument/didOpen", Open(Uri + "2", new string('#', 1_900)));
        Assert.Equal(["AMPL905"], Codes(await client.DiagnosticsAsync(Uri + "2")));
        await client.NotifyAsync("textDocument/didClose", new { textDocument = new { uri = Uri } });
        await client.NotifyAsync("textDocument/didOpen", Open(Uri + "3", new string('#', 1_900)));
        Assert.DoesNotContain("AMPL905", Codes(await client.DiagnosticsAsync(Uri + "3")));
    }
}
