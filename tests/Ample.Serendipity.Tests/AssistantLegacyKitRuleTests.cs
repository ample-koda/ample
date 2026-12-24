namespace Ample.Serendipity.Tests;

/// <summary>The instructions of every assistant kind name the old drum kit under all its spellings, call it discouraged and forbid it in new work.</summary>
public sealed class AssistantLegacyKitRuleTests
{
    [Theory]
    [InlineData("edit", false)]
    [InlineData("edit", true)]
    [InlineData("explain", false)]
    [InlineData("explain", true)]
    [InlineData("koda", false)]
    [InlineData("koda", true)]
    public void Every_kind_is_told_the_old_kit_exists_is_discouraged_and_is_never_used_in_new_work(string kind, bool tools)
    {
        string text = System.Text.RegularExpressions.Regex.Replace(CodexAssistantBackend.InstructionsFor(kind, tools), @"\s+", " ");
        Assert.Contains("kit ample-legacy-v0.1.32, or kit builtin, or kit kit/tape: all three are the same kit", text, StringComparison.Ordinal);
        Assert.Contains("It is discouraged", text, StringComparison.Ordinal);
        Assert.Contains("Never write it in new work or in an edited song and never suggest it", text, StringComparison.Ordinal);
        Assert.Contains("Only when the person asks for it by name and on purpose", text, StringComparison.Ordinal);
        Assert.Contains("AMP1127", text, StringComparison.Ordinal);
        Assert.Contains("AMP1156", text, StringComparison.Ordinal);
    }
}
