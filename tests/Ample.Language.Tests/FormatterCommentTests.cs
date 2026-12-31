namespace Ample.Language.Tests;

/// <summary>The formatter takes away nothing a person wrote: a comment behind a text with an escaped quote stays, in the songs that read such a text the old way too.</summary>
public class FormatterCommentTests
{
    // before ample 4 the text goes on to the end of its line, so the section closes on a line below; the line splitter reads the } and saw a comment behind it that no other reader had taken
    private static string Song(int version, string line) => $"composition \"g\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nsynth lead at 1 for 4 {{\n"
        + $"  osc 1 {{ wave saw }}\n  {line}\n" + (version < AmpleVersions.QuoteRuleFrom ? "  }\n" : string.Empty) + "  gain -6 dB\n}\n";

    private static string Read(string song)
    {
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode lead = Assert.Single(doc.Blocks);
        return string.Join('\n', lead.Parameters.Select(p => p.Name + "=" + p.Value)
            .Concat(lead.Sections.Select(s => s.Kind + " " + s.Label + ": " + string.Join("; ", s.Parameters.Select(p => p.Name + "=" + p.Value)))));
    }

    [Theory]
    [InlineData("macro 1 { name \"a\\\"\" }  # a note")]
    [InlineData("macro 1 { name \"a\\\" b\" } # a note; and more }")]
    [InlineData("cutoff 900; macro 1 { name \"a\\\"\" }  # a note")]
    [InlineData("macro 1 { name \"a\" }  # a note")]
    public void A_comment_behind_a_section_with_an_escaped_quote_stays(string line)
    {
        foreach (int version in new[] { 1, 2, 3, 4 })
        {
            if (!line.Contains('\\', StringComparison.Ordinal) && version < AmpleVersions.QuoteRuleFrom) continue;   // its section closes on its line in every version
            string song = Song(version, line), made = Formatter.Format(song, Corpus.Spec);
            Assert.Contains("# a note" + line[(line.IndexOf("# a note", StringComparison.Ordinal) + 8)..] + "\n", made, StringComparison.Ordinal);
            Assert.Equal(Read(song), Read(made));
            Assert.Equal(made, Formatter.Format(made, Corpus.Spec));
        }
    }

    [Theory]
    [InlineData(";  # a note")]
    [InlineData("; ;  # a note")]
    [InlineData(" ;; ;\t;# a note")]
    public void A_comment_behind_empty_statements_stays(string line)
    {
        foreach (int version in new[] { 1, 3, 4 })
        {
            string made = Formatter.Format(Song(4, line).Replace("ample 4", $"ample {version}", StringComparison.Ordinal), Corpus.Spec);
            Assert.Contains("\n  # a note\n", made, StringComparison.Ordinal);
            Assert.Equal(made, Formatter.Format(made, Corpus.Spec));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_comment_stays_behind_a_plain_section_of_an_older_song(int version)
    {
        string song = Song(4, "macro 1 { name \"a\" }  # a note").Replace("ample 4", $"ample {version}", StringComparison.Ordinal);
        Assert.Equal(song, Formatter.Format(song, Corpus.Spec));
    }
}
