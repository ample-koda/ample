using Ample.Serendipity.MidiLive;
#if EXPERIMENTAL
using Ample.Serendipity.Performance;
#endif
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>LK2: every port is opened once (B4), a role and an error per port (B5), plugging in and out, and what is sent. A fake machine, no device.</summary>
public sealed class MidiPortsTests
{
    private const string Keys = "Launchkey Mini MK4 37", Buttons = "MIDIIN2 (Launchkey Mini MK4 37)", ButtonsOut = "MIDIOUT2 (Launchkey Mini MK4 37)";

    private static MidiPorts Ports(Backend machine, Func<string, MidiPortRole?>? chosen = null) => new(machine, chosen, watched: false, now: () => 7);

    private static Backend Launchkey()
    {
        Backend machine = new();
        machine.In.AddRange([Keys, Buttons]);
        machine.Out.AddRange([Keys, ButtonsOut]);
        return machine;
    }

    // a driver that never comes back holds up its own device only: the clock of another port goes on, and closing ends
    [Fact]
    public async Task An_output_that_never_returns_holds_up_no_other_output_and_not_the_end()
    {
        using ManualResetEventSlim never = new(), inside = new();
        Hanging machine = new(never, inside);
        MidiPorts ports = new(machine, watched: false, aside: true);
        using IDisposable open = ports.Follow();
        Assert.True(ports.Send("Display", [0xF0, 1, 0xF7]));
        Assert.True(inside.Wait(TimeSpan.FromSeconds(30)));   // the driver has it and does not come back
        for (int i = 0; i < 48; i++) Assert.True(ports.Send("Drums", [0xF8]));
        Assert.True(SpinWait.SpinUntil(() => machine.Clocks == 48, TimeSpan.FromSeconds(30)));
        Assert.True(ports.StuckMs("Display") >= 0);
        Assert.Equal(0, machine.ClocksWhileFree);   // all of them went out while the other port hung
        await Task.Run(ports.Dispose).WaitAsync(TimeSpan.FromSeconds(30));
        never.Set();
    }

    [Fact]
    public void Only_the_newest_message_of_a_slot_waits_and_the_order_of_the_others_stays()
    {
        using ManualResetEventSlim gate = new(), inside = new();
        Hanging machine = new(gate, inside);
        using MidiPorts ports = new(machine, watched: false, aside: true);
        using IDisposable open = ports.Follow();
        ports.Send("Display", [0xF0, 1, 0xF7]);
        Assert.True(inside.Wait(TimeSpan.FromSeconds(30)));
        Assert.True(ports.SendLatest("Display", 1, [0xF0, 2, 0xF7]));
        Assert.True(ports.Send("Display", [0xF0, 3, 0xF7]));
        Assert.True(ports.SendLatest("Display", 1, [0xF0, 4, 0xF7]));
        Assert.True(ports.IsWaiting("Display", 1));
        gate.Set();
        Assert.True(SpinWait.SpinUntil(() => machine.Long.Count == 3, TimeSpan.FromSeconds(30)));
        Assert.Equal([1, 4, 3], machine.Long.Select(m => (int)m[1]));
        Assert.True(SpinWait.SpinUntil(() => !ports.IsWaiting("Display", 1), TimeSpan.FromSeconds(30)));
    }

    private sealed class Hanging(ManualResetEventSlim release, ManualResetEventSlim inside) : IMidiBackend
    {
        private int clocks;
        private int free;

        public int Clocks => Volatile.Read(ref clocks);

        public int ClocksWhileFree => Volatile.Read(ref free);

        public System.Collections.Concurrent.ConcurrentQueue<byte[]> Long { get; } = [];

        public IReadOnlyList<string> Inputs() => [];

        public IReadOnlyList<string> Outputs() => ["Display", "Drums"];

        public IDisposable OpenInput(int index, Action<int> message, Action<byte[]> sysEx) => throw new MidiPortException("No input.");

        public IMidiOutput OpenOutput(int index) => new Line(this);

        private sealed class Line(Hanging of) : IMidiOutput
        {
            public void Send(int raw)
            {
                if (of.Released) Interlocked.Increment(ref of.free);
                Interlocked.Increment(ref of.clocks);
            }

            public void Send(byte[] message)
            {
                of.Hold();
                of.Long.Enqueue(message);
            }

