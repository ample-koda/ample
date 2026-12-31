namespace Ample.Language.Tests;

/// <summary>Two versions of a song in one: a block that one side changed comes along, a block that both changed is a choice.</summary>
public sealed class SongMergeTests
{
    private const string Head = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n";
    private const string Master = "master out {\n  from a.audio -> audio\n}\n";

    [Fact]
    public void What_one_side_changed_added_or_removed_goes_along_and_the_rest_stays()
    {
        string start = Head + Synth("a", 1) + Synth("b", 1) + Synth("c", 1) + Master;
        string mine = Head + Synth("a", 2) + Synth("b", 1) + Synth("c", 1) + Synth("mine", 1) + Master;
        string theirs = Head + Synth("a", 1) + "# louder\n" + Synth("b", 3) + Synth("theirs", 1) + Master;
        SongMerge merge = Of(start, mine, theirs);
        Assert.DoesNotContain(merge.Parts, p => p.State == SongMergeState.Choice);
        Assert.Equal(Head + Synth("a", 2) + "# louder\n" + Synth("b", 3) + Synth("theirs", 1) + Synth("mine", 1) + Master, merge.Text(_ => false));
    }

    [Fact]
    public void A_block_that_both_changed_is_a_choice_and_never_a_mixture()
    {
        string start = Head + Synth("a", 1) + Synth("b", 1), mine = Head + Synth("a", 2) + Synth("b", 1), theirs = Head + Synth("a", 3);
        SongMerge merge = Of(start, mine, theirs);
        SongMergePart part = Assert.Single(merge.Parts, p => p.State == SongMergeState.Choice);
        Assert.Equal(("a", "block a"), (part.What, part.Key));
        Assert.Equal(mine.Replace(Synth("b", 1), string.Empty, StringComparison.Ordinal), merge.Text(_ => false));
        Assert.Equal(theirs, merge.Text(k => k == "block a"));
    }

    [Fact]
    public void A_block_that_one_side_removed_and_the_other_changed_is_a_choice()
    {
        SongMerge merge = Of(Head + Synth("a", 1) + Synth("b", 1), Head + Synth("b", 1), Head + Synth("a", 2) + Synth("b", 1));
        SongMergePart part = Assert.Single(merge.Parts, p => p.State == SongMergeState.Choice);
        Assert.Null(part.Mine);
        Assert.Equal(Head + Synth("b", 1), merge.Text(_ => false));
        Assert.Equal(Head + Synth("a", 2) + Synth("b", 1), merge.Text(_ => true));
    }

    [Fact]
    public void The_same_change_on_both_sides_and_spaces_at_the_end_of_a_line_are_no_choice()
    {
        SongMerge merge = Of(Head + Synth("a", 1), Head + Synth("a", 2), Head + Synth("a", 2).Replace("{\n", "{  \n", StringComparison.Ordinal));
        Assert.All(merge.Parts, p => Assert.Equal(SongMergeState.Stays, p.State));
    }

    [Fact]
    public void Without_a_common_start_only_what_differs_is_a_choice()
    {
        SongMerge merge = SongMerge.Of(null, Parse(Head + Synth("a", 1) + Synth("b", 1)), Parse(Head + Synth("a", 2) + Synth("c", 1)))!;
        Assert.Equal(["Stays", "Choice", "Stays", "Comes"], merge.Parts.Select(p => p.State.ToString()));
    }

    // the order of the blocks is a part with the key "order", and a choice is taken by its key: no part of a song may have that key, whatever its name
    [Fact]
    public void A_block_that_is_called_order_does_not_take_the_key_of_the_order()
    {
        string Named(string name, int octave) => Synth("a", octave).Replace("synth a ", "synth " + name + " ", StringComparison.Ordinal);
        string start = Head + Named("order", 1) + Synth("b", 1);
        SongMerge merge = Of(start, Head + Named("order", 2) + Synth("b", 1), Head + Synth("b", 1) + Named("order", 3));
        Assert.DoesNotContain(merge.Parts, p => p.Key == "order");
        Assert.Contains(merge.Parts, p => p.Key == "block order" && p.State == SongMergeState.Choice);
        Assert.All(merge.Parts, p => Assert.Contains(' ', p.Key));
        Assert.Equal(Head + Synth("b", 1) + Named("order", 2), merge.Text(_ => false));   // the order of theirs, the block of mine: two answers, not one
    }

