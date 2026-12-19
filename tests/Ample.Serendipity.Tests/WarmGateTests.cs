namespace Ample.Serendipity.Tests;

/// <summary>The pass over the notes on open is not asked twice for the same song and text (it overwrote the status of "Reset window layout").</summary>
public sealed class WarmGateTests
{
    [Fact]
    public void The_same_song_and_text_is_refused_the_second_time_and_a_change_or_another_song_starts_again()
    {
        WarmGate gate = new();
        object a = new();
        object b = new();
        Assert.True(gate.Ask(a, "x"));
        Assert.False(gate.Ask(a, "x"));
        Assert.True(gate.Ask(a, "y"));
        Assert.True(gate.Ask(b, "y"));
        Assert.True(gate.Ask(a, "y"));   // back to the first song after another: it is made again
    }
}
