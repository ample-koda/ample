using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// What lights up while Live Preview plays (J1.1): the same marks as the web's <c>web/lib/listen-highlight.mjs</c> (held together by
/// <c>spec-tests/twins/listen.json</c>) and the heard time mapped back to the take.
/// </summary>
public sealed class ListenHighlightTests
{
    private static readonly string Song = string.Join("\n",
        "composition \"t\" { ample 1 tempo 120 }",
        "midi-clip lead at 1 for 2 {",
        "  notes \"1:0:1:60:90 1:1:2:62:90 2:0:4:64:90\"",
        "}",
        "midi-clip keys {",
        "  chords Am F.G C",
        "}",
        string.Empty);

    [Fact]
    public void The_note_that_sounds_is_lit_and_the_chord_of_a_shared_bar_changes_half_way()
    {
        string Lit(string block, double bar) => string.Join(",", ListenHighlight.Marks(Song, block, bar).Where(m => m.Now).Select(m => Song[m.From..m.To]));
        Assert.Equal("1:1:2:62:90", Lit("lead", 1.3));
        Assert.Equal("2:0:4:64:90", Lit("lead", 2.5));
        Assert.StartsWith("F", Lit("keys", 2.4), StringComparison.Ordinal);   // the first half of bar 2 is F
        Assert.StartsWith("G", Lit("keys", 2.6), StringComparison.Ordinal);
        Assert.Empty(ListenHighlight.Marks(Song, "nope", 1));
    }

    [Fact]
    public void A_clip_with_a_melody_and_chords_lights_the_melody_that_it_plays()
    {
        string both = Song.Replace("  chords Am F.G C\n", "  chords Am F.G C\n  melody mf c4:1 r:1 e4:2 g4:4\n", StringComparison.Ordinal);
        Assert.Equal(["c4:1"], ListenHighlight.Marks(both, "keys", 1.1).Where(m => m.Now).Select(m => both[m.From..m.To]));
    }

    [Fact]
    public void A_time_in_the_heard_loop_maps_back_to_the_take()
    {
        (double, double)[] heard = [(1, 2), (5, 6)];
        Assert.Equal(1.5, ListenSegments.TakeTimeAt(heard, 0.5), 9);
        Assert.Equal(5.25, ListenSegments.TakeTimeAt(heard, 1.25), 9);
        Assert.Equal(1.5, ListenSegments.TakeTimeAt(heard, 2.5), 9);   // wrapped
    }
}
