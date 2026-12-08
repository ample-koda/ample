namespace Ample.Language.Tests;

/// <summary>AMP2264: a note, a curve point or a drum song beyond the length of its block.
/// Bars count from 1 inside a placed block, so a block at bar 5 for 4 bars knows bars 1 to 4.</summary>
public sealed class OutOfBlockTests
{
    private static IReadOnlyList<Diagnostic> Check(string blocks)
    {
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n" + blocks;
        return Parser.Parse(song, Corpus.Spec).Diagnostics;
    }

    private static string Filter(string cutoff) =>
        "synth s at 5 for 4 {\n  wave saw\n}\n\nfilter f at 5 for 4 {\n  cutoff " + cutoff + "\n  from s.audio -> audio\n}\n";

    [Fact]
    public void A_curve_point_beyond_the_block_is_reported_with_the_bar_and_the_length()
    {
        Diagnostic d = Assert.Single(Check(Filter("auto(5:200, 7:2000, 9:200)")), x => x.Code == "AMP2264");
        Assert.Contains("bar 9", d.Message, StringComparison.Ordinal);
        Assert.Contains("4 bars", d.Message);
        Assert.Contains("count from 1", d.Message);
    }

    [Theory]
    [InlineData("auto(1:200, 3:2000, 5:200)")]   // a point on the end of the block (bar 5 of a 4-bar block) closes the curve
    [InlineData("auto(1:200, 4:2000)")]
    [InlineData("2000")]
    public void A_curve_inside_the_block_is_quiet(string cutoff)
    {
        Assert.DoesNotContain(Check(Filter(cutoff)), x => x.Code == "AMP2264");
    }

    [Fact]
    public void Notes_in_bars_5_to_8_that_feed_a_block_at_bar_5_for_4_bars_are_reported()
    {
        string clip = "midi-clip line {\n  notes 5:0:1:36:100 6:0:1:38:100 8:0:1:36:100\n}\n\n";
        string kit = "drum-voice kit at 5 for 4 {\n  voice kick { preset 808-kick }\n  voice snare { preset 909-snare }\n  from line.notes -> notes\n}\n";
        string blocks = clip + kit;
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        Diagnostic d = Assert.Single(Check(blocks), x => x.Code == "AMP2264");
        Assert.Contains("bar 8", d.Message);
        Assert.Contains("4 bars", d.Message);
    }

    [Fact]
    public void Notes_inside_the_block_are_quiet()
    {
        string blocks = "midi-clip line {\n  notes 1:0:1:36:100 4:0:1:38:100\n}\n\nsynth s at 5 for 4 {\n  wave saw\n  from line.notes -> notes\n}\n";
        Assert.DoesNotContain(Check(blocks), x => x.Code == "AMP2264");
    }

    [Fact]
    public void A_clip_placed_for_4_bars_with_a_note_in_bar_6_is_reported()
    {
        Diagnostic d = Assert.Single(Check("midi-clip line at 5 for 4 {\n  notes 5:0:1:36:100 6:0:1:38:100\n}\n"), x => x.Code == "AMP2264");
        Assert.Contains("bar 6", d.Message);
    }

    [Fact]
    public void A_drum_song_longer_than_its_block_is_reported()
    {
        string blocks = "drums d at 1 for 4 {\n  patterns \"verse=kick:x...\"\n  song verse*6\n}\n";
        Diagnostic d = Assert.Single(Check(blocks), x => x.Code == "AMP2264");
        Assert.Contains("6 bars", d.Message);
    }

    [Fact]
    public void A_pattern_lane_with_more_steps_than_the_block_has_is_reported()
    {
        string blocks = "drums d at 1 for 1 {\n  pattern kick:x...x...x...x...x...x...x...x...\n}\n";
        Assert.Contains(Check(blocks), x => x.Code == "AMP2264");
        Assert.DoesNotContain(Check("drums d at 1 for 2 {\n  pattern kick:x...x...x...x...x...x...x...x...\n}\n"), x => x.Code == "AMP2264");
    }
}
