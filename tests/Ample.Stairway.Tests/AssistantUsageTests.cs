using System.Text.Json.Nodes;

namespace Ample.Stairway.Tests;

/// <summary>R2: the usage limits of the account in the status line.</summary>
public sealed class AssistantUsageTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);   // a Saturday

    [Fact]
    public void Both_windows_are_named_with_their_reset()
    {
        long today = Now.AddHours(2).ToUnixTimeSeconds(), later = Now.AddDays(2).ToUnixTimeSeconds();
        string json = """
            {"primary":{"usedPercent":23,"windowDurationMins":300,"resetsAt":TODAY},"secondary":{"usedPercent":140,"windowDurationMins":10080,"resetsAt":LATER}}
            """;
        JsonNode limits = JsonNode.Parse(json.Replace("TODAY", today.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("LATER", later.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))!;
        Assert.Equal(" · 5 h limit 23% used, resets 12:00 · week 100% used, resets Mon 10:00", CodexAssistantBackend.UsageText(limits, Now));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"primary":{"usedPercent":"a lot"}}""")]
    [InlineData("""{"primary":7}""")]
    public void Anything_else_gives_no_text(string json) => Assert.Equal(string.Empty, CodexAssistantBackend.UsageText(JsonNode.Parse(json), Now));
}
