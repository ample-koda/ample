namespace Ample.Language.Tests;

/// <summary>The edits of a note pipeline on a clip that stands on one line: what stands after the notes on that line stays, and the song still loads.</summary>
public sealed class NoteBakeOneLineTests
{
    private const string Header = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n";
    private const string A = "midi-clip a at 1 for 1 { notes 1:0:1:60:100 1:1:1:62:100 }\n";
    private const string Tail = "; bars 1; sustain 64 }\n";

    private static string Song(string notes, string before = "") => Header + A + "midi-clip b { " + before + "notes " + notes + Tail;

    /// <summary>The song loads, the clip kept its settings after the notes, and the clip that was not touched still stands on its line.</summary>
    private static BlockNode Sound(string text, string block = "b")
    {
        AmpleDocument doc = Parser.Parse(text, Corpus.Spec);
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} {d.Message}"));
        BlockNode b = doc.Blocks.Single(x => x.Name == block);
        Assert.Equal("1", b.Parameters.Single(p => p.Name == "bars").Value);
        Assert.Equal("64", b.Parameters.Single(p => p.Name == "sustain").Value);
        Assert.Contains(A, text, StringComparison.Ordinal);
        return b;
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Plain_notes_keep_what_stands_after_the_notes(string end)
    {
        string song = Song("a.notes |> transpose(+3)").Replace("\n", end, StringComparison.Ordinal);
        BakeOutcome outcome = NoteBake.Detach(song, Corpus.Spec, "b", new ParseOptions());
        Assert.Equal(2, outcome.Notes);
        Assert.Equal("1:0:1:63:100 1:1:1:65:100", Sound(outcome.Text.Replace("\r\n", "\n", StringComparison.Ordinal)).Parameters.Single(p => p.Name == "notes").Value);
        Assert.Equal(end == "\r\n", outcome.Text.Contains("\r\n", StringComparison.Ordinal));
        Assert.DoesNotContain("\r\r", outcome.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("s")]
    public void A_bake_keeps_what_stands_after_the_notes(string? stage)
    {
        string song = Song(stage is null ? "a.notes |> transpose(+3)" : "a.notes |> transpose(+3) |> bake s");
        BakeOutcome outcome = NoteBake.Bake(song, Corpus.Spec, "b", stage, null, new ParseOptions());
        Assert.Equal(2, outcome.Notes);
        Assert.Contains("notes-hash", outcome.Text, StringComparison.Ordinal);
        Assert.Contains("1:0:1:63:100", outcome.Text, StringComparison.Ordinal);
        Sound(outcome.Text);
        Assert.Equal(outcome.Text, NoteBake.Bake(outcome.Text, Corpus.Spec, "b", stage, null, new ParseOptions()).Text);   // and a second bake of what it wrote changes nothing
    }

    [Fact]
    public void An_editable_piece_is_written_and_what_stands_after_the_notes_stays()
    {
        string text = NoteBake.SetEditable(Song("a.notes |> concat(editable { notes 1:0:1:70:100 })"), Corpus.Spec, "b", 0, "1:0:1:80:100 1:1:1:82:100");
        Assert.Contains("1:1:1:82:100", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1:0:1:70:100", text, StringComparison.Ordinal);
        Sound(text);
    }

    [Theory]
    [InlineData(NoteBake.SeedCopyMode.Fork, "stable(\"verse\").fork(", "stable(\"feel\").fork(")]
    [InlineData(NoteBake.SeedCopyMode.Independent, "stable(\"verse_2\")", "stable(\"feel_2\")")]
    public void New_seeds_for_a_copy_keep_what_stands_after_them(NoteBake.SeedCopyMode mode, string notes, string stream)
    {
        string song = Song("a.notes |> humanize(timing=30ms, seed=stable(\"verse\"))", "random-stream drift stable(\"feel\"); ");
        string text = NoteBake.CopySeeds(song, Corpus.Spec, "b", mode);
        Assert.Contains(notes, text, StringComparison.Ordinal);
        Assert.Contains(stream, text, StringComparison.Ordinal);
        Sound(text);
    }

    [Theory]
    [InlineData(NoteBake.SeedCopyMode.Reuse)]
    [InlineData(NoteBake.SeedCopyMode.Fork)]
    [InlineData(NoteBake.SeedCopyMode.Independent)]
    public void A_copy_of_a_clip_on_one_line_is_a_whole_clip_and_the_first_one_stays_as_it_is(NoteBake.SeedCopyMode mode)
    {
        string song = Song("a.notes |> humanize(timing=30ms, seed=stable(\"verse\"))");
        string text = NoteBake.DuplicateClip(song, Corpus.Spec, "b", "b-2", mode);
        Assert.StartsWith(song, text, StringComparison.Ordinal);   // the copy comes after it, and nothing before it changed
        Sound(text);
        Sound(text, "b-2");
    }

    [Fact]
    public void A_seed_that_is_picked_keeps_the_rest_of_the_line()
    {
        (string text, int count) = NoteBake.PickSeeds(Song("a.notes |> humanize(timing=30ms, seed=random-seed())"), () => 77);
        Assert.Equal(1, count);
        Assert.Contains("seed=77)", text, StringComparison.Ordinal);
        Sound(text);
    }
}
