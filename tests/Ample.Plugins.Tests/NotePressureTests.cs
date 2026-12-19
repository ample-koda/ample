using System.Text;
using Ample.Audio.Engine;

namespace Ample.Plugins.Tests;

/// <summary>The note pressures a plugin instrument gets as events (<see cref="NoteEvents.Pressures(byte[], IReadOnlySet{int}, int, int, int, double, int)"/>).</summary>
public sealed class NotePressureTests
{
    private static List<(int At, int Note, int Pressure)> Run(string notes, int[] active, int firstBar = 1, int barCount = 4, int length = 400_000)
        => NoteEvents.Pressures(Encoding.UTF8.GetBytes(notes), new HashSet<int>(active), firstBar, barCount, 44100, 4.0, length);

    // Pins: pressure is read from the notes input at the frame of the note start (no such function existed on main).
    [Fact]
    public void A_pressure_is_given_at_the_frame_of_its_note_with_the_pitch()
    {
        var found = Run("{\"notes\":[{\"bar\":2,\"beat\":1,\"pitch\":60,\"pressure\":40}]}", [1, 2, 3]);

        Assert.Equal([(44100 + 11025, 60, 40)], found);
    }

    [Fact]
    public void A_pressure_above_a_hundred_is_cut_and_zero_or_missing_gives_nothing()
    {
        var found = Run("{\"notes\":[{\"bar\":1,\"pitch\":60,\"pressure\":250},{\"bar\":1,\"pitch\":61,\"pressure\":0},{\"bar\":1,\"pitch\":62}]}", [1]);

        Assert.Equal([(0, 60, 100)], found);
    }

    [Fact]
    public void A_tied_piece_a_silent_bar_and_a_note_outside_the_block_have_no_pressure()
    {
        string notes = "{\"notes\":[{\"bar\":1,\"pitch\":60,\"pressure\":50,\"tie\":true},{\"bar\":2,\"pitch\":61,\"pressure\":50},"
            + "{\"bar\":9,\"pitch\":62,\"pressure\":50},{\"bar\":3,\"beat\":3.9,\"pitch\":63,\"pressure\":50}]}";

        Assert.Empty(Run(notes, [1, 3], barCount: 4, length: 2 * 44100 + 100));
    }
}
