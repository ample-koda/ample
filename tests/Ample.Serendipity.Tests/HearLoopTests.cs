namespace Ample.Serendipity.Tests;

/// <summary>What goes round while a block is heard on its own: the bars with its notes (2026-12-30).</summary>
public sealed class HearLoopTests
{
    // a bar of 4 beats: a note on beat 1 of the given bars of the clip
    private static NoteArt Notes(int bars, params int[] on) => new(4, bars, [.. on.Select(b => new NoteMark((b - 1) * 4, 2, 0.5))]) { Once = true };

    [Fact]
    public void The_bars_begin_at_the_first_note_and_not_at_the_clip()
    {
        Assert.Equal((9, 12), HearLoop.Bars([(1, 16, Notes(16, 9, 10, 11))]));
        Assert.Equal((3, 21), HearLoop.Bars([(3, 4, Notes(4, 1)), (17, 8, Notes(8, 4))]));
    }

    [Fact]
    public void Notes_that_are_placed_by_another_block_count_there() =>
        Assert.Equal((5, 6), HearLoop.Bars([(1, 32, Notes(4, 1) with { Placed = [(5, 4)] })]));

    [Fact]
    public void Without_notes_the_clip_counts_and_without_a_clip_nothing_goes_round()
    {
        Assert.Equal((5, 9), HearLoop.Bars([(5, 4, null)]));
        Assert.Null(HearLoop.Bars([]));
        Assert.Null(HearLoop.Bars([(1, 4, Notes(4))]));
    }

    [Theory]
    [InlineData(true, false, 20.01, true)]    // the end of the bars
    [InlineData(true, false, 23.5, true)]     // the same after an edit that took seconds to be made
    [InlineData(true, false, 0.02, true)]     // the song itself came round
    [InlineData(true, false, 9.9, false)]     // told a little before the start
    [InlineData(true, false, 12, false)]
    [InlineData(true, true, 40, false)]       // the person jumped past them
    [InlineData(true, true, 3, false)]        // or before them
    [InlineData(false, false, 3.03, false)]   // and plays on from there
    [InlineData(false, false, 40.03, false)]
    public void The_playback_goes_back_at_the_end_and_a_jump_of_the_person_stays(bool inside, bool jumped, double place, bool back) =>
        Assert.Equal(back, HearLoop.Look(inside, jumped, place, 10, 20).Back);

    [Fact]
    public void After_a_jump_before_the_bars_they_go_round_again_from_their_end()
    {
        bool inside = HearLoop.Look(true, true, 3, 10, 20).Inside;
        Assert.False(inside);
        inside = HearLoop.Look(inside, false, 10.02, 10, 20).Inside;
        Assert.True(HearLoop.Look(inside, false, 20, 10, 20).Back);
    }

    [Fact]
    public void What_began_while_a_press_waited_counts_and_what_only_ended_does_not()
    {
        PlaybackNow silent = new(3, null, null), built = new(3, "song", null);
        Assert.False(HearLoop.Replaced(silent, silent));
        Assert.False(HearLoop.Replaced(built, silent));
        Assert.True(HearLoop.Replaced(silent, built));
        Assert.True(HearLoop.Replaced(built, built with { Built = "other" }));
        Assert.True(HearLoop.Replaced(silent, silent with { Asked = 4 }));
        Assert.True(HearLoop.Replaced(silent, silent with { Alone = "block" }));
    }

    [Fact]
    public void Only_the_playback_it_began_in_is_its_own()
    {
        object song = new(), other = new();
        Assert.True(HearLoop.Owns(3, 3, song, song));
        Assert.True(HearLoop.Owns(3, 3, song, null));     // it is still being made
        Assert.False(HearLoop.Owns(3, 4, song, song));    // Play was pressed again on the same song
        Assert.False(HearLoop.Owns(3, 3, song, other));
    }
}
