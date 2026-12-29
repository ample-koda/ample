namespace Ample.Language.Tests;

public sealed class TintTests
{
    private const string Song = "composition \"demo\" { ample 1  tempo 120 }\nmidi-clip chords {\n  chords C F\n  bars 2\n  tint purple\n}\n";

    private static Diagnostic[] Errors(string text) => Parser.Parse(text, Corpus.Spec, ParseOptions.Editor).Diagnostics.Where(d => d.Code is "AMP2003" or "AMP2022").ToArray();

    [Fact]
    public void Any_block_can_have_a_known_tint()
    {
        Assert.Empty(Errors(Song));
        foreach (string name in Parser.TintNames) Assert.Empty(Errors(Song.Replace("purple", name, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("ample 1")]
    [InlineData("ample 4")]
    public void A_colour_of_ones_own_stands_in_quotes(string version)
    {
        string song = Song.Replace("ample 1", version, StringComparison.Ordinal);
        AmpleDocument read = Parser.Parse(song.Replace("purple", "\"#ff8800\"   # warm", StringComparison.Ordinal), Corpus.Spec, ParseOptions.Editor);
        Assert.DoesNotContain(read.Diagnostics, d => d.Code is "AMP2003" or "AMP2022");
        Assert.Single(Errors(song.Replace("purple", "\"#ff88\"", StringComparison.Ordinal)));
        Assert.Single(Errors(song.Replace("purple", "\"#gg8800\"", StringComparison.Ordinal)));
        Assert.False(Parser.IsTint("ff8800"));
    }

    [Fact]
    public void A_voice_takes_a_colour_of_ones_own_and_the_song_reads_it_back()
    {
        SongEditResult made = ViewEdits.VoiceColour("ample 4\n", "beat", "kick", "#ff8800");
        Assert.Contains("color beat kick \"#ff8800\"", made.Text, StringComparison.Ordinal);
        SongEditResult none = ViewEdits.VoiceColour(made.Text!, "beat", "kick", null);
        Assert.DoesNotContain("#ff8800", none.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_tint_is_an_error_and_not_an_unknown_parameter()
    {
        Diagnostic d = Assert.Single(Errors(Song.Replace("purple", "mauve", StringComparison.Ordinal)));
        Assert.Equal("AMP2022", d.Code);
        Assert.Equal(5, d.Line);
    }
}
