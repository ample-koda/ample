namespace Ample.Language.Tests;

/// <summary>
/// A block is named by cables, and also by a value that reads one of its outputs (<c>notes theme.notes |> transpose(+7)</c>). A rename follows both, in a block on one line and
/// in one over several lines: a value left behind reads a block that is gone, or another block of the song that has the old name.
/// </summary>
public sealed class RenameFollowsValuesTests
{
    private const string Head = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip theme at 1 for 4 { notes 1:0:1:60:100 }\n";

    [Theory]
    [InlineData("midi-clip echo at 1 for 4 { notes theme.notes |> transpose(+7) }\n")]
    [InlineData("midi-clip echo at 1 for 4 { sustain 64;  notes theme.notes |> transpose(+7) }  # theme.notes in a comment stays\n")]
    [InlineData("midi-clip echo at 1 for 4 {\n  notes theme.notes |> transpose(+7)\n}\n")]
    public void A_value_that_reads_the_renamed_block_follows(string echo)
    {
        string song = Head + echo + "midi-clip theme2 at 1 for 4 { notes theme.notes }\nsynth pad at 1 for 4 { from echo.notes -> notes }\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        EditResult renamed = Edits.RenameBlock(doc, "theme", "tune", Corpus.Spec);
        Assert.True(renamed.Ok, renamed.Error);
        string text = Edits.Apply(song, renamed.Edits);
        AmpleDocument after = Parser.Parse(text, Corpus.Spec);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(["tune", "echo", "theme2", "pad"], after.Blocks.Select(b => b.Name));
        Assert.Equal("tune.notes |> transpose(+7)", after.Blocks[1].Parameters.Single(p => p.Name == "notes").Value);
        Assert.Equal("tune.notes", after.Blocks[2].Parameters.Single(p => p.Name == "notes").Value);   // the block with the longer name keeps its own name and reads the new one
        Assert.Equal(echo.Contains('#', StringComparison.Ordinal) ? 1 : 0, text.Split("theme.notes").Length - 1);
    }

    // the two other ways a value names a block: a formula that reads a control, and a voice of a kit; on one line and over several lines, with the same errors before and after
    [Theory]
    [InlineData("curve sweep {\n}\nfilter f { cutoff 110 Hz + 1100 * sweep.level; resonance 1 }\n", "sweep", "cutoff 110 Hz + 1100 * rise.level")]
    [InlineData("curve sweep {\n}\nfilter f {\n  cutoff 110 Hz + 1100 * sweep.level\n  resonance 1\n}\n", "sweep", "cutoff 110 Hz + 1100 * rise.level")]
    [InlineData("synth sweep at 1 for 1 { release 9 ms }\ndrums d at 1 for 1 { kit synth:sweep; seed 5 }\n", "sweep", "kit synth:rise")]
    [InlineData("synth sweep at 1 for 1 { release 9 ms }\ndrums d at 1 for 1 {\n  kit synth:sweep\n  seed 5\n}\n", "sweep", "kit synth:rise")]
    public void A_formula_and_a_voice_of_a_kit_follow_the_rename(string body, string block, string wanted)
    {
        string song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n" + body;
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        EditResult renamed = Edits.RenameBlock(doc, block, "rise", Corpus.Spec);
        Assert.True(renamed.Ok, renamed.Error);
        string text = Edits.Apply(song, renamed.Edits);
        Assert.Contains(wanted, text, StringComparison.Ordinal);
        Assert.DoesNotContain(block, text, StringComparison.Ordinal);
        string[] Errors(AmpleDocument d) => [.. d.Diagnostics.Where(x => x.Severity == Severity.Error).Select(x => x.Code).Order()];
        Assert.Equal(Errors(doc), Errors(Parser.Parse(text, Corpus.Spec)));
    }

    // the new name is the name a value already reads elsewhere: nothing is changed twice, and the other block is refused as a second one of that name
    [Fact]
    public void A_rename_to_a_name_that_is_taken_is_refused_and_one_to_a_free_name_changes_each_place_once()
    {
        string song = Head + "midi-clip tune at 1 for 4 { notes 2:0:1:62:100 }\nmidi-clip echo at 1 for 4 { notes theme.notes |> merge(tune.notes) }\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Assert.False(Edits.RenameBlock(doc, "theme", "tune", Corpus.Spec).Ok);
        EditResult renamed = Edits.RenameBlock(doc, "tune", "air", Corpus.Spec);
        Assert.True(renamed.Ok, renamed.Error);
        Assert.Contains("notes theme.notes |> merge(air.notes)", Edits.Apply(song, renamed.Edits), StringComparison.Ordinal);
    }

    // the one reading of block names knows a block on one line: it read from the line behind the header, and so found nothing there
    [Fact]
    public void The_reading_of_block_names_finds_them_in_a_block_on_one_line()
    {
        string song = Head + "midi-clip echo at 1 for 4 { sustain 64; notes theme.notes |> transpose(+7) }\nsynth pad at 1 for 4 { release 9 ms; from echo.notes -> notes }\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Func<string, string, bool> reads = BlockMentions.Reads(doc, Corpus.Spec);
        (int line, BlockMention value) = Assert.Single(BlockMentions.Of(doc, doc.Blocks[1], Corpus.Spec, reads));
        Assert.Equal((2, BlockMentionKind.Value, "theme", "notes"), (line, value.Kind, value.Block, value.Output));
        Assert.Equal("theme", doc.Lines[2].Substring(value.Column, value.Length));
        (_, BlockMention cable) = Assert.Single(BlockMentions.Of(doc, doc.Blocks[2], Corpus.Spec, reads));
        Assert.Equal((BlockMentionKind.Link, "echo"), (cable.Kind, cable.Block));
        Assert.Equal("echo", doc.Lines[3].Substring(cable.Column, cable.Length));
    }

