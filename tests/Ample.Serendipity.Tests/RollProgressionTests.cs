namespace Ample.Serendipity.Tests;

/// <summary>A chord progression for the piano roll: which chords the numerals are, and how the notes lie.</summary>
public sealed class RollProgressionTests
{
    private static string Chords(string numerals, int key, bool minor) =>
        string.Join(" | ", (RollTools.ProgressionChords(numerals, key, minor) ?? []).Select(c => string.Join(' ', c)));

    [Theory]
    [InlineData("I - V - vi - IV", 60, false, "60 64 67 | 67 71 74 | 69 72 76 | 65 69 72")]     // C G Am F
    [InlineData("i - VI - III - VII", 57, true, "57 60 64 | 65 69 72 | 60 64 67 | 67 71 74")]   // Am F C G
    [InlineData("i, bVI bVII", 57, true, "57 60 64 | 65 69 72 | 67 71 74")]                     // a flat that the minor key has already
    [InlineData("I bVII", 60, false, "60 64 67 | 70 74 77")]
    [InlineData("ii7 V7 Imaj7", 60, false, "62 65 69 72 | 67 71 74 77 | 60 64 67 71")]
    [InlineData("viidim", 60, false, "71 74 77")]
    public void Numerals_are_chords_of_the_key(string numerals, int key, bool minor, string pitches) => Assert.Equal(pitches, Chords(numerals, key, minor));

    [Theory]
    [InlineData("I - H")]
    [InlineData("VIII")]
    [InlineData("I\n!")]
    [InlineData("")]
    public void A_word_that_is_no_numeral_makes_nothing(string numerals) => Assert.Null(RollTools.ProgressionChords(numerals, 60, false));

    [Fact]
    public void Every_progression_of_the_list_can_be_read() =>
        Assert.All(RollTools.Progressions, p => Assert.NotNull(RollTools.ProgressionChords(p.Numerals, 60, p.Minor)));

    [Fact]
    public void Near_inversions_keep_the_tones_and_move_the_hands_less()
    {
        IReadOnlyList<IReadOnlyList<int>> chords = RollTools.ProgressionChords("I - V - vi - IV", 60, false)!;
        IReadOnlyList<ToolNote> plain = RollTools.Progression(chords, 4, 2, close: false), near = RollTools.Progression(chords, 4, 2);
        Assert.Equal([4.0, 6.0, 8.0, 10.0], near.Select(n => n.Start).Distinct());
        Assert.All(near, n => Assert.Equal(2, n.Length));
        foreach (IGrouping<double, ToolNote> chord in near.GroupBy(n => n.Start))
        {
            Assert.Equal(plain.Where(n => n.Start == chord.Key).Select(n => n.Pitch % 12).Order(), chord.Select(n => n.Pitch % 12).Order());
        }

        static double Way(IReadOnlyList<ToolNote> notes)
        {
            double[] middles = [.. notes.GroupBy(n => n.Start).Select(g => g.Average(n => n.Pitch))];
            return middles.Zip(middles.Skip(1), (a, b) => Math.Abs(a - b)).Sum();
        }

        Assert.True(Way(near) < Way(plain) / 2, $"{Way(near)} against {Way(plain)}");
    }

    [Fact]
    public void The_root_can_sound_an_octave_lower_too() =>
        Assert.Equal([48, 60, 64, 67], RollTools.Progression(RollTools.ProgressionChords("I", 60, false)!, 0, 4, bass: true).Select(n => n.Pitch));
}
