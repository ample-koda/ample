namespace Ample.Serendipity.Tests;

/// <summary>
/// K2: the MIDI hub reads the messages the web reads (notes, a note on of velocity 0, the pedal, the wheel for LiveBends, controllers),
/// filters a channel and holds notes under the pedal.
/// </summary>
public sealed class MidiHubTests
{
    private static int Raw(int status, int a, int b) => status | (a << 8) | (b << 16);

    [Fact]
    public void The_messages_are_read_as_the_web_reads_them()
    {
        Assert.Equal(new MidiInEvent(MidiInKind.NoteOn, 60, 100, 1), MidiHub.Decode(Raw(0x90, 60, 100), 0));
        Assert.Equal(new MidiInEvent(MidiInKind.NoteOff, 60, 0, 1), MidiHub.Decode(Raw(0x90, 60, 0), 0));   // a note on with velocity 0 is an off
        Assert.Equal(new MidiInEvent(MidiInKind.NoteOff, 61, 0, 3), MidiHub.Decode(Raw(0x82, 61, 40), 0));
        Assert.Equal(new MidiInEvent(MidiInKind.Sustain, 64, 127, 1), MidiHub.Decode(Raw(0xB0, 64, 100), 0));
        Assert.Equal(new MidiInEvent(MidiInKind.Sustain, 64, 0, 1), MidiHub.Decode(Raw(0xB0, 64, 10), 0));
        Assert.Equal(new MidiInEvent(MidiInKind.Control, 7, 90, 16), MidiHub.Decode(Raw(0xBF, 7, 90), 0));
        Assert.Equal(new MidiInEvent(MidiInKind.Bend, 0, 8192, 1), MidiHub.Decode(Raw(0xE0, 0, 64), 0));   // the middle of the wheel
        Assert.Equal(16383, MidiHub.Decode(Raw(0xE1, 127, 127), 0)!.Value.Value);
        Assert.Null(MidiHub.Decode(Raw(0xF8, 0, 0), 0));   // a clock tick
        Assert.Null(MidiHub.Decode(Raw(0xC0, 5, 0), 0));   // a program change is not used
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void A_channel_can_be_chosen(int channel, bool heard) => Assert.Equal(heard, MidiHub.Decode(Raw(0x91, 60, 100), channel) is not null);

    [Fact]
    public void The_wheel_goes_through_the_one_bend_path_of_the_Studio() =>
        Assert.Equal(2, Ample.Serendipity.Playback.LiveBends.FromWheel(MidiHub.Decode(Raw(0xE0, 127, 127), 0)!.Value.Value), 3);

    [Fact]
    public void The_pedal_holds_the_offs_until_it_goes_up()
    {
        using MidiHub hub = new();
        List<MidiInEvent> heard = [];
        hub.Received += heard.Add;
        hub.Deliver(new MidiInEvent(MidiInKind.NoteOn, 60, 100, 1));
        hub.Deliver(new MidiInEvent(MidiInKind.Sustain, 64, 127, 1));
        hub.Deliver(new MidiInEvent(MidiInKind.NoteOff, 60, 0, 1));
        Assert.DoesNotContain(heard, e => e.Kind == MidiInKind.NoteOff);   // still sounds
        hub.Deliver(new MidiInEvent(MidiInKind.NoteOn, 60, 90, 1));       // struck again under the pedal: no off for it later
        hub.Deliver(new MidiInEvent(MidiInKind.NoteOn, 62, 90, 1));
        hub.Deliver(new MidiInEvent(MidiInKind.NoteOff, 62, 0, 1));
        hub.Deliver(new MidiInEvent(MidiInKind.Sustain, 64, 0, 1));
        Assert.Equal([62], heard.Where(e => e.Kind == MidiInKind.NoteOff).Select(e => e.Number));
        hub.Deliver(new MidiInEvent(MidiInKind.NoteOff, 60, 0, 1));
        Assert.Equal([62, 60], heard.Where(e => e.Kind == MidiInKind.NoteOff).Select(e => e.Number));
    }

    [Fact]
    public void Stopping_lets_go_of_the_held_notes()
    {
        using MidiHub hub = new();
        List<MidiInEvent> heard = [];
        hub.Received += heard.Add;
        hub.Deliver(new MidiInEvent(MidiInKind.Sustain, 64, 127, 1));
        hub.Deliver(new MidiInEvent(MidiInKind.NoteOff, 67, 0, 2));
        hub.Stop();
        Assert.Contains(new MidiInEvent(MidiInKind.NoteOff, 67, 0, 2), heard);
    }

    [Fact]
    public void The_channel_from_a_file_is_held_to_its_range()
    {
        MidiSettings settings = new() { Channel = 99 };
        settings.Normalize();
        Assert.Equal(16, settings.Channel);
    }
}