            public void Dispose()
            {
            }
        }

        private bool Released => release.IsSet;

        private void Hold()
        {
            inside.Set();
            release.Wait();
        }
    }

#if EXPERIMENTAL
    [Fact]
    public void MIDI_in_and_Perform_share_one_open_input()
    {
        Backend machine = new();
        machine.In.Add("Pads");
        using MidiPorts ports = Ports(machine);
        InputRouter router = new(roleOf: ports.RoleOf);
        ports.Received += m => router.Hear(m);
        Sound piano = new();
        router.SetSounds(piano, null, null, null);
        using IDisposable midiIn = ports.Open();
        List<MidiMessage> perform = [];
        ControllerDevice controller = ControllerDevice.Listen(ports, router, m => m.Number == 36, perform.Add);
        Assert.Single(machine.Opened);   // B4: the second opening of the same input failed on Windows
        machine.Live("Pads").Send(0x90, 36, 100);
        machine.Live("Pads").Send(0x90, 60, 100);
        Assert.Equal([new MidiMessage(MidiKind.Note, 0, 36, 100) { Device = "Pads" }], perform);   // the pad starts a clip and plays no note
        Assert.Equal(["on 1 60 100"], piano.Heard);
        controller.Dispose();
        Assert.True(machine.IsLive("Pads"));   // MIDI in still listens
        machine.Live("Pads").Send(0x90, 36, 90);
        Assert.Contains("on 1 36 90", piano.Heard);
        midiIn.Dispose();
        Assert.False(machine.IsLive("Pads"));
        Assert.Equal(1, machine.MostOpenPerInput);
    }

    [Fact]
    public void Perform_listens_to_every_device_that_is_on_and_gives_them_back()
    {
        Backend machine = new();
        machine.In.AddRange(["Pads", "Piano"]);
        machine.In.Add("Old");
        using MidiPorts ports = Ports(machine, name => name == "Old" ? MidiPortRole.Off : null);
        InputRouter router = new();
        ControllerDevice controller = ControllerDevice.Listen(ports, router, _ => true, _ => { });
        Assert.Equal(["Pads", "Piano"], machine.Opened.Select(i => i.Name));
        controller.Dispose();
        Assert.False(machine.IsLive("Pads"));
        Assert.False(machine.IsLive("Piano"));
    }

    [Fact]
    public void A_device_that_is_busy_does_not_keep_Perform_from_the_others()
    {
        Backend machine = new();
        machine.In.AddRange(["Pads", "Piano"]);
        machine.Busy.Add("Pads");
        using MidiPorts ports = Ports(machine);
        using ControllerDevice controller = ControllerDevice.Listen(ports, new InputRouter(), _ => true, _ => { });
        Assert.True(ports.IsOpen("Piano"));
        Assert.Equal("In use by another program.", ports.Ports.Single(p => p.Name == "Pads").Error);
    }
#endif

    [Fact]
    public void The_second_port_of_a_Launchkey_is_never_a_keyboard()
    {
        using MidiPorts ports = Ports(Launchkey(), _ => MidiPortRole.Keyboard);   // even when it is chosen
        using IDisposable open = ports.Open();
        Assert.Equal(MidiPortRole.Keyboard, ports.RoleOf(Keys));
        Assert.Equal(MidiPortRole.Control, ports.RoleOf(Buttons));
        Assert.True(ports.IsOpen(Buttons));
    }

    [Fact]
    public void A_port_that_is_off_is_not_opened_and_a_new_choice_is_used_at_once()
    {
        Backend machine = Launchkey();
        MidiPortRole? buttons = MidiPortRole.Off;
        using MidiPorts ports = Ports(machine, name => name == Buttons ? buttons : null);
        List<string> closed = [];
        ports.Closed += closed.Add;
        using IDisposable open = ports.Open();
        Assert.False(ports.IsOpen(Buttons));
        buttons = null;
        ports.Refresh();
        Assert.True(ports.IsOpen(Buttons));
        buttons = MidiPortRole.Off;
        ports.Refresh();
        Assert.False(ports.IsOpen(Buttons));
        Assert.Equal([Buttons], closed);
    }

