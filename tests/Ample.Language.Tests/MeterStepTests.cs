namespace Ample.Language.Tests;

/// <summary>The migration writes a legacy word only where the migrated song would otherwise sound different (owner, 2026-12-07): humanize and quantize in 4/4.</summary>
public sealed class MeterStepTests
{
    private static string Song(int version, string meter, string extra = "") =>
        $"composition \"m\" {{ ample {version}  tempo 120  master-seed 1{meter} }}\n\nmidi-clip c {{\n  notes 1:0:1:60:96\n}}\n\n"
        + $"quantize q {{\n{extra}  grid 1/8\n  from c.notes -> notes\n}}\n";

    [Fact]
    public void A_4_4_song_migrates_without_a_meter_word_and_a_3_4_song_keeps_four_beats()
    {
        Assert.Equal(Song(2, string.Empty), AmpleMigration.Plan(Song(1, string.Empty), Corpus.Spec, to: 2).Text);
        Assert.Equal(Song(2, "  meter 3/4", "  meter ample-legacy-v0.1.32\n"), AmpleMigration.Plan(Song(1, "  meter 3/4"), Corpus.Spec, to: 2).Text);
    }
}
