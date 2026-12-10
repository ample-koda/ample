namespace Ample.Serendipity.Tests;

/// <summary>The generators of the roll (arpeggiate, riff machine, chord stamp), as the web roll-tools, riff and chords modules make them.</summary>
public sealed class RollToolsTests
{
    private static readonly ToolNote[] CMajor = [new(0, 2, 60, 90), new(0, 2, 64, 100), new(0, 2, 67, 110)];

    [Fact]
    public void An_up_arpeggio_steps_through_the_chord_over_its_length()
    {
        IReadOnlyList<ToolNote> arp = RollTools.Arpeggiate(CMajor, "up", 0.5, 80);
        Assert.Equal([60, 64, 67, 60], arp.Select(n => n.Pitch));
        Assert.Equal([0, 0.5, 1, 1.5], arp.Select(n => n.Start));
        Assert.All(arp, n => Assert.Equal(0.4, n.Length, 9));
        Assert.All(arp, n => Assert.Equal(100, n.Velocity));
    }

    [Theory]
    [InlineData("down", new[] { 67, 64, 60, 67 })]
    [InlineData("updown", new[] { 60, 64, 67, 64 })]
    public void Down_and_updown_arpeggios(string mode, int[] pitches) =>
        Assert.Equal(pitches, RollTools.Arpeggiate(CMajor, mode, 0.5).Select(n => n.Pitch));

    [Fact]
    public void Two_octaves_climb_after_each_round_and_random_is_seeded()
    {
        Assert.Equal([60, 64, 67, 72], RollTools.Arpeggiate(CMajor, "up", 0.5, 80, 2).Select(n => n.Pitch));
        Assert.Equal(RollTools.Arpeggiate(CMajor, "random", 0.25, 80, 1, 7), RollTools.Arpeggiate(CMajor, "random", 0.25, 80, 1, 7));
        Assert.Empty(RollTools.Arpeggiate([], "up"));
    }

    [Fact]
    public void A_riff_is_the_same_for_a_seed_and_stays_near_its_root()
    {
        IReadOnlyList<ToolNote> a = RollTools.Riff(4, 4, 2, 60, 4, 60, 7, 80, 3), b = RollTools.Riff(4, 4, 2, 60, 4, 60, 7, 80, 3);
        Assert.Equal(a, b);
        Assert.NotEmpty(a);
        Assert.All(a, n => Assert.InRange(n.Pitch, 53, 67));
        Assert.All(a, n => Assert.InRange(n.Start, 4, 12));
        Assert.NotEqual(a, RollTools.Riff(4, 4, 2, 60, 4, 60, 7, 80, 4));
        Assert.Equal(16, RollTools.Riff(0, 4, 2, 100).Count);   // every step sounds at full density
        Assert.All(RollTools.Riff(0, 4, 1, 100, 4, 60, 7, 80, 1, p => 60), n => Assert.Equal(60, n.Pitch));
    }

    [Theory]
    [InlineData("major", 0, false, false, false, null, new[] { 60, 64, 67 })]
    [InlineData("major", 1, false, false, false, null, new[] { 64, 67, 72 })]
    [InlineData("maj7", 0, false, true, false, null, new[] { 55, 60, 64, 71 })]
    [InlineData("min7", 0, false, false, true, 36, new[] { 36, 60, 63, 67, 70, 72 })]
    [InlineData("major", 0, true, false, false, null, new[] { 60, 67, 76 })]
    public void A_stamped_chord_has_the_voicing_of_the_web(string chord, int inversion, bool spread, bool drop2, bool octave, int? bass, int[] pitches) =>
        Assert.Equal(pitches, RollTools.ChordPitches(60, chord, new ChordVoicing(inversion, spread, drop2, octave, bass)));

    [Fact]
    public void An_unknown_chord_gives_nothing_and_every_chord_is_listed_once() =>
        Assert.Multiple(
            () => Assert.Null(RollTools.ChordPitches(60, "nonsense")),
            () => Assert.Equal(RollTools.Chords.Count, RollTools.Chords.Select(c => c.Id).Distinct().Count()),
            () => Assert.Equal(47, RollTools.Chords.Count));   // the 47 chords of web/lib/chords.mjs
}

/// <summary>Writing the notes of a tool into the notes text of a clip.</summary>
public sealed class RollToolsTextTests
{
    [Fact]
    public void Added_notes_are_written_in_bars_and_beats_and_the_chord_of_an_arpeggio_goes()
    {
        string text = "\"1:0:2:60:90 1:0:2:64:100 3:0:1:72:80 1:0:1:60:90:1:0:5\"";
        string next = RollTools.WithNotes(text, 4, [new ToolNote(0, 0.4, 60, 95), new ToolNote(4.5, 0.4, 64, 95)], [new ToolNote(0, 2, 60, 90), new ToolNote(0, 2, 64, 100)]);
        Assert.Equal("1:0:0.4:60:95 2:0.5:0.4:64:95 3:0:1:72:80 1:0:1:60:90:1:0:5", next);   // the entry the roll does not read stays as written
    }

    [Fact]
    public void An_empty_clip_gets_the_notes() =>
        Assert.Equal("1:0:1:60:96 1:0:1:64:96", RollTools.WithNotes(string.Empty, 4, [new ToolNote(0, 1, 64, 96), new ToolNote(0, 1, 60, 96)]));
}
