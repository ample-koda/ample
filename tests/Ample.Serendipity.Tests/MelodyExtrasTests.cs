namespace Ample.Serendipity.Tests;

/// <summary>I3: the list rows, the velocity of a lane position and the playback speeds of the melody editor.</summary>
public sealed class MelodyExtrasTests
{
    [Fact]
    public void The_list_has_one_row_per_note_in_time_order_with_the_velocity_that_sounds()
    {
        Melody melody = MelodyText.ParseMelody("E4:1 C4:1:40 D4:2");
        IReadOnlyList<MelodyEditorWindow.NoteRow> rows = MelodyEditorWindow.NoteRows(melody);
        Assert.Equal(3, rows.Count);
        Assert.Equal(["e4", "c4", "d4"], rows.Select(r => r.Name));
        Assert.Equal(["1", "2", "3"], rows.Select(r => r.Beat));
        Assert.Equal(MelodyText.DefaultVelocity.ToString(System.Globalization.CultureInfo.InvariantCulture), rows[0].Velocity);
        Assert.Equal("40", rows[1].Velocity);
    }

    [Theory]
    [InlineData(0, 64, 127)]
    [InlineData(64, 64, 1)]
    [InlineData(32, 64, 64)]
    [InlineData(-50, 64, 127)]
    [InlineData(500, 64, 1)]
    public void A_height_in_the_lane_gives_a_velocity_inside_1_to_127(double y, double height, int expected) =>
        Assert.Equal(expected, MelodyEditorWindow.VelocityAt(y, height));

    [Fact]
    public void The_speeds_include_the_normal_one_and_stay_positive()
    {
        Assert.Contains(1.0, MelodyEditorWindow.Speeds);
        Assert.All(MelodyEditorWindow.Speeds, s => Assert.True(s > 0));
    }
}
