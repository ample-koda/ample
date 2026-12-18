using System.Text;

namespace Ample.Serendipity.Tests;

/// <summary>The roll's own Play reads the whole clip as the instrument reads notes: bar and beat in the bar, length in beats.</summary>
public sealed class RollClipNotesTests
{
    [Fact]
    public void The_notes_of_the_roll_become_bars_and_beats()
    {
        ToolNote[] notes = [new(4.5, 0.5, 64, 90), new(0, 1, 60, 100), new(7, 2, 200, 0)];
        string json = Encoding.UTF8.GetString(RollClipNotes.Json(notes, 4));
        Assert.Equal(
            "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":60,\"velocity\":100},"
            + "{\"bar\":2,\"beat\":0.5,\"beats\":0.5,\"pitch\":64,\"velocity\":90},"
            + "{\"bar\":2,\"beat\":3,\"beats\":2,\"pitch\":127,\"velocity\":1}]}",
            json);
    }

    [Fact]
    public void A_bar_of_three_beats_counts_bars_of_three()
    {
        string json = Encoding.UTF8.GetString(RollClipNotes.Json([new(3, 1, 60, 100)], 3));
        Assert.Contains("\"bar\":2,\"beat\":0,", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_and_negative_notes_are_left_out()
    {
        Assert.Equal("{\"notes\":[]}", Encoding.UTF8.GetString(RollClipNotes.Json([new(0, 0, 60, 100), new(-1, 1, 60, 100)], 4)));
    }
}
