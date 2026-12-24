namespace Ample.Language.Tests;

/// <summary>From ample 4 the old spellings of the 0.1.32 drum kit (builtin, kit/tape) warn (AMP1156); the explicit ample-legacy-v0.1.32 never does (owner, 2026-12-21).</summary>
public sealed class LegacyKitSpellingTests
{
    private static string Song(int ample, string kit) =>
        $"composition \"x\" {{ ample {ample}  tempo 100  master-seed 1 }}\n\ndrums d at 1 for 4 {{\n  kit {kit}\n  pattern kick:x...x...\n}}\n";

    private static IEnumerable<Diagnostic> Warnings(string text) => Parser.Parse(text, Corpus.Spec).Diagnostics.Where(d => d.Code == "AMP1156");

    [Theory]
    [InlineData("builtin")]
    [InlineData("kit/tape")]
    [InlineData("\"builtin\"")]
    public void The_old_spellings_warn_from_ample_4(string kit)
    {
        Diagnostic d = Assert.Single(Warnings(Song(4, kit)));
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(4, d.Line);
        Assert.Equal("Write kit ample-circuit", d.Fix!.Label);
        Assert.Equal("  kit ample-circuit\n", d.Fix.Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_old_spellings_do_not_warn_before_ample_4(int ample)
    {
        Assert.Empty(Warnings(Song(ample, "builtin")));
        Assert.Empty(Warnings(Song(ample, "kit/tape")));
    }

    [Theory]
    [InlineData("ample-legacy-v0.1.32")]
    [InlineData("ample-circuit")]
    [InlineData("808")]
    public void The_explicit_legacy_kit_and_the_other_kits_never_warn(string kit)
    {
        Assert.Empty(Warnings(Song(4, kit)));
    }

    [Fact]
    public void The_warning_is_an_error_under_strict()
    {
        string text = Song(4, "builtin");
        Diagnostic d = Assert.Single(CheckDirectives.Apply(Parser.Parse(text, Corpus.Spec).Diagnostics, text, true, Corpus.Spec), x => x.Code == "AMP1156");
        Assert.Equal(Severity.Error, d.Severity);
    }
}
