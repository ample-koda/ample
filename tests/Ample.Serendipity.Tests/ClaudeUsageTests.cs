using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>R4: what Claude used, as text.</summary>
public sealed class ClaudeUsageTests
{
    [Fact]
    public void The_tokens_and_the_api_price_of_a_result()
    {
        JsonObject result = JsonNode.Parse("""{"usage":{"input_tokens":300,"cache_read_input_tokens":12000,"output_tokens":800},"total_cost_usd":0.0421}""")!.AsObject();
        Assert.Equal("12.3k in, 800 out, ≈ $0.0421 at API prices", ClaudeAssistantBackend.UseText(result));
        Assert.Equal(string.Empty, ClaudeAssistantBackend.UseText(JsonNode.Parse("""{"usage":{"input_tokens":"many"}}""")!.AsObject()));
    }

    [Fact]
    public void A_limit_is_shown_only_when_it_says_something()
    {
        DateTimeOffset now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        string Text(string json) => ClaudeAssistantBackend.LimitText(JsonNode.Parse(json)!.AsObject(), now);
        Assert.Equal(string.Empty, Text("""{"status":"allowed"}"""));
        Assert.Equal(" · limit 40% used, resets 14:00", Text("""{"status":"allowed","utilization":0.4,"resetsAt":1795874400}"""));
        Assert.Equal(" · limit reached", Text("""{"status":"rejected"}"""));
    }
}