    // outside every block: a constant and a helper of the song read a block as a value in a block does
    [Theory]
    [InlineData("let motif = theme.notes |> transpose(+7)   # theme.notes\n", "notes motif", "let motif = tune.notes |> transpose(+7)   # theme.notes\n")]
    [InlineData("helper up() -> Notes { theme.notes |> transpose(+7) }\n", "notes up()", "helper up() -> Notes { tune.notes |> transpose(+7) }\n")]
    [InlineData("helper up() -> Notes {\n  theme.notes |> transpose(+7)\n}\n", "notes up()", "helper up() -> Notes {\n  tune.notes |> transpose(+7)\n}\n")]
    public void A_constant_and_a_helper_outside_the_blocks_follow_the_rename(string top, string value, string after)
    {
        const string First = "composition \"theme.notes\" { ample 4  tempo 120  master-seed 1 }\n";
        string song = First + top + "midi-clip theme at 1 for 4 { notes 1:0:1:60:100 }\nmidi-clip two at 1 for 4 { " + value + " }\nview {\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        EditResult renamed = Edits.RenameBlock(doc, "theme", "tune", Corpus.Spec);
        Assert.True(renamed.Ok, renamed.Error);
        string text = Edits.Apply(song, renamed.Edits);
        Assert.StartsWith(First + after + "midi-clip tune at 1 for 4 {", text, StringComparison.Ordinal);   // the name of the song and the comment keep the old words
        Assert.DoesNotContain(Parser.Parse(text, Corpus.Spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    // where "outside a block" begins and ends is not read from the look of a line: a comment behind the brace of the composition line, a helper below the view
    // block, and a view block written without its space
    [Theory]
    [InlineData("composition \"x\" { ample 4  tempo 120  master-seed 1 }   # the song\n", "view {\n}\n", "")]
    [InlineData("composition \"x\\\\\" { ample 4  tempo 120  master-seed 1 }   # the song\n", "view {\n}\n", "")]   // a name that ends in a written backslash
    [InlineData("composition \"x\" { ample 4  tempo 120  master-seed 1 }\n", "view {\n  group \"g\" {\n  }\n}\n", "after")]
    [InlineData("composition \"x\" { ample 4  tempo 120  master-seed 1 }\n", "view{\n}\n", "after")]
    [InlineData("composition \"x\" { ample 4  tempo 120  master-seed 1 }\n", "view {\n  group \"g\" {\n    title {\n  }\n}\n", "after")]
    public void A_helper_follows_the_rename_wherever_the_composition_line_and_the_view_block_stand(string first, string view, string where)
    {
        const string Helper = "helper up() -> Notes { theme.notes |> transpose(+7) }\n";
        const string Blocks = "midi-clip theme at 1 for 4 { notes 1:0:1:60:100 }\nmidi-clip two at 1 for 4 { notes up() }\n";
        string song = where == "after" ? first + Blocks + view + Helper : first + Helper + Blocks + view;
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        Assert.True(doc.Diagnostics.All(d => d.Severity != Severity.Error), string.Join(" | ", doc.Diagnostics.Select(d => d.Code + " " + d.Message)));
        EditResult renamed = Edits.RenameBlock(doc, "theme", "tune", Corpus.Spec);
        Assert.True(renamed.Ok, renamed.Error);
        string text = Edits.Apply(song, renamed.Edits);
        Assert.Contains("helper up() -> Notes { tune.notes |> transpose(+7) }", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(text, Corpus.Spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    // a name with a space or another mark goes into a value in quotes, and is found there again
    [Theory]
    [InlineData("my tune")]
    [InlineData("2nd tune")]
    [InlineData("mélodie & co")]
    public void A_name_that_needs_quotes_is_followed_into_a_formula_and_out_of_it(string name)
    {
        const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip theme at 1 for 4 {\n  notes 1:0:1:60:100\n}\n"
            + "midi-clip echo at 1 for 4 {\n  notes theme.notes |> merge(theme.notes)\n}\ncurve sweep {\n}\nfilter f {\n  cutoff 110 Hz + 1100 * sweep.level\n}\n";
        string text = Song;
        foreach ((string from, string to) in new[] { ("theme", name), ("sweep", name + " 2") }) text = Renamed(text, from, to);
        AmpleDocument there = Parser.Parse(text, Corpus.Spec);
        Assert.Equal([name, "echo", name + " 2", "f"], there.Blocks.Select(b => b.Name));
        Assert.Equal(name + " 2", Assert.Single(there.Blocks[3].ControlRefs).Block);
        Assert.Equal(Song, Renamed(Renamed(text, name, "theme"), name + " 2", "sweep"));

        static string Renamed(string text, string from, string to)
        {
            EditResult made = Edits.RenameBlock(Parser.Parse(text, Corpus.Spec), from, to, Corpus.Spec);
            Assert.True(made.Ok, made.Error);
            string after = Edits.Apply(text, made.Edits);
            Assert.Equal([], Parser.Parse(after, Corpus.Spec).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
            return after;
        }
    }

    // a formula cannot write a quote inside a name in quotes, so such a name would break every value that reads the block
    [Fact]
    public void A_name_with_a_quote_in_it_is_refused()
    {
        const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip theme at 1 for 4 {\n  notes 1:0:1:60:100\n}\n";
        EditResult made = Edits.RenameBlock(Parser.Parse(Song, Corpus.Spec), "theme", "the \"big\" one", Corpus.Spec);
        Assert.False(made.Ok);
        Assert.Contains("quote", made.Error, StringComparison.Ordinal);
    }
}