    [Fact]
    public void A_profile_tells_the_role_of_its_ports()
    {
        Backend machine = new();
        machine.In.AddRange(["Box A", "Box B"]);
        using MidiPorts ports = Ports(machine);
        ports.SetProfiles([new Device(_ => false, port => port == "Box B" ? MidiPortRole.Control : null)]);
        using IDisposable open = ports.Open();
        Assert.Equal([MidiPortRole.Keyboard, MidiPortRole.Control], ports.Ports.Select(p => p.Role));
    }

    [Fact]
    public void A_busy_port_says_so_while_the_others_play_and_is_tried_again()
    {
        Backend machine = new();
        machine.In.AddRange(["Free", "Taken"]);
        machine.Busy.Add("Taken");
        using MidiPorts ports = Ports(machine);
        int changes = 0;
        ports.Changed += () => changes++;
        using IDisposable open = ports.Open();
        Assert.Equal([null, "In use by another program."], ports.Ports.Select(p => p.Error));
        Assert.True(ports.IsOpen("Free"));
        ports.Refresh();
        Assert.Equal(1, changes);   // the same list again is no change
        machine.Busy.Clear();
        ports.Refresh();
        Assert.Null(ports.Ports[1].Error);
        Assert.True(ports.IsOpen("Taken"));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Pulling_a_device_out_lets_go_of_its_notes_and_it_plays_again_when_it_is_back()
    {
        Backend machine = new();
        machine.In.AddRange(["Left", "Right"]);
        using MidiPorts ports = Ports(machine);
        InputRouter router = new();
        Sound piano = new();
        router.SetSounds(piano, null, null, null);
        ports.Received += m => router.Hear(m);
        ports.Closed += router.PortGone;
        using IDisposable open = ports.Open();
        machine.Live("Left").Send(0x90, 60, 100);
        machine.Live("Left").Send(0xB0, 64, 127);
        machine.Live("Right").Send(0x90, 72, 100);
        Backend.Input left = machine.Live("Left"), right = machine.Live("Right");
        machine.In.Remove("Left");
        ports.Refresh();
        Assert.True(left.Gone);
        Assert.False(right.Gone);   // the other one plays on
        Assert.Equal(["on 1 60 100", "on 1 72 100", "off 1 60"], piano.Heard);
        Assert.Equal(1, router.Sounding);
        left.Send(0x90, 61, 100);   // a late message of the port that is closed
        Assert.Equal(1, router.Sounding);
        machine.In.Insert(0, "Left");
        ports.Refresh();
        machine.Live("Left").Send(0x90, 62, 100);
        machine.Live("Left").Send(0x80, 62);
        Assert.Equal(["on 1 62 100", "off 1 62"], piano.Heard[^2..]);   // the pedal of before is up
    }

    [Fact]
    public void Two_devices_with_one_name_are_told_apart_and_both_are_opened_again_when_one_goes()
    {
        Backend machine = new();
        machine.In.AddRange(["Keys", "Keys", "Other"]);
        using MidiPorts ports = Ports(machine);
        using IDisposable open = ports.Open();
        List<string> from = [];
        ports.Received += m => from.Add(m.Port);
        Assert.Equal(["Keys", "Keys (2)", "Other"], ports.InputNames);
        machine.Opened[1].Send(0xFA);
        Assert.Equal(["Keys (2)"], from);
        machine.In.RemoveAt(0);
        ports.Refresh();
        Assert.True(machine.Opened[0].Gone);
        Assert.True(machine.Opened[1].Gone);   // which of the two went cannot be seen
        Assert.False(machine.Opened[2].Gone);
        Assert.Equal(["Keys", "Other"], ports.InputNames);
        Assert.True(ports.IsOpen("Keys"));
    }

    [Fact]
    public void Messages_carry_the_port_and_the_time_and_the_port_shows_activity()
    {
        Backend machine = Launchkey();
        using MidiPorts ports = Ports(machine);
        using IDisposable open = ports.Open();
        List<LiveMidiMessage> heard = [];
        ports.Received += heard.Add;
        Assert.Equal(0, ports.LastActivity(Keys));
        machine.Live(Keys).Send(0x99, 36, 80);
        machine.Live(Keys).Send(0xFE);   // active sensing
        Assert.Equal([new LiveMidiMessage(Keys, LiveMidiKind.NoteOn, 10, 36, 80, 7)], heard);
        Assert.Equal(7, ports.LastActivity(Keys));
        Assert.Equal(0, ports.LastActivity(Buttons));
    }

    [Fact]
    public void A_system_exclusive_message_comes_whole_and_a_broken_one_is_left_out()
    {
        Backend machine = Launchkey();
        using MidiPorts ports = Ports(machine);
        using IDisposable open = ports.Open();
        List<string> heard = [];
        ports.SysExReceived += (port, bytes) => heard.Add(port + " " + Hex(bytes));
        Backend.Input keys = machine.Live(Keys);
        keys.SysEx(0xF0, 0x7E, 0x00);
        keys.SysEx(0x06, 0x02, 0xF7);
        keys.SysEx(0x01, 0xF7);   // an end without a beginning
        keys.SysEx(0xF0, 0x01);
        keys.SysEx(0xF0, 0x02, 0xF7);   // the first one never ended
        Assert.Equal([Keys + " F0 7E 00 06 02 F7", Keys + " F0 02 F7"], heard);
    }

    // the guide of the Launchkey prints its answer to a picture without an F7h (p20), and Windows can give such a message as incomplete
    [Fact]
    public void The_answer_of_a_display_counts_with_and_without_its_end()
    {
        Backend machine = Launchkey();
        using MidiPorts ports = Ports(machine);
        using IDisposable open = ports.Open();
        List<byte[]> heard = [];
        ports.SysExReceived += (_, bytes) => heard.Add(bytes);
        byte[] bare = [0xF0, 0x00, 0x20, 0x29, 0x02, 0x13, 0x09, 0x7F];
        machine.Live(Keys).SysEx(bare);
        machine.Live(Keys).SysEx(WindowsMidiInput.Ended(bare));
        Assert.Equal(2, heard.Count);
        Assert.All(heard, m => Assert.True(LaunchkeyProtocol.IsBitmapAnswer(m)));
        Assert.Equal([0xF0, 0x01, 0xF7], WindowsMidiInput.Ended([0xF0, 0x01, 0xF7]));   // once
    }

    [Fact]
    public void A_system_exclusive_message_without_an_end_does_not_fill_the_memory()
    {
        Backend machine = Launchkey();
        using MidiPorts ports = Ports(machine);
        using IDisposable open = ports.Open();
        int heard = 0;
        ports.SysExReceived += (_, _) => heard++;
        Backend.Input keys = machine.Live(Keys);
        keys.SysEx([0xF0, .. new byte[MidiPorts.LongestSysEx]]);
        keys.SysEx(0xF7);
        Assert.Equal(0, heard);
        keys.SysEx(0xF0, 0x01, 0xF7);
        Assert.Equal(1, heard);
    }

    [Fact]
    public void A_message_goes_to_the_output_of_the_same_port_which_is_opened_when_it_is_first_used()
    {
        Backend machine = Launchkey();
        using MidiPorts ports = Ports(machine);
        using IDisposable open = ports.Open();
        Assert.Empty(machine.OutputsOpened);
        Assert.True(ports.Send(Buttons, [0x9F, 0x0C, 0x7F]));
        Assert.True(ports.Send(Buttons, [0xF0, 0x00, 0x20, 0x29, 0xF7]));
        Assert.True(ports.Send(Keys, [0xF8]));
        Assert.Equal([ButtonsOut + ": 9F 0C 7F", ButtonsOut + ": F0 00 20 29 F7", Keys + ": F8 00 00"], machine.Sent);
        Assert.Equal([ButtonsOut, Keys], machine.OutputsOpened);   // each one once
        Assert.False(ports.Send("Nobody", [0xF8]));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x40, 0x10, 0x10 })]
    [InlineData(new byte[] { 0x90, 0x10 })]
    [InlineData(new byte[] { 0x90, 0x10, 0x90 })]
    [InlineData(new byte[] { 0xC0, 0x10, 0x10 })]
    [InlineData(new byte[] { 0xF8, 0x00 })]
    [InlineData(new byte[] { 0xF0, 0x01, 0x02 })]
    [InlineData(new byte[] { 0xF0, 0x01, 0xF7, 0x90, 0x10, 0x10, 0xF7 })]
    public void What_is_not_one_whole_message_is_not_sent(byte[] message)
    {
        Backend machine = Launchkey();
        using MidiPorts ports = Ports(machine);
        ports.Refresh();
        Assert.False(ports.Send(Keys, message));
        Assert.Empty(machine.Sent);
    }

    [Fact]
    public void An_output_that_goes_away_or_is_taken_is_refused_until_the_next_look_and_never_throws()
    {
        Backend machine = new();
        machine.Out.Add("Synth");
        using MidiPorts ports = Ports(machine);
        ports.Refresh();
        Assert.True(ports.Send("Synth", [0xFA]));
        machine.Out.Clear();
        Assert.False(ports.Send("Synth", [0xFC]));
        machine.Out.Add("Synth");
        Assert.False(ports.Send("Synth", [0xFC]));   // not tried for every message
        ports.Refresh();
        Assert.True(ports.Send("Synth", [0xFC]));
        Assert.Equal(["Synth: FA 00 00", "Synth: closed", "Synth: FC 00 00"], machine.Sent);
    }

    [Fact]
    public void An_output_without_an_input_is_a_port_too()
    {
        Backend machine = Launchkey();
        machine.Out.Add("Synth");
        using MidiPorts ports = Ports(machine);
        ports.Refresh();
        Assert.Equal([Keys, Buttons, "Synth"], ports.Ports.Select(p => p.Name));
        Assert.Equal(new MidiPortInfo("Synth", MidiPortRole.Off, true, null), ports.Ports[2]);
        Assert.Equal([Keys, Buttons], ports.InputNames);
    }

    [Fact]
    public void Disposing_closes_everything()
    {
        Backend machine = Launchkey();
        MidiPorts ports = Ports(machine);
        ports.Open();
        ports.Send(Keys, [0xF8]);
        ports.Dispose();
        Assert.All(machine.Opened, i => Assert.True(i.Gone));
        Assert.Contains(Keys + ": closed", machine.Sent);
        Assert.False(ports.Send(Keys, [0xF8]));
    }

    [Theory]
    [InlineData("Launchkey Mini MK4 37", "Launchkey Mini MK4 37")]
    [InlineData("MIDIIN2 (Launchkey Mini MK4 37)", "MIDIOUT2 (Launchkey Mini MK4 37)")]
    [InlineData("MIDIIN2 (Launchkey Mini MK4 37-", "MIDIOUT2 (Launchkey Mini MK4 37")]   // "...37-DAW)", both cut at 31 characters
    [InlineData("MIDIIN3 (Launchkey Mini MK4 37)", null)]
    [InlineData("Piano", null)]
    public void An_input_finds_its_output_also_when_Windows_cut_the_name(string input, string? output) =>
        Assert.Equal(output, MidiPortNames.OutputOf(input, ["Launchkey Mini MK4 37", output is null || output[0] == 'L' ? "MIDIOUT2 (Launchkey Mini MK4 37)" : output]));

    [Theory]
    [InlineData("MIDIIN2 (Launchkey Mini MK4 37)", true)]
    [InlineData("MIDIIN2 (2- Launchkey Mini MK4 3", true)]
    [InlineData("Launchkey Mini MK4 37", false)]
    [InlineData("MIDIIN2 (Keystation 88)", false)]
    public void Only_the_second_port_of_a_Launchkey_is_for_its_buttons(string name, bool control) => Assert.Equal(control, MidiPortNames.IsControlPort(name));

    [Theory]
    [InlineData(4, "In use by another program.")]
    [InlineData(7, "In use by another program.")]
    [InlineData(2, "The device is gone.")]
    [InlineData(1, "Windows could not open it (code 1).")]
    public void A_refusal_of_Windows_is_a_line_for_the_person(int code, string line) => Assert.Equal(line, WindowsMidiBackend.Why(code));

    [Fact]
    public void A_controller_is_heard_through_its_binding_set()
    {
        ControlSet set = ControlSet.OfKeys(["1:21", "16:117", "17:1", "1:200", "x"]);
        Assert.True(set.Has(Of("p", 0xB0, 21, 5)));
        Assert.True(set.Has(Of("p", 0xBF, 117, 127)));
        Assert.False(set.Has(Of("p", 0xB1, 21, 5)));
        Assert.False(set.Has(Of("p", 0x90, 21, 5)));   // the key with the same number is a note
        Assert.True(new ControlSet([(true, 10, 36)]).Has(Of("p", 0x89, 36)));
    }
}
