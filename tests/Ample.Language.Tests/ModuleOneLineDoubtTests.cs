namespace Ample.Language.Tests;

/// <summary>
/// The expansion of modules writes a block on one line over several lines, and must read that line as the parser does: a line the parser refuses to guess at
/// (AMP1100, "is rate a setting of its own or a part of the text?") is not split by a guess of the expansion, in the song or in the body of a module.
/// </summary>
public sealed class ModuleOneLineDoubtTests
{
    private const string Doubt = "speech example { text hello rate 2 }";
    private const string Module = "ample 4\nmodule talk version 1.0\noutput audio example.audio\n\n" + Doubt + "\n";
    private const string First = "composition \"d\" { ample 4  tempo 92  master-seed 1 }\n";

    private static ModuleSource? Find(string name) => name == "talk" ? new ModuleSource("talk", Module, "test") : null;

    [Fact]
    public void The_parser_does_not_guess_at_this_line()
    {
        AmpleDocument doc = Parser.Parse(First + Doubt + "\n", Corpus.Spec);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1100");
    }

    [Fact]
    public void A_line_in_the_song_that_the_parser_does_not_guess_at_is_not_split_by_the_expansion()
    {
        ExpandedSong e = ModuleExpander.Expand(First + Doubt + "\n", Corpus.Spec, Find);
        Assert.DoesNotContain("\n  rate 2", e.Text, StringComparison.Ordinal);
        Assert.Contains(Parser.Parse(e.Text, Corpus.Spec).Diagnostics, d => d.Code == "AMP1100");
    }

    [Fact]
    public void A_line_in_a_module_that_the_parser_does_not_guess_at_is_not_split_by_the_expansion()
    {
        ExpandedSong e = ModuleExpander.Expand(First + "use talk@1.0 as t {\n}\nmaster master {\n  from t.audio -> audio\n}\n", Corpus.Spec, Find);
        Assert.DoesNotContain("  rate 2", e.Text, StringComparison.Ordinal);
        // and it is said: by the expansion, or by the parser on what the expansion wrote
        Assert.True(e.Diagnostics.Any(d => d.Severity == Severity.Error) || Parser.Parse(e.Text, Corpus.Spec).Diagnostics.Any(d => d.Severity == Severity.Error),
            e.Text);
    }
}
