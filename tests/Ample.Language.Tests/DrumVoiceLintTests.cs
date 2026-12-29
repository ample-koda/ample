namespace Ample.Language.Tests;

/// <summary>A synth that is the voice of a drums block has no cable: it is heard through the drums, and gets its notes from them.</summary>
public sealed class DrumVoiceLintTests
{
    private static string Song(string source) =>
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth bell {\n  wave sine\n}\ndrums beat at 1 for 2 {\n  pattern \"hit:x...x...x...x...\"\n"
        + $"  voice hit {{ source {source} }}\n}}\nmaster out {{\n  from beat.audio -> audio\n}}\n";

    private static string[] About(string text) =>
        [.. Parser.Parse(text, Corpus.Spec).Diagnostics.Where(d => d.Message.Contains("\"bell\"", StringComparison.Ordinal)).Select(d => d.Code).Order(StringComparer.Ordinal)];

    [Fact]
    public void A_synth_that_plays_as_a_drum_is_no_loose_block() => Assert.Empty(About(Song("synth:bell")));

    [Fact]
    public void A_synth_that_nothing_plays_still_is_one() => Assert.Equal(["L001", "L002", "L007"], About(Song("kit")));
}