    [Fact]
    public void The_order_of_the_side_that_moved_blocks_is_taken()
    {
        string start = Head + Synth("a", 1) + Synth("b", 1) + Synth("c", 1);
        Assert.Equal(
            Head + Synth("c", 1) + Synth("a", 2) + Synth("b", 1),
            Of(start, Head + Synth("a", 2) + Synth("b", 1) + Synth("c", 1), Head + Synth("c", 1) + Synth("a", 1) + Synth("b", 1)).Text(_ => false));
    }

    [Fact]
    public void Places_on_the_board_are_never_a_question()
    {
        string start = Head + Synth("a", 1) + "layout a 1 1\n";
        SongMerge merge = Of(start, Head + Synth("a", 1) + "layout a 2 2\n", Head + Synth("a", 1) + Synth("b", 1) + "layout a 3 3\nlayout b 4 4\n");
        Assert.DoesNotContain(merge.Parts, p => p.State == SongMergeState.Choice);
        Assert.Equal(Head + Synth("a", 1) + Synth("b", 1) + "layout a 2 2\nlayout b 4 4\n", merge.Text(_ => false));
    }

    [Fact]
    public void The_line_ends_of_this_side_stay()
    {
        string start = Head + Synth("a", 1), mine = Head + Synth("a", 1) + Synth("b", 1);
        SongMerge merge = Of(start, mine.Replace("\n", "\r\n", StringComparison.Ordinal), Head + Synth("a", 2));
        Assert.Equal((Head + Synth("a", 2) + Synth("b", 1)).Replace("\n", "\r\n", StringComparison.Ordinal), merge.Text(_ => false));
    }

    [Fact]
    public void A_text_with_an_open_brace_has_no_parts() =>
        Assert.Null(SongMerge.Of(null, Parse(Head + "synth a at 1 for 1 {\n  wave saw\n"), Parse(Head)));

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_song_of_the_repository_is_its_parts_again_and_a_merge_with_no_changes_leaves_it()
    {
        List<string> wrong = [], uncut = [];
        int read = 0;
        foreach (string file in Directory.EnumerateFiles(Corpus.Root, "*.amplet", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(Corpus.Root, file).Replace("\\", "/", StringComparison.Ordinal);
            if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("node_modules", StringComparison.Ordinal)) continue;
            string text = File.ReadAllText(file);
            AmpleDocument doc = Parse(text);
            read++;
            if (SongParts.Of(doc) is not { } parts)
            {
                if (!doc.Diagnostics.Any(d => d.Severity == Severity.Error)) uncut.Add(rel);
                continue;
            }

            string plain = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (parts.Joined().Replace("\r\n", "\n", StringComparison.Ordinal) != plain) wrong.Add(rel);
            if (SongMerge.Of(doc, doc, doc)!.Text(_ => true).Replace("\r\n", "\n", StringComparison.Ordinal) != plain) wrong.Add("merge " + rel);
        }

        Assert.True(read > 20);
        Assert.Empty(wrong);
        Assert.Empty(uncut);
    }

    private static string Synth(string name, int octave) => $"synth {name} at 1 for 1 {{\n  notes C{octave + 1}:1/4\n}}\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static SongMerge Of(string start, string mine, string theirs) => SongMerge.Of(Parse(start), Parse(mine), Parse(theirs))!;

    // a statement at the top takes the indented lines below it as its own; a block that stands indented below it is a block, on one line or over several
    [Theory]
    [InlineData("  synth a at 1 for 1 { wave saw }\n")]
    [InlineData("  synth a at 1 for 1 {\n    wave saw\n  }\n")]
    public void An_indented_block_below_a_statement_is_a_part_of_its_own(string block)
    {
        SongParts parts = SongParts.Of(Parse(Head + "let motif = c4 d4\n" + block))!;
        Assert.Contains("block a", parts.Keys);
        Assert.Contains(parts.Keys, k => k.StartsWith("named let motif", StringComparison.Ordinal));
        Assert.Equal("a", parts.What("block a"));
    }
}
