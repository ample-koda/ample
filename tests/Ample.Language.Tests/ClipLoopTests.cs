namespace Ample.Language.Tests;

public class ClipLoopTests
{
    private const string Melody = "c4:1 d4:1 e4:2";   // one bar long
    private static readonly int[] TwoNotes = [0, 0];

    [Fact]
    public void Without_loop_a_melody_plays_once_and_chords_repeat()
    {
        // the output of the language before the loop option, kept as it was
        Assert.Equal("1:0:1:60:96 1:1:1:62:96 1:2:2:64:96", ClipShorthand.ClipNotes(Melody, null, 4));
        Assert.Equal("1:0:4:57:96 1:0:4:60:96 1:0:4:64:96 2:0:4:53:96 2:0:4:57:96 2:0:4:60:96 3:0:4:57:96 3:0:4:60:96 3:0:4:64:96 4:0:4:53:96 4:0:4:57:96 4:0:4:60:96",
            ClipShorthand.ClipNotes(null, "Am F", 4));
    }

    [Theory]
    [InlineData("off", "1:")]
    [InlineData("on", "1: 2: 3: 4:")]
    [InlineData("2", "1: 2:")]
    [InlineData("until 3", "1: 2: 3:")]
    public void A_melody_loops_as_the_option_says(string loop, string bars)
    {
        Assert.True(ClipLoop.TryParse(loop, out ClipLoop? parsed));
        string notes = ClipShorthand.ClipNotes(Melody, null, 4, 4.0, parsed)!;
        string[] seen = [.. notes.Split(' ').Select(n => n[..(n.IndexOf(':', StringComparison.Ordinal) + 1)]).Distinct()];
        Assert.Equal(bars.Split(' '), seen);
    }

    [Theory]
    [InlineData("off", 2)]
    [InlineData("on", 4)]
    [InlineData("2", 4)]
    [InlineData("until 3", 3)]
    public void Chords_loop_as_the_option_says(string loop, int barsPlayed)
    {
        Assert.True(ClipLoop.TryParse(loop, out ClipLoop? parsed));
        string notes = ClipShorthand.ClipNotes(null, "Am F", 4, 4.0, parsed)!;
        Assert.Equal(barsPlayed, notes.Split(' ').Select(n => n[..n.IndexOf(':', StringComparison.Ordinal)]).Distinct().Count());
    }

    [Fact]
    public void A_melody_loop_stops_at_the_end_of_the_clip()
    {
        Assert.True(ClipLoop.TryParse("on", out ClipLoop? on));
        Assert.Equal(12, ClipShorthand.ClipNotes("c4:1 d4:1 e4:2 c4:1 d4:1 e4:2", null, 4, 4.0, on)!.Split(' ').Length);   // a two bar melody: two plays
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("off", true)]
    [InlineData("on", true)]
    [InlineData("3", true)]
    [InlineData("until 8", true)]
    [InlineData("0", false)]
    [InlineData("until", false)]
    [InlineData("twice", false)]
    [InlineData("until x", false)]
    public void The_loop_text_is_checked(string text, bool ok) => Assert.Equal(ok, ClipLoop.TryParse(text, out _));

    [Theory]
    [InlineData("on", "c4:1 d4:1 e4:2", 3)]
    [InlineData("on", "r:4 r:4", 0)]
    [InlineData("3", "c4:1 d4:1 e4:2", 9)]
    [InlineData("until 2", "c4:1 d4:1 e4:2", 6)]
    [InlineData("off", "c4:1 d4:1 e4:2 c4:1", 4)]
    public async Task A_melody_clip_without_a_length_is_as_long_as_its_melody_and_returns_at_once(string loop, string melody, int count)
    {
        // no bars and no placement: `loop on` plays the melody once (the clip is as long as its melody, MelodyBeats) instead of up to int.MaxValue bars;
        // `loop 3` and `until 2` make the clip as long as they say, as before;
        // run on another thread with a time limit, so a regression fails here instead of filling the memory
        Assert.True(ClipLoop.TryParse(loop, out ClipLoop? parsed));
        string? made = await Task.Run(() => ClipShorthand.ClipNotes(melody, null, null, 4.0, parsed)).WaitAsync(TimeSpan.FromSeconds(5));   // TimeoutException after 5 s
        Assert.Equal(count, (made ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void A_loop_never_makes_more_notes_than_the_pipeline_allows()
    {
        // two notes copied over a clip of a million bars: the copies stop at NotePipeline.MaxEvents, as the pipeline stops its own values
        Assert.True(ClipLoop.TryParse("on", out ClipLoop? on));
        int count = on!.Value.Apply(TwoNotes, n => n, 1_000_000, (n, _, offset) => n + offset).Count();
        Assert.Equal(NotePipeline.MaxEvents, count);
    }

    [Theory]
    [InlineData("until 2", "0 1")]
    [InlineData("until 3", "0 1 2")]
    [InlineData("2", "0 1 2 3")]
    [InlineData("off", "0 1 2 3")]
    public void Notes_stop_at_until_also_in_the_first_play(string loop, string bars)
    {
        // a part of four bars (one note in each) in a clip of eight bars: "until 2" leaves bars 2 and 3 of the first play silent, as melody and chords do
        Assert.True(ClipLoop.TryParse(loop, out ClipLoop? parsed));
        int[] notes = [0, 1, 2, 3];
        int[] played = [.. parsed!.Value.Apply(notes, n => n, 8, (n, _, offset) => n + offset)];
        Assert.Equal(bars, string.Join(' ', played.Where(b => b < 4)));
        Assert.All(played, b => Assert.True(b < Math.Min(8, parsed.Value.Until)));
    }

    [Theory]
    [InlineData("c4:1/4 d4:1/8 e4:1/2 f4:3/8 g4:2 a4:1/0 b4:1/x", "1 0.5 2 1.5 2 1 1")]
    public void A_fraction_in_a_melody_is_a_note_value_and_a_number_is_beats(string melody, string beats)
    {
        // a bar of 8 beats keeps the notes from being cut at a bar line
        string[] got = [.. ClipShorthand.MelodyWithVelocity(melody, 1, 4, 8.0).Select(n => n.Beats.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture))];
        Assert.Equal(beats.Split(' '), got);
        Assert.Equal(9, ClipShorthand.MelodyBeats(melody), 6);
    }

    [Fact]
    public void The_legacy_option_reads_every_fraction_as_one_beat()
    {
        Assert.True(ClipShorthand.IsLegacyLengths("ample-legacy-v0.1.32"));
        Assert.False(ClipShorthand.IsLegacyLengths("note-values"));
        string[] got = [.. ClipShorthand.MelodyWithVelocity("c4:1/8 d4:1/2 e4:3/4", 1, 4, 8.0, true).Select(n => n.Beats.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture))];
        Assert.Equal(["1", "1", "1"], got);
        Assert.Equal(3, ClipShorthand.MelodyBeats("c4:1/8 d4:1/2 e4:3/4", true), 6);
    }
}
