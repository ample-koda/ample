namespace Ample.Language.Tests;

/// <summary>AMP2111: a master target does not change the level by itself; it needs a normalize block that feeds the master.</summary>
public sealed class MasterTargetTests
{
    private const string Synth = "synth s at 1 for 4 {\n  wave saw\n}\n\n";
    private const string Normalize = "normalize loud {\n  from s.audio -> audio\n  mode loudness\n  loudness -14\n}\n\n";

    private static List<Diagnostic> Check(string blocks, int version = 1)
    {
        string song = $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1 }}\n\n" + blocks;
        return [.. Parser.Parse(song, Corpus.Spec).Diagnostics.Where(d => d.Code == "AMP2111")];
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_target_without_normalize_warns_in_every_version(int version)
    {
        Diagnostic d = Assert.Single(Check(Synth + "master out {\n  from s.audio -> audio\n  target -14 LUFS\n}\n", version));
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal("target does not change the level; add a normalize block.", d.Message);
    }

    [Theory]
    [InlineData("master out {\n  from loud.audio -> audio\n  target -14 LUFS\n}\n")]
    [InlineData("eq tone {\n  from loud.audio -> audio\n}\n\nmaster out {\n  from tone.audio -> audio\n  target -14 LUFS\n}\n")]
    public void A_normalize_block_that_feeds_the_master_silences_it(string master) => Assert.Empty(Check(Synth + Normalize + master));

    [Theory]
    [InlineData("normalize loud {\n  from s.audio -> audio\n  enabled off\n}\n\nmaster out {\n  from loud.audio -> audio\n  target -14 LUFS\n}\n")]
    [InlineData("normalize loud {\n  from s.audio -> audio\n}\n\nmaster out {\n  from s.audio -> audio\n  from loud.audio -> audio disabled\n  target -14 LUFS\n}\n")]
    [InlineData("normalize loud {\n  from s.audio -> audio\n}\n\nmaster out {\n  from s.audio -> audio\n  target -14 LUFS\n}\n")]
    public void A_normalize_block_that_is_off_or_not_connected_does_not_count(string rest) => Assert.Single(Check(Synth + rest));

    [Fact]
    public void A_master_without_target_is_quiet() => Assert.Empty(Check(Synth + "master out {\n  from s.audio -> audio\n}\n"));
}
