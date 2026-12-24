using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests;

/// <summary>Shift with the arrows of a Launchkey goes through the instruments of the song, and through nothing else.</summary>
public sealed class LaunchkeyNextInstrumentTests
{
    [Theory]
    [InlineData(48, 1, 49)]
    [InlineData(127, 1, 0)]
    [InlineData(0, -1, 127)]
    public void The_own_sound_goes_through_the_General_MIDI_sounds(int now, int step, int expected) => Assert.Equal(expected, LaunchkeySounds.NextProgram(now, step));

    [Theory]
    [InlineData("lead", 1, "keys")]
    [InlineData("beat", 1, "lead")]
    [InlineData("lead", -1, "beat")]
    [InlineData(null, 1, "lead")]
    [InlineData("mix", -1, "beat")]
    public void The_next_one_is_an_instrument_and_the_list_is_a_ring(string? now, int step, string expected) =>
        Assert.Equal(expected, LaunchkeySounds.NextOf(["lead", "keys", "beat"], now, step));
}
