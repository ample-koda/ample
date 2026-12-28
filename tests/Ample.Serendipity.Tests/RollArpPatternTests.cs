namespace Ample.Serendipity.Tests;

/// <summary>Arpeggios from a pattern of steps.</summary>
public sealed class RollArpPatternTests
{
    private static readonly ToolNote[] CMajor = [new(0, 2, 60, 90), new(0, 2, 64, 90), new(0, 2, 67, 90)];

    private static string Of(string pattern, double rate = 0.5, IReadOnlyList<ToolNote>? notes = null) =>
        string.Join(' ', RollTools.ArpeggiateChords(notes ?? CMajor, pattern, rate, 100)!.Select(n => FormattableString.Invariant($"{n.Start}:{n.Length}:{n.Pitch}:{n.Velocity}")));

    [Theory]
    [InlineData("1 3 2 3", "0:0.5:60:90 0.5:0.5:67:90 1:0.5:64:90 1.5:0.5:67:90")]
    [InlineData("3 4 5", "0:0.5:67:90 0.5:0.5:72:90 1:0.5:76:90 1.5:0.5:67:90")]             // past the chord: an octave higher; then the pattern again
    [InlineData("1, 1'! . 2", "0:0.5:48:90 0.5:0.5:72:110 1.5:0.5:64:90")]
    [InlineData("1 _ _ 2", "0:1.5:60:90 1.5:0.5:64:90")]
    [InlineData("* . . _", "0:0.5:60:90 0:0.5:64:90 0:0.5:67:90")]                          // a hold after a rest holds nothing
    [InlineData("_ 1 . .", "0.5:0.5:60:90")]
    public void The_steps_say_which_notes_sound(string pattern, string notes) => Assert.Equal(notes, Of(pattern));

    [Theory]
    [InlineData("")]
    [InlineData(". _")]
    [InlineData("0 1")]
    [InlineData("1 x")]
    [InlineData(".' 1")]
    [InlineData("99999999999999999999")]
    public void What_is_no_pattern_makes_nothing(string pattern) => Assert.Null(RollTools.ArpeggiateChords(CMajor, pattern, 0.5));

    [Fact]
    public void Each_chord_begins_the_pattern_again()
    {
        ToolNote[] two = [.. CMajor, new(2, 1, 65, 80), new(2, 1, 69, 80)];
        Assert.Equal("0:0.5:60:90 0.5:0.5:64:90 1:0.5:67:90 1.5:0.5:60:90 2:0.5:65:80 2.5:0.5:69:80", Of("up", notes: two));
        Assert.EndsWith("2:0.5:69:80 2.5:0.5:65:80", Of("2 1 3", notes: two), StringComparison.Ordinal);
    }

    [Fact]
    public void One_chord_with_a_mode_is_as_before() =>
        Assert.Equal(RollTools.Arpeggiate(CMajor, "random", 0.25, 80, 2, 7), RollTools.ArpeggiateChords(CMajor, "random", 0.25, 80, 2, 7));

    [Fact]
    public void Every_pattern_of_the_list_plays() =>
        Assert.All(RollTools.ArpPresets, p => Assert.NotEmpty(RollTools.ArpeggiateChords(CMajor, p.Steps, 0.25)!));
}
