using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// The one rule for a backslash in a text (<see cref="Quotes"/>): the table spec-tests/quotes/cases.json, which web/lib/test/quotes.test.mjs reads too.
/// </summary>
public sealed class QuotesTests
{
    private static List<JsonElement> Table(string name)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "quotes", "cases.json")));
        return [.. doc.RootElement.GetProperty(name).EnumerateArray().Select(e => e.Clone())];
    }

    [Fact]
    public void Every_reader_takes_the_comment_off_after_a_text_with_an_escape()
    {
        List<string> wrong = [];
        using Quotes.Scope ample4 = Quotes.For(4);   // the rows are pieces of a song, read by the rule of ample 4
        foreach (JsonElement c in Table("comments"))
        {
            string text = c.GetProperty("text").GetString()!, code = c.GetProperty("code").GetString()!;
            int at = NotePipeline.CommentStart(text, note: false);
            if (Comments.WithoutTrailing(text) != code) wrong.Add("Comments: " + c.GetProperty("id").GetString());
            if ((at < 0 ? text : text[..at].TrimEnd()) != code) wrong.Add("NotePipeline: " + c.GetProperty("id").GetString());
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void A_reader_of_one_line_reads_as_before_ample_4_when_nobody_says_a_version()
    {
        // what these readers did for every song before the one rule; the build calls them after the parse, where no version is known
        foreach (JsonElement c in Table("lines"))
        {
            string text = c.GetProperty("text").GetString()!, old = c.GetProperty("old").GetString()!, rule = c.GetProperty("new").GetString()!;
            Assert.Equal(old, Comments.WithoutTrailing(text));
            using (Quotes.For(3)) Assert.Equal(old, Comments.WithoutTrailing(text));
            using (Quotes.For(4)) Assert.Equal(rule, Comments.WithoutTrailing(text));
        }
    }

    [Fact]
    public void A_block_comment_is_found_after_a_text_with_an_escape()
    {
        using Quotes.Scope ample4 = Quotes.For(4);
        foreach (JsonElement c in Table("blocks")) Assert.Equal(c.GetProperty("blanked").GetString(), Comments.BlankBlocks(c.GetProperty("text").GetString()!, out _));
    }

    [Fact]
    public void Each_line_is_read_by_one_rule_the_note_language_or_the_song_language()
    {
        foreach (JsonElement c in Table("languages"))
        {
            string id = c.GetProperty("id").GetString()!, text = c.GetProperty("text").GetString()!;
            int[] note = [.. Comments.InNoteLanguage(text).Select((n, i) => n ? i + 1 : 0).Where(n => n > 0)];
            Assert.True(c.GetProperty("note").EnumerateArray().Select(n => n.GetInt32()).SequenceEqual(note), id + ": " + string.Join(",", note));
            Assert.Equal(c.GetProperty("blanked").GetString(), Comments.BlankBlocks(text, out _));
        }
    }

    [Theory]
    [InlineData("let name = \"a\\\" /* why */")]
    [InlineData("let name = \"a\\\"  # why (")]
    [InlineData("helper h(x) = (\n  x |> named(\"a\\\") /* ( */\n)")]
    public void A_comment_after_a_text_of_the_note_language_that_ends_in_a_backslash_is_no_code(string declaration)
    {
        const string head = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\n";
        const string tail = "\n\nsynth lead {\n  gain 2\n}\n";
        string plain = declaration.Replace(" /* why */", string.Empty, StringComparison.Ordinal).Replace("  # why (", string.Empty, StringComparison.Ordinal)
            .Replace(" /* ( */", string.Empty, StringComparison.Ordinal);
        AmpleDocument with = Parser.Parse(head + declaration + tail, Corpus.Spec), without = Parser.Parse(head + plain + tail, Corpus.Spec);
        Assert.Equal(without.Diagnostics.Select(d => d.Code + " " + d.Line + " " + d.Message), with.Diagnostics.Select(d => d.Code + " " + d.Line + " " + d.Message));
        Assert.Equal(without.Blocks.Select(b => b.Name + "@" + b.Line), with.Blocks.Select(b => b.Name + "@" + b.Line));
    }

    [Fact]
    public void A_line_of_a_block_splits_into_its_statements_by_the_same_rule()
    {
        foreach (JsonElement c in Table("statements"))
        {
            IReadOnlyList<Statement> got = Statements.Split(c.GetProperty("line").GetString()!, c.GetProperty("version").GetInt32());
            string[] expected = [.. c.GetProperty("statements").EnumerateArray().Select(s => s[0].GetString() + "@" + s[1].GetInt32())];
            Assert.Equal(expected, got.Select(s => s.Text + "@" + s.Column));
        }
    }

    [Fact]
    public void A_written_value_gives_its_text_and_a_text_that_is_not_closed_stays_as_written()
    {
        foreach (JsonElement c in Table("values"))
        {
            string written = c.GetProperty("written").GetString()!;
            Assert.Equal(c.GetProperty("value").GetString(), Statements.Unquoted(new Parameter("file", written, 0)).Value);
        }
    }

    [Fact]
    public void The_two_songs_of_the_repository_with_an_escaped_quote_read_right()
    {
        string Song(params string[] path) => File.ReadAllText(Path.Combine([Corpus.Root, .. path]));
        AmpleDocument clone = Parser.Parse(Song("docs", "clientside-preview", "demo", "voices", "voice-clone.amplet"), Corpus.Spec);
        Assert.Equal("\"We can find our way together.\"", clone.Blocks.Single(b => b.Name == "spoken").Parameters.Single(p => p.Name == "text").Value);
        AmpleDocument escapes = Parser.Parse(Song("spec-tests", "valid", "14-escapes.amplet"), Corpus.Spec);
        Assert.Equal("beat \"A\"", Assert.Single(escapes.Blocks).Name);
    }

    private static string Song(int version, string rest) =>
        (version == AmpleVersions.Unstated ? "composition \"g\" { tempo 100  master-seed 1 }\n" : $"composition \"g\" {{ ample {version}  tempo 100  master-seed 1 }}\n") + rest;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_song_before_ample_4_keeps_the_reading_of_its_block_comments(int version)
    {
        foreach (JsonElement c in Table("versions"))
        {
            string song = Song(version, c.GetProperty("text").GetString()!);
            string expected = Song(version, c.GetProperty(version < AmpleVersions.QuoteRuleFrom ? "old" : "new").GetString()!);
            Assert.Equal(expected, Comments.BlankBlocks(song, out _));   // nobody says a version: the song says it
            using (Quotes.For(4)) Assert.Equal(Song(version, c.GetProperty("new").GetString()!), Comments.BlankBlocks(song, out _));   // a caller that says one is believed
            Assert.True(Quotes.Old);   // and outside a scope a reader of one line reads as before ample 4
        }
    }

    [Theory]
    [InlineData(1, "\"a \\\"        \"")]   // ample 1 keeps a value as it is written
    [InlineData(3, "a \"        ")]
    [InlineData(4, "a \" /* b */")]
    public void The_text_a_speech_block_speaks_is_what_its_version_read(int version, string spoken)
    {
        foreach (string rest in new[] { "speech v at 1 for 2 { text \"a \\\" /* b */\" }\n", "speech v at 1 for 2 {\n  text \"a \\\" /* b */\"\n}\n" })
        {
            AmpleDocument doc = Parser.Parse(Song(version, rest), Corpus.Spec);
            Assert.Equal(spoken, doc.Blocks.Single(b => b.Name == "v").Parameters.Single(p => p.Name == "text").Value);
        }
    }

    [Theory]
    [InlineData(2, "speech v at 1 for 2 { text \"a \\\" /* b */\" }\n")]
    [InlineData(3, "speech v at 1 for 2 { text \"a \\\" /* b */\" }\n")]
    [InlineData(3, "speech v at 1 for 2 {\n  text \"a \\\" /* b */\"\n}\n")]
    public void The_migration_to_ample_4_writes_the_spaces_the_old_reading_made_of_a_comment_in_a_text(int version, string rest)
    {
        string song = Song(version, rest);
        string spoken = Parser.Parse(song, Corpus.Spec).Blocks.Single(b => b.Name == "v").Parameters.Single(p => p.Name == "text").Value;
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.Equal(AmpleVersions.Current, plan.To);
        Assert.Contains("text \"a \\\"        \"", plan.Text, StringComparison.Ordinal);
        AmpleDocument migrated = Parser.Parse(plan.Text, Corpus.Spec);
        Assert.Equal(4, AmpleVersions.Of(migrated.Project));
        Assert.Equal(spoken, migrated.Blocks.Single(b => b.Name == "v").Parameters.Single(p => p.Name == "text").Value);   // the build speaks the same text
        Assert.Equal(plan.Text, AmpleMigration.Plan(plan.Text, Corpus.Spec).Text);   // and a second migration changes nothing
    }

    [Theory]
    [InlineData("speech v at 1 for 2 { text \"a\\\\\" }   # c\n")]
    [InlineData("speech v at 1 for 2 {\n  text \"a\\\\\"   # c }\n}\n")]
    [InlineData("synth lead at 1 for 2 {\n  macro 1 { name \"a\\\\\" }   # c {\n  gain 2\n}\n")]
    public void A_text_that_ends_in_an_escaped_backslash_before_a_comment_or_a_brace_migrates_as_it_is(string rest)
    {
        string song = Song(3, rest);
        SongMigrationPlan plan = AmpleMigration.Plan(song, Corpus.Spec);
        Assert.Equal(song.Replace("ample 3", "ample 4", StringComparison.Ordinal).Split('\n')[1..], plan.Text.Split('\n')[1..]);   // only the composition line moves
    }

    [Theory]
    [InlineData("synth lead at 1 for 2 {\n  macro 1 { name \"q\\\" }\"  value 100 % }\n  gain 2\n}\n")]   // the old reading ends the section in the text
    [InlineData("speech v at 1 for 2 {\n  text \"a \\\" # b\" # c\n}\n")]   // the old reading starts the comment in the text
    public void A_text_whose_reading_moves_and_cannot_be_written_is_refused_with_its_place(string rest)
    {
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(Song(3, rest), Corpus.Spec));
        Assert.StartsWith("Not migrated: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains(" reads ", refused.Message, StringComparison.Ordinal);   // the block, what it read and what it would read
        Assert.Contains("the song is left as it is", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_song_without_a_composition_line_is_ample_1_and_keeps_the_old_reading()
    {
        // the web asks the same question (oldQuotes in web/lib/quotes.mjs): the row of the table without a composition line reads the old way there
        AmpleDocument doc = Parser.Parse("speech v at 1 for 2 {\n  text \"a \\\" /* b */\"\n}\n", Corpus.Spec);
        Assert.Equal("\"a \\\"        \"", doc.Blocks.Single(b => b.Name == "v").Parameters.Single(p => p.Name == "text").Value);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void A_section_value_with_an_escaped_quote_and_a_brace_is_one_text_from_ample_4(int version, bool whole)
    {
        string song = Song(version, "synth lead at 1 for 2 {\n  osc 1 { sample \"q\\\" }\" }\n  gain 2\n}\nsynth t at 1 for 2 { gain 3 }\n");
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        string? sample = doc.Blocks.FirstOrDefault(b => b.Name == "lead")?.Sections.FirstOrDefault()?.Parameters.FirstOrDefault(p => p.Name == "sample")?.Value;
        Assert.Equal(whole, sample == "q\" }");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_text_that_ends_its_line_in_a_backslash_is_refused_as_it_was(int version)
    {
        // a backslash never takes a line break along; before the one rule the reader stepped over the end of the line, with the same result:
        // the section cannot be read (AMP1125), for every version (seen the same on main 68753b74c, built)
        string song = Song(version, "synth lead at 1 for 2 {\n  macro 1 {\n    name \"q\\\nx\"\n    value 100 %\n  }\n  gain 2\n}\n");
        Assert.Contains(Parser.Parse(song, Corpus.Spec).Diagnostics, d => d.Code == "AMP1125");
    }

    [Fact]
    public void A_component_file_and_an_audio_graph_are_read_by_the_version_of_their_file()
    {
        // before ample 4 these readers asked for a backslash right before the quote, so a text that ends in an escaped backslash stayed open
        using (Quotes.For(3))
        {
            Assert.False(Quotes.Turns("\"a\\\\\"", 4));
            Assert.Equal(["a \"x\\\\\", b"], ComponentReader.SplitTop("a \"x\\\\\", b", ','));
        }

        using (Quotes.For(4))
        {
            Assert.True(Quotes.Turns("\"a\\\\\"", 4));
            Assert.Equal(["a \"x\\\\\"", " b"], ComponentReader.SplitTop("a \"x\\\\\", b", ','));
        }

        using (Quotes.For(3))
        using (Quotes.For(null)) Assert.True(Quotes.Old);   // a part without a version of its own keeps the reading around it
    }

    [Fact]
    public void The_review_example_reads_the_same_in_a_block_and_in_a_section()
    {
        const string song = """
            composition "x" { ample 4  tempo 100  master-seed 1 }

            speech voice {
              text "a \" # b "
              gain 2
            }

            synth lead {
              osc 1 { sample "a \" # b " }
              osc 2 { wave saw }
            }

            """;
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Assert.Equal("a \" # b ", doc.Blocks.Single(b => b.Name == "voice").Parameters.Single(p => p.Name == "text").Value);
        BlockNode lead = doc.Blocks.Single(b => b.Name == "lead");
        Assert.Equal(["osc1", "osc2"], lead.Sections.Select(s => s.Path));
        Assert.Equal("a \" # b ", lead.Sections[0].Parameters.Single().Value);
    }

    [Fact]
    public void A_section_after_a_text_with_an_escaped_quote_keeps_its_place_in_the_song()
    {
        const string song = """
            composition "x" { ample 4  tempo 100  master-seed 1 }

            synth lead {
              osc 1 { sample "He said \"hello" }
              gain 2
            }

            """;
        BlockNode lead = Parser.Parse(song, Corpus.Spec).Blocks.Single(b => b.Name == "lead");
        SectionNode osc = Assert.Single(lead.Sections);
        Assert.Equal(["sample"], osc.Parameters.Select(p => p.Name));
        Assert.Equal("He said \"hello", osc.Parameters[0].Value);
        Assert.Contains(lead.Parameters, p => p is { Name: "gain", Value: "2" });
        Assert.Equal(song, Formatter.Format(song, Corpus.Spec));
    }

    [Theory]
    [InlineData("""let folder = "C:\kits\" """)]
    [InlineData("""
        let folder = (
          "C:\kits\"
        )
        """)]
    public void A_declaration_has_no_escape_and_ends_where_the_note_language_ends_its_text(string declaration)
    {
        // Tokenize of the note language ends a text at the next quote: a declaration that read \" as an escape would take the blocks after it along
        string song = $$"""
            composition "x" { ample 4  tempo 100  master-seed 1 }

            {{declaration}}

            synth lead {
              gain 2
            }

            """;
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Assert.Equal("lead", Assert.Single(doc.Blocks).Name);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }
}
