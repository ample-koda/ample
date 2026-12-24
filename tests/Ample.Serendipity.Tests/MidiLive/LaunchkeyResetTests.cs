using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>A Launchkey that a crash left in DAW mode, with the integration off: two messages, once, and only to its own port.</summary>
public sealed class LaunchkeyResetTests
{
    private const string Daw = "MIDIIN2 (Launchkey Mini MK4 37)";

    [Fact]
    public void It_sends_drum_mode_and_daw_mode_off_once()
    {
        Ports ports = new() { List = [new("Launchkey Mini MK4 37", MidiPortRole.Keyboard, true, null), new(Daw, MidiPortRole.Control, true, null)] };
        LaunchkeyReset reset = new(ports);
        Assert.True(reset.Look());
        Assert.Equal([(Daw, "B65400"), (Daw, "9F0C00")], ports.Sent);   // Programmer's guide v2.0, page 12 and 8
        Assert.True(reset.Done);
        Assert.False(reset.Look());
        Assert.Equal(2, ports.Sent.Count);
    }

    [Fact]
    public void It_waits_for_the_port_and_writes_to_no_other()
    {
        Ports ports = new() { List = [new("MIDIIN2 (Other keyboard)", MidiPortRole.Control, true, null), new("Launchkey Mini MK4 37", MidiPortRole.Keyboard, true, null)] };
        LaunchkeyReset reset = new(ports);
        Assert.False(reset.Look());
        foreach (MidiPortInfo port in new MidiPortInfo[] { new(Daw, MidiPortRole.Off, true, null), new(Daw, MidiPortRole.Control, false, null), new(Daw, MidiPortRole.Control, true, "in use") })
        {
            ports.List = [port];
            Assert.False(reset.Look());
        }

        Assert.Empty(ports.Sent);
        ports.List = [new(Daw, MidiPortRole.Control, true, null)];
        Assert.True(reset.Look());
    }

    [Fact]
    public void A_port_that_refuses_is_tried_again()
    {
        Ports ports = new() { List = [new(Daw, MidiPortRole.Control, true, null)], Refuses = true };
        LaunchkeyReset reset = new(ports);
        Assert.False(reset.Look());
        ports.Refuses = false;
        Assert.True(reset.Look());
    }

    [Theory]
    [InlineData("Launchkey Mini MK4 37", false, false, true)]
    [InlineData("Launchkey Mini MK4 37", true, false, false)]
    [InlineData("Launchkey Mini MK4 37", false, true, false)]
    [InlineData("Other keyboard", false, false, false)]
    public void The_window_says_it_only_when_nothing_can_be_sent(string input, bool midiOn, bool integration, bool said) =>
        Assert.Equal(said, LaunchkeyReset.Hint([input], midiOn, integration) is not null);

    private sealed class Ports : IMidiPorts
    {
        public event Action<LiveMidiMessage>? Received
        {
            add { }
            remove { }
        }

        public event Action<string, byte[]>? SysExReceived
        {
            add { }
            remove { }
        }

        public event Action? Changed
        {
            add { }
            remove { }
        }

        public IReadOnlyList<MidiPortInfo> List { get; set; } = [];

        public List<(string Port, string Message)> Sent { get; } = [];

        public bool Refuses { get; set; }

        IReadOnlyList<MidiPortInfo> IMidiPorts.Ports => List;

        public bool Send(string port, ReadOnlySpan<byte> message)
        {
            if (Refuses) return false;
            Sent.Add((port, Convert.ToHexString(message)));
            return true;
        }
    }
}
