namespace Ample.Language.Tests;

/// <summary>A bake writes its notes as bars of the song's meter from ample 4; ample 3 and older keep 4/4 bars (issue 3365).</summary>
public sealed class BakeMeterTests
{
    private static string Baked(int version, string meter)
    {
        string song = $"composition \"b\" {{ ample {version}  tempo 120  meter {meter}  master-seed 1 }}\n\n" +
            "midi-clip a {\n  notes 1:0:1:60:100 2:1:1:62:100\n  bars 2\n}\n\n" +
            "midi-clip b {\n  notes a.notes\n    |> transpose(+3)\n    |> bake s\n  bars 2\n}\n";
        return NoteBake.Bake(song, Corpus.Spec, "b", "s", null, new ParseOptions()).Text;
    }

    [Fact]
    public void Ample_4_in_3_4_writes_bars_of_three_beats() =>
        Assert.Contains("2:1:1:65:100", Baked(4, "3/4"), StringComparison.Ordinal);

    [Fact]
    public void Ample_3_in_3_4_keeps_the_four_beat_bars() =>
        Assert.Contains("2:0:1:65:100", Baked(3, "3/4"), StringComparison.Ordinal);

    [Fact]
    public void A_4_4_song_is_the_same_in_ample_3_and_4() =>
        Assert.Equal(Baked(4, "4/4").Replace("ample 4", "ample 3", StringComparison.Ordinal), Baked(3, "4/4"));
}
