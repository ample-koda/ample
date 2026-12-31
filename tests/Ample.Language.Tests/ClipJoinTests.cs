namespace Ample.Language.Tests;

/// <summary><see cref="ClipJoin"/>: clips of a block that touch become one.</summary>
public sealed class ClipJoinTests
{
    private const string Head = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\n\n";

    private static SongEditContext Context => new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());

    private static SongEditResult Joined(string places, string more, params int[] starts) =>
        ClipJoin.Join(Head + $"synth s {places} {{\n  wave saw\n{more}}}\n", Context, "s", starts);

    [Theory]
    [InlineData("at 1 for 2, 3 for 2, 9 for 4", "synth s at 1 for 4, 9 for 4 {", 3, 1)]
    [InlineData("at 1 for 2, 3 for 2, 5 for 1", "synth s at 1 for 5 {", 1, 3, 5)]
    [InlineData("at 1 for 2, 3 for 2, 5 for 1", "synth s at 1 for 2, 3 for 3 {", 3, 5)]
    public void Clips_that_touch_become_one_and_the_others_stay(string places, string header, params int[] starts)
    {
        SongEditResult made = Joined(places, string.Empty, starts);
        Assert.True(made.Ok, made.Error);
        Assert.Contains(header, made.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_bars_it_plays_are_the_same()
    {
        static HashSet<int> Bars(string text) =>
            [.. Parser.Parse(text, Corpus.Spec).Blocks.Single(b => b.Name == "s").Parts.SelectMany(p => Enumerable.Range(p.At, p.Length))];
        string before = Head + "synth s at 2 for 3, 5 for 2, 12 for 1 {\n}\n";
        Assert.Equal(Bars(before), Bars(ClipJoin.Join(before, Context, "s", [2, 5]).Text!));
    }

    [Theory]
    [InlineData("at 1 for 2, 5 for 2", "", 1, 5)]       // bars between them
    [InlineData("at 1 for 2, 3 for 2", "", 1)]          // one clip
    [InlineData("at 1 for 2, 3 for 2", "", 1, 4)]       // no clip begins at bar 4
    public void What_does_not_touch_is_refused(string places, string more, params int[] starts) => Assert.False(Joined(places, more, starts).Ok);

    [Fact]
    public void A_clip_that_begins_again_at_every_placement_stays_as_it_is()
    {
        string song = Head + "midi-clip n at 1 for 2, 3 for 2 {\n  placements restart\n  notes 1:0:1:60:90\n}\n";
        SongEditResult made = ClipJoin.Join(song, Context, "n", [1, 3]);
        Assert.False(made.Ok);
        Assert.Contains("begins again", made.Error, StringComparison.Ordinal);
    }
}
