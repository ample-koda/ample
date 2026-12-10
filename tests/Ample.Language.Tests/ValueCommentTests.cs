namespace Ample.Language.Tests;

/// <summary>
/// A comment after a value (<c>gain -13.6 dB  # FL dry keys</c>) is not part of the value the renderers read:
/// mda-piano read the whole text, did not
/// find a number and played with gain 0 without a word.
/// </summary>
public sealed class ValueCommentTests
{
    private static Parameter Param(string type, string line, string name)
    {
        string text = $"composition \"x\" {{ ample 1  tempo 100  master-seed 1 }}\n{type} b at 1 for 2 {{\n  {line}\n}}\n";
        return Parser.Parse(text, Corpus.Spec).Blocks.Single().Parameters.Single(p => p.Name == name);
    }

    [Theory]
    [InlineData("mda-piano", "gain -13.6 dB  # FL dry keys", "gain", "-13.6 dB")]
    [InlineData("mda-piano", "decay 70 %  # long", "decay", "70 %")]
    [InlineData("volume", "gain -3 dB # quieter", "gain", "-3 dB")]
    [InlineData("reverb", "mix 30 %\t# wet", "mix", "30 %")]
    [InlineData("reverb", "mix 30 %", "mix", "30 %")]
    public void A_comment_after_a_value_is_not_in_the_value(string type, string line, string name, string expected) =>
        Assert.Equal(expected, Param(type, line, name).Value);

    [Fact]
    public void A_comment_after_a_header_a_brace_and_a_from_line_is_not_read()
    {
        string text = "composition \"x\" { ample 2  tempo 100  master-seed 1 }  # the song\n"
            + "midi-clip m {  # melody\n  notes \"1:0:1:60:100\"  # first\n  bars 1\n}  # end\n"
            + "synth s {  # lead\n  from m.notes -> notes  # wire\n  gain -3 dB  # quieter\n}\n"
            + "master output {\n  from s.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(["m", "s", "output"], doc.Blocks.Select(b => b.Name));
        Assert.Equal("notes", doc.Blocks[1].Froms.Single().Input);
        Assert.Equal("-3 dB", doc.Blocks[1].Parameters.Single(p => p.Name == "gain").Value);
    }

    [Fact]
    public void A_value_that_is_only_a_hash_text_stays_a_value_and_the_formatter_keeps_comments_after_code()
    {
        string text = "composition \"x\" { ample 2  tempo 100  master-seed 1 }   # the song\nsynth s {   # lead\n  gain   -3 dB    # quieter\n}  # end\n";
        string formatted = Formatter.Format(text, Corpus.Spec);
        Assert.Equal("composition \"x\" { ample 2  tempo 100  master-seed 1 }  # the song\nsynth s {  # lead\n  gain -3 dB  # quieter\n}  # end\n", formatted);
        Assert.Equal(formatted, Formatter.Format(formatted, Corpus.Spec));
    }
}
