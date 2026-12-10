namespace Ample.Language.Tests;

/// <summary>The checker says what the build refuses for the speech block: a setting of the flite engine next to another engine (the build gives AMP5351).</summary>
public sealed class SpeechCheckTests
{
    private static IReadOnlyList<Diagnostic> Check(string lines) => Parser.Parse(
        "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nspeech v at 1 for 1 {\n  text \"hello\"\n" + lines + "}\n", Corpus.Spec).Diagnostics;

    [Theory]
    [InlineData("  engine retro\n  pitch_range 0\n")]
    [InlineData("  engine retro\n  voice slt\n")]
    [InlineData("  pitch_range 5\n")]
    [InlineData("  engine humanico\n  lead_trim on\n")]
    [InlineData("  engine retro\n  pause_scale 2\n")]
    [InlineData("  engine retro\n  brightness 3\n")]
    [InlineData("  engine retro\n  lexicon \"hello = HH AH0 L OW1\"\n")]
    [InlineData("  engine retro\n  spell \"abc\"\n")]
    public void A_setting_of_the_flite_engine_next_to_another_engine_is_ignored_with_a_warning(string lines)
    {
        Diagnostic found = Assert.Single(Check(lines), d => d.Code == "AMP2103");
        Assert.Equal(Severity.Warning, found.Severity);
        Assert.Contains("ignored", found.Message, StringComparison.Ordinal);
        Assert.Contains("flite", found.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  engine flite\n  pitch_range 0\n  lead_trim on\n  pause_scale 2\n  brightness 3\n  voice slt\n")]
    [InlineData("  engine retro\n  pitch_range 11\n  voice kal16\n  lead_trim off\n  pause_scale 1\n  brightness 0\n")]
    [InlineData("  engine retro\n")]
    [InlineData("")]
    public void The_settings_of_the_flite_engine_are_fine_with_flite_and_at_their_defaults(string lines) =>
        Assert.DoesNotContain(Check(lines), d => d.Code == "AMP2103");
}
