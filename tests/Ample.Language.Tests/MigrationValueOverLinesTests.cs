namespace Ample.Language.Tests;

/// <summary>A migration rewrites a pipeline that is written over several lines on the lines it stands on: the layout and the comments of the song stay.</summary>
public class MigrationValueOverLinesTests
{
    private const string Song = """
        composition "x" { ample 1  tempo 120  master-seed 1 }

        midi-clip held at 1 for 2 {
          notes "1:2:2:60:100;tie=1 2:0:2:60:100;tie=1"
        }

        midi-clip played at 1 for 2 {
          bars 2
          notes held.notes |> strum(0.1beat)   # strum() first
            |> merge(held.notes |> humanize(
              timing=5ms, seed=3))

            # then once more, humanize(all)
            |> transpose(+12) |> humanize(velocity=9, seed=4)
        }

        synth lead at 1 for 2 {
          wave saw
          from played.notes -> notes
        }

        """;

    [Fact]
    public void Every_step_of_a_pipeline_over_lines_gets_its_word_in_its_place()
    {
        string old = Song.ReplaceLineEndings("\n");
        string[] want = old.Replace("strum(0.1beat)", "strum(0.1beat, ties=restrike)", StringComparison.Ordinal)
            .Replace("seed=3)", "seed=3, ties=restrike)", StringComparison.Ordinal)
            .Replace("seed=4)", "seed=4, ties=restrike)", StringComparison.Ordinal).Split('\n');
        string[] made = AmpleMigration.Plan(old, Corpus.Spec).Text.Split('\n');
        int from = Array.IndexOf(want, "  bars 2"), to = Array.FindIndex(want, from, l => l == "}");
        Assert.Equal(want[from..(to + 1)], made[Array.IndexOf(made, "  bars 2")..][..(to + 1 - from)]);
        Assert.All(want[1..], line => Assert.Contains(line, made));   // the other lines stay too; a step only adds lines
    }

    /// <summary>
    /// The parser takes a block comment, and a comment behind a line that ends in a brace, out of the value before it reads it. Such a song is refused, and the message says which comment
    /// is in the way and where it stands in the song of the person, also below a block on one line.
    /// </summary>
    [Theory]
    [InlineData("strum(0.1beat)   # strum() first", "strum(0.1beat)   /* first */", "/* first */", 1)]
    [InlineData("      timing=5ms, seed=3))\n", "      timing=5ms,   /* a long\n        story */ seed=3))\n", "/* a long", 3)]
    [InlineData("    |> transpose(+12) |>", "    |> bake up {   # by hand, twice\n      input-hash 77aa  notes-hash 12bc  span 2bars\n      notes 1:0:1:62:100\n    }\n    |>", "# by hand, twice", 6)]
    public void A_comment_that_is_in_the_way_is_named_with_its_line(string old, string text, string comment, int below)
    {
        foreach (string before in new[] { string.Empty, "synth one at 1 for 1 { wave saw; gain -6 }\n\n" })
        {
            string song = Song.ReplaceLineEndings("\n").Replace("midi-clip held", before + "midi-clip held", StringComparison.Ordinal);
            string changed = song.Replace(old, text, StringComparison.Ordinal);
            Assert.NotEqual(song, changed);
            int line = Array.FindIndex(changed.Split('\n'), l => l.Contains(comment, StringComparison.Ordinal)) + 1;
            Assert.Equal((before.Length == 0 ? 8 : 10) + below, line);
            string want = $"The value of notes in \"played\" spans lines and has the comment \"{comment}\" on line {line}; an upgrade step cannot rewrite it. Take that comment out, then migrate.";
            Assert.Equal(want, Assert.ThrowsAny<InvalidOperationException>(() => AmpleMigration.Plan(changed, Corpus.Spec)).Message);
            Assert.Equal((null, want), AmpleMigration.CheckFix(changed, Corpus.Spec));
        }
    }

    [Fact]
    public void A_module_file_has_no_migration_at_any_door()
    {
        string module = "module part version 1.0\nample 3\noutput audio lead.audio\n" + Song.ReplaceLineEndings("\n")[Song.ReplaceLineEndings("\n").IndexOf('\n')..];
        Assert.Equal(AmpleMigration.ModuleRefusal, Assert.Throws<InvalidOperationException>(() => AmpleMigration.Plan(module, Corpus.Spec)).Message);
        Assert.Equal(AmpleMigration.ModuleRefusal, Assert.Throws<InvalidOperationException>(() => AmpleMigration.ChoiceDiffs(module, Corpus.Spec)).Message);
        Assert.Equal((null, AmpleMigration.ModuleRefusal), AmpleMigration.CheckFix(module, Corpus.Spec));
        // the editors, the web and the assistant offer a migration only as the fix of a diagnostic
        IReadOnlyList<Diagnostic> seen = Parser.Parse(ModuleDefinition.Parse(module).Body, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics;
        Assert.DoesNotContain(seen.SelectMany(d => new[] { d.Fix }.Concat(d.Alternatives ?? [])).OfType<Fix>(), f => f.Label.Contains("igrate", StringComparison.Ordinal));
        // a song that says the word module is a song
        Assert.False(ModuleDefinition.Is("# module part version 1.0\n" + Song));
        Assert.True(ModuleDefinition.Is(module.Replace("\n", "\r\n", StringComparison.Ordinal)));
    }
}
