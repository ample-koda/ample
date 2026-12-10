namespace Ample.Serendipity.Tests;

/// <summary>The instructions of every assistant kind forbid the legacy kit in a new or edited song.</summary>
public sealed class AssistantLegacyKitRuleTests
{
    [Theory]
    [InlineData("edit", false)]
    [InlineData("edit", true)]
    [InlineData("explain", false)]
    [InlineData("explain", true)]
    [InlineData("koda", false)]
    [InlineData("koda", true)]
    public void Every_kind_is_told_never_to_use_or_suggest_the_legacy_kit(string kind, bool tools)
    {
        string text = CodexAssistantBackend.InstructionsFor(kind, tools);
        Assert.Contains("ample-legacy-v0.1.32 exists only so old songs keep their sound", text, StringComparison.Ordinal);
        Assert.Contains("Never use it in a new or edited song and never suggest it", text, StringComparison.Ordinal);
        Assert.Contains("AMP1127", text, StringComparison.Ordinal);
        Assert.DoesNotContain("kit/tape", text, StringComparison.Ordinal);
    }
}
