using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// The Launchkey on the ports of the Studio (M25, LK8): taking the device over and giving it back, unplugging, a crash, the drum pads and what happens when something
/// goes wrong. Fake ports, a fake clock and a window's thread that runs when the test says so. What the pads and lights do is in the vectors (launchkey-surface).
/// </summary>
public sealed class LaunchkeyProfileTests
{
    private const string Keys = "Launchkey Mini MK4 37", Daw = "MIDIIN2 (Launchkey Mini MK4 37)";

    // Programmer's guide v2.0, page 8 and 12
    private const string DawOff = "9f0c00", DawOn = "9f0c7f", DrumsHere = "b65401", DrumsBack = "b65400";

    [Fact]
    public void The_daw_port_is_control_and_the_other_a_keyboard()
    {
        using Desk d = new();
        Assert.Equal(MidiPortRole.Keyboard, d.Profile.RoleOf(Keys));
        Assert.Equal(MidiPortRole.Control, d.Profile.RoleOf(Daw));
        Assert.Null(d.Profile.RoleOf("Other keyboard"));
    }

    [Fact]
    public void Connecting_puts_daw_mode_off_and_on_and_disposing_puts_it_off()
    {
        Desk d = new();
        d.Plug();
        Assert.Equal([DawOff, DawOn, DrumsHere], d.Ports.Sent.Take(3));   // off first: a crash may have left it on
        Assert.All(d.Ports.To, to => Assert.Equal(Daw, to));
        Assert.Equal("No answer yet", d.Profile.Status);
        d.Hear(LiveMidiKind.Control, 7, 29, 2);   // the answer to the question for the pad mode
        d.Profile.Poll();
        Assert.Equal("Connected", d.Profile.Status);
        d.Ports.Sent.Clear();
        d.Profile.Dispose();
        Assert.Equal([DrumsBack, DawOff], d.Ports.Sent.TakeLast(2));
        d.Ports.Sent.Clear();
        d.Ports.Raise();
        d.RunPosted();
        Assert.Empty(d.Ports.Sent);
        Assert.False(d.Hear(LiveMidiKind.NoteOn, 1, 96, 100));   // a plain keyboard
    }

    [Theory]
    [InlineData("Launchkey Mini MK4 37 MIDI", "MIDIIN2 (Launchkey Mini MK4 37 ")]   // the names on the owner's PC: Windows cuts them at 31 characters
    [InlineData(Keys, Daw)]
    public void The_two_ports_belong_together(string keys, string daw)
    {
        using Desk d = new();
        d.Plug(keys, daw);
        Assert.Contains(DawOn, d.Ports.Sent);
        d.Hear(LiveMidiKind.NoteOn, 10, 36, 90, daw);
        Assert.Equal(keys, Assert.Single(d.Played).Port);
    }

    [Fact]
    public void Without_a_set_the_pads_are_drums_until_the_person_or_Perform_says_otherwise()
    {
        const string drums = "b61d01";   // the mode of the pads, 1 is Drum
        using Desk d = new();
        d.Plug();
        Assert.Equal([DawOff, DawOn, DrumsHere, drums], d.Ports.Sent.Take(4));
        d.Hear(LiveMidiKind.Control, 7, 29, 1);
        d.RunPosted();
        d.Profile.Poll();
        Assert.Equal("Connected", d.Profile.Status);
        d.Ports.Sent.Clear();
        d.Hear(LiveMidiKind.Control, 7, 29, 2);   // the person chooses the mode for clips on the device
        d.RunPosted();
        Assert.DoesNotContain(drums, d.Ports.Sent);
        d.Studio.Clips = new([new("drums", [new("a", 0xFF0000, LaunchkeyClipState.Idle)])], []);
        d.Profile.Poll();
        Assert.Contains("b61d02", d.Ports.Sent);   // Perform opened with a set
        d.Studio.Clips = null;
        d.Profile.Poll();
        Assert.Contains(drums, d.Ports.Sent);
    }

    [Fact]
    public void A_pad_of_the_mode_for_clips_plays_its_drum_and_ends_it_after_Perform_opened()
    {
        using Desk d = new();
        d.Plug();
        Assert.True(d.Hear(LiveMidiKind.NoteOn, 1, 112, 100));   // the first pad below: note 36, as in Drum mode (page 12)
        Assert.True(d.Hear(LiveMidiKind.PolyPressure, 1, 112, 40));
        d.Studio.Clips = new([new("drums", [new("a", 0xFF0000, LaunchkeyClipState.Idle), new("b", 0xFF0000, LaunchkeyClipState.Idle)])], []);
        d.Profile.Poll();
        Assert.True(d.Hear(LiveMidiKind.NoteOff, 1, 112, 0));
        Assert.True(d.Hear(LiveMidiKind.NoteOn, 1, 112, 100));   // now it is a clip
        Assert.True(d.Hear(LiveMidiKind.NoteOff, 1, 112, 0));
        Assert.Equal(
            [
                new(Keys, LiveMidiKind.NoteOn, 10, 36, 100, 7),
                new(Keys, LiveMidiKind.PolyPressure, 10, 36, 40, 7),
                new(Keys, LiveMidiKind.NoteOff, 10, 36, 0, 7),
            ],
            d.Played);
        d.RunPosted();
        Assert.Equal(["launch drums b"], d.Studio.Log);
    }

    // a device that is in its new mode 150 ms after the message and drops the lights that come before it; one that takes a moment more after its answer, one that says
    // another mode than the Drum mode it is in (2 is the mode for clips, 13 is Arp Pattern), and one that loses every third light
    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(1, 100, false)]
    [InlineData(2, 0, false)]
    [InlineData(13, 0, false)]
    [InlineData(1, 0, true)]
    public void The_pads_show_their_drums_and_follow_Pad_Mapping_on_a_device_that_drops_lights(int says, int slow, bool loses)
    {
        using Desk d = new();
        int[] lamps = new int[128];
        int read = 0, mode = 2, next = 2, count = 0;
        long from = long.MaxValue, takes = 0;
        void Run(int milliseconds)
        {
            for (int i = 0; i < milliseconds / 50; i++)
            {
                for (; read < d.Ports.Sent.Count; read++)
                {
                    byte[] m = Convert.FromHexString(d.Ports.Sent[read]);
                    if (m is [0xB6, 0x1D, _]) (next, from) = (m[2], d.Clock + 150);
                    else if (m is [0xB7, 0x1D, _] && from == long.MaxValue) d.Hear(LiveMidiKind.Control, 7, 29, mode == 1 ? says : mode);
                    else if (m.Length == 3 && m[0] == 0x99 && mode == 1 && d.Clock >= takes && !(loses && ++count % 3 == 0)) lamps[m[1]] = m[2];
                }

                d.Clock += 50;
                if (d.Clock >= from)
                {
                    (mode, from, takes) = (next, long.MaxValue, d.Clock + slow);
                    d.Hear(LiveMidiKind.Control, 7, 29, mode == 1 ? says : mode);
                }

                d.RunPosted();
                if (d.Clock % 100 == 0) d.Profile.Poll();
            }
        }

        d.Plug();
        Run(loses ? 20_000 : 1000);
        Assert.Equal((7, 15, 39), (lamps[36], lamps[38], lamps[42]));   // kick red, snare yellow, hat blue, all dim (p15)
        d.Studio.Drums[36] = 42;   // Pad Mapping while it is connected: pad 1 is the hat now
        Run(loses ? 20_000 : 200);
        Assert.Equal(39, lamps[36]);
    }

    [Fact]
    public void After_a_take_Play_is_the_take_until_it_is_kept()
    {
        using Desk d = new();
        d.Plug();
        void Tap(int button)
        {
            d.Hear(LiveMidiKind.Control, 16, button, 127);
            d.Hear(LiveMidiKind.Control, 16, button, 0);
            d.RunPosted();
        }

        const int play = 115, record = 117;   // page 7
        Tap(record);
        Tap(record);
        d.Studio.Take = new(4, false);   // it waits in the review
        Tap(play);
        Assert.Equal(new LaunchkeyTake(4, true), d.Studio.Take);
        Tap(play);
        Assert.Equal(new LaunchkeyTake(4, false), d.Studio.Take);
        d.Studio.Take = null;   // Keep
        Tap(play);
        Assert.Equal(["record", "record", "take", "take", "play"], d.Studio.Log);
    }

    [Fact]
    public void A_take_without_notes_does_not_start_the_song()
    {
        using Desk d = new();
        d.Plug();
        d.Studio.Take = new(0, false);
        d.Hear(LiveMidiKind.Control, 16, 115, 127);
        d.RunPosted();
        Assert.Equal(["take"], d.Studio.Log);
        Assert.Contains(d.Ports.Sent, m => m.Contains("4e6f206e6f746573", StringComparison.Ordinal));   // "No notes" on the display
    }

    // Pad Mapping, the options of the router, the drum of a pad, its light: from red to yellow at the next look
    [Fact]
    public void A_drum_that_a_pad_is_given_changes_its_light_at_the_next_look() => WpfThread.Run(() =>
    {
        using Desk d = new();
        InputRouter router = new();
        MidiSettings settings = new();
        d.Studio.DrumBy = note => router.Options.Pads.GetValueOrDefault(note, note);   // as the main window has it
        d.Plug();
        d.Hear(LiveMidiKind.Control, 7, 29, 1);   // Drum mode
        d.RunPosted();
        Assert.Contains("992407", d.Ports.Sent);   // pad 1, note 36: the kick at rest, 7
        d.Ports.Sent.Clear();
        settings.GivePad("kit", 36, 39);
        router.SetOptions(new RouterOptions { Pads = settings.PadsOf("kit") });
        d.Profile.Poll();
        Assert.Contains("99240f", d.Ports.Sent);   // the clap at rest, 15
        Assert.DoesNotContain("992407", d.Ports.Sent);
    });

    [Fact]
    public void Unplugged_and_back_it_is_taken_over_again()
    {
        using Desk d = new();
        d.Plug();
        d.Ports.Unplug();
        d.RunPosted();
        Assert.Equal("Not connected", d.Profile.Status);
        Assert.False(d.Hear(LiveMidiKind.NoteOn, 1, 96, 100));
        d.Ports.Sent.Clear();
        d.Profile.Poll();
        Assert.Empty(d.Ports.Sent);
        d.Plug();
        Assert.Equal([DawOff, DawOn, DrumsHere], d.Ports.Sent.Take(3));
    }

    [Fact]
    public void Back_before_anyone_looked_it_does_not_answer_and_is_taken_over_again()
    {
        using Desk d = new();
        d.Plug();
        d.Hear(LiveMidiKind.Control, 7, 29, 1);
        d.RunPosted();
        d.Profile.Poll();
        d.Ports.Sent.Clear();
        d.Ports.Raise();   // the ports changed and the device is (again) there
        d.RunPosted();
        Assert.Equal(["b71d00"], d.Ports.Sent);   // page 21: the pad mode asked on channel 8
        d.Clock = LaunchkeyProfile.AnswerMs - 1;
        d.Profile.Poll();
        Assert.DoesNotContain(DawOn, d.Ports.Sent);
        d.Clock = LaunchkeyProfile.AnswerMs;
        d.Profile.Poll();
        Assert.Equal(["b71d00", DawOff, DawOn], d.WithoutLights().Take(3));
    }

    [Fact]
    public void A_device_that_answers_is_left_alone()
    {
        using Desk d = new();
        d.Plug();
        d.Ports.Sent.Clear();
        d.Ports.Raise();
        d.RunPosted();
        d.Hear(LiveMidiKind.Control, 7, 29, 2);
        d.Clock = 5000;
        d.Profile.Poll();
        Assert.Equal(["b71d00"], d.WithoutLights());
    }

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public void The_drum_pads_play_at_once_as_channel_10_of_the_keyboard(int channel)
    {
        using Desk d = new();
        d.Plug();
        Assert.True(d.Hear(LiveMidiKind.NoteOn, channel, 36, 90));
        Assert.True(d.Hear(LiveMidiKind.PolyPressure, channel, 36, 40));
        Assert.True(d.Hear(LiveMidiKind.NoteOff, channel, 36, 0));

        // before the window's thread ran
        Assert.Equal(
            [
                new(Keys, LiveMidiKind.NoteOn, 10, 36, 90, 7),
                new(Keys, LiveMidiKind.PolyPressure, 10, 36, 40, 7),
                new(Keys, LiveMidiKind.NoteOff, 10, 36, 0, 7),
            ],
            d.Played);
    }

    [Fact]
    public void The_daw_port_never_plays_and_the_keyboard_port_is_not_touched()
    {
        using Desk d = new();
        d.Studio.Clips = new([], [new("s", "Intro", LaunchkeyClipState.Idle)]);
        d.Plug();
        Assert.True(d.Hear(LiveMidiKind.NoteOn, 1, 96, 100));   // a pad in DAW mode
        Assert.True(d.Hear(LiveMidiKind.NoteOn, 1, 60, 100));   // a note the guide does not know
        Assert.True(d.Hear(LiveMidiKind.Clock, 0, 0, 0));
        Assert.Empty(d.Played);
        Assert.False(d.Profile.Handle(new(Keys, LiveMidiKind.NoteOn, 1, 96, 100, 0)));
    }

    [Fact]
    public void The_thread_of_the_driver_only_hands_on()
    {
        using Desk d = new();
        d.Plug();
        d.Hear(LiveMidiKind.Control, 16, 115, 127);   // Play
        Assert.Empty(d.Studio.Log);
        Assert.Single(d.Posted);
        d.Hear(LiveMidiKind.Control, 16, 115, 0);
        Assert.Single(d.Posted);   // one visit to the window takes everything that waits
        d.RunPosted();
        Assert.Equal(["play"], d.Studio.Log);
        d.Hear(LiveMidiKind.Control, 16, 115, 127);
        d.RunPosted();
        Assert.Equal(["play", "stop"], d.Studio.Log);
    }

    [Fact]
    public void While_something_learns_a_control_the_profile_uses_says_why_it_is_not_heard()
    {
        using Desk d = new();
        List<string> said = [];
        bool learning = false;
        d.Profile.Learning = () => learning;
        d.Profile.Taken += said.Add;
        d.Studio.Clips = new([], [new("s", "Intro", LaunchkeyClipState.Idle)]);
        d.Plug();
        d.Hear(LiveMidiKind.Control, 16, 21, 64);
        d.RunPosted();
        Assert.Empty(said);
        learning = true;
        d.Hear(LiveMidiKind.Control, 16, 21, 65);
        d.Hear(LiveMidiKind.NoteOn, 1, 96, 100);
        d.Hear(LiveMidiKind.NoteOff, 1, 96, 0);   // letting go is no touch
        d.RunPosted();
        Assert.Equal(2, said.Count);
        Assert.Contains("Custom mode", said[0], StringComparison.Ordinal);
        Assert.Contains("pads", said[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Of_the_positions_that_wait_only_the_last_one_counts()
    {
        using Desk d = new();
        d.Studio.Pages[LaunchkeyKnobPage.Plugin].Add(new("a.x", "a", "X", 0, "0"));
        d.Plug();
        foreach (int value in new[] { 1, 2, 3 }) d.Hear(LiveMidiKind.Control, 16, 21, value);
        d.RunPosted();
        Assert.Equal(["turn a.x 3"], d.Studio.Log);
    }

    [Fact]
    public void A_failure_in_the_studio_gives_the_keyboard_back_until_it_is_plugged_in_again()
    {
        using Desk d = new();
        d.Plug();
        d.Ports.Sent.Clear();
        d.Studio.Fails = true;
        d.Profile.Poll();
        Assert.Equal([DrumsBack, DawOff], d.Ports.Sent);
        Assert.Equal("Stopped. The keys play on.", d.Profile.Status);   // no text of an exception for a person
        Assert.Equal("the song is gone", d.Profile.Fault?.Message);
        Assert.False(d.Hear(LiveMidiKind.NoteOn, 1, 96, 100));
        d.Studio.Fails = false;
        d.Ports.Sent.Clear();
        d.Ports.Raise();
        d.RunPosted();
        Assert.Empty(d.Ports.Sent);   // left alone
        d.Ports.Unplug();
        d.RunPosted();
        d.Plug();
        Assert.Contains(DawOn, d.Ports.Sent);
    }

    [Fact]
    public void A_port_that_refuses_is_tried_again_at_the_next_change()
    {
        using Desk d = new();
        d.Ports.Refuses = true;
        d.Plug();
        Assert.Equal("Not connected", d.Profile.Status);
        Assert.Single(d.Ports.Sent);   // it stops at the first refusal
        d.Ports.Refuses = false;
        d.Ports.Raise();
        d.RunPosted();
        Assert.Contains(DawOn, d.Ports.Sent);
    }

    [Fact]
    public void A_port_that_refused_is_looked_at_again_without_a_change_of_the_ports()
    {
        using Desk d = new();
        d.Ports.Refuses = true;
        d.Plug();
        d.Ports.Refuses = false;
        d.Ports.Sent.Clear();
        d.Clock = 1999;
        d.Profile.Poll();
        Assert.Empty(d.Ports.Sent);
        d.Clock = 2000;
        d.Profile.Poll();
        Assert.Contains(DawOn, d.Ports.Sent);
    }

    [Fact]
    public void After_a_pause_of_the_window_old_presses_are_not_done_and_a_release_is()
    {
        using Desk d = new();
        d.Plug();
        d.Studio.Log.Clear();
        d.Hear(LiveMidiKind.Control, 7, 63, 127);   // Shift down
        d.RunPosted();
        for (int i = 0; i < 3; i++) d.Hear(LiveMidiKind.Control, 16, 115, 127);   // Play, three times
        d.Hear(LiveMidiKind.Control, 7, 63, 0);
        d.Clock += LaunchkeyProfile.OldPressMs + 1;
        d.RunPosted();
        Assert.Empty(d.Studio.Log);
        d.Hear(LiveMidiKind.Control, 16, 115, 127);
        d.RunPosted();
        Assert.Equal(["play"], d.Studio.Log);   // without the jump to the start that Shift gives
    }

    [Fact]
    public void Another_device_that_is_chosen_leaves_this_one_alone()
    {
        using Desk d = new();
        d.Plug();
        d.Ports.Sent.Clear();
        d.Profile.Names = new LaunchkeyProfiles(new Dictionary<string, string> { ["Stage Piano"] = LaunchkeyProfiles.Plain });
        Assert.Empty(d.Ports.Sent);
        d.Profile.Names = new LaunchkeyProfiles(new Dictionary<string, string> { [Keys] = LaunchkeyProfiles.Plain });
        Assert.Equal(DawOff, d.Ports.Sent[^1]);
    }

    [Fact]
    public void An_encoder_that_is_given_away_gets_no_position_and_gets_it_again_when_it_is_back()
    {
        using Desk d = new();
        d.Studio.Pages[LaunchkeyKnobPage.Plugin].Add(new("a.x", "a", "X", 0.5, "50"));
        bool given = true;
        d.Profile.Given = i => given && i == 0;
        d.Plug();
        Assert.DoesNotContain(d.Ports.Sent, m => m.StartsWith("bf15", StringComparison.Ordinal));   // the first encoder (page 15)
        Assert.Contains("bf1600", d.Ports.Sent);
        given = false;
        d.Profile.Poll();
        Assert.Contains("bf1540", d.Ports.Sent);
    }

    [Fact]
    public void A_turn_is_in_the_song_after_a_flush()
    {
        using Desk d = new();
        d.Studio.Pages[LaunchkeyKnobPage.Plugin].Add(new("a.x", "a", "X", 0, "0"));
        d.Plug();
        d.Hear(LiveMidiKind.Control, 16, 21, 3);
        d.RunPosted();
        d.Studio.Log.Clear();
        d.Profile.Flush();
        Assert.Equal(["write a.x 3"], d.Studio.Log);
    }

    [Fact]
    public void A_port_in_use_is_said()
    {
        using Desk d = new();
        d.Ports.List = [new(Keys, MidiPortRole.Keyboard, true, null), new(Daw, MidiPortRole.Control, true, "In use by another program.")];
        d.Ports.Raise();
        d.RunPosted();
        Assert.Equal("In use by another program", d.Profile.Status);
        Assert.Empty(d.Ports.Sent);
        d.Ports.List = [new(Daw, MidiPortRole.Control, true, "Windows says 2")];
        d.Ports.Raise();
        d.RunPosted();
        Assert.Equal("Could not be opened: Windows says 2", d.Profile.Status);
    }

    [Fact]
    public void Every_system_exclusive_message_is_one_of_the_guide()
    {
        using Desk d = new();
        d.Studio.Block = "naïve \u0001\uFFFF block";
        d.Plug();
        d.Hear(LiveMidiKind.Control, 16, 92, 65);
        d.RunPosted();
        foreach (string message in d.Ports.Sent.Where(m => m.StartsWith("f0", StringComparison.Ordinal)))
        {
            byte[] bytes = Convert.FromHexString(message);
            Assert.Equal("f00020290213", message[..12]);   // page 5: a Mini
            Assert.True(bytes[6] is 0x04 or 0x06, message);   // page 17 and 19: a display
            Assert.Equal(0xF7, bytes[^1]);
            Assert.All(bytes[1..^1], b => Assert.True(b < 0x80, message));
        }

        Assert.Contains(d.Ports.Sent, m => m.StartsWith("f0002029021306", StringComparison.Ordinal));
    }

    private sealed class Desk : IDisposable
    {
        public Desk() => Profile = new LaunchkeyProfile(Ports, Studio, Studio, Played.Add, Posted.Enqueue, () => Clock);

        public FakePorts Ports { get; } = new();

        public FakeLaunchkeyStudio Studio { get; } = new();

        public List<LiveMidiMessage> Played { get; } = [];

        public Queue<Action> Posted { get; } = new();

        public long Clock { get; set; }

        public LaunchkeyProfile Profile { get; }

        public void Plug(string keys = Keys, string daw = Daw)
        {
            Ports.List = [new(keys, MidiPortRole.Keyboard, true, null), new(daw, MidiPortRole.Control, true, null)];
            Ports.Raise();
            RunPosted();
        }

        public bool Hear(LiveMidiKind kind, int channel, int number, int value, string port = Daw) => Profile.Handle(new(port, kind, channel, number, value, 7));

        // the lights of the pads (page 14) go again all the time
        public List<string> WithoutLights() => [.. Ports.Sent.Where(m => m.Length != 6 || !(m.StartsWith("90", StringComparison.Ordinal) || m.StartsWith("99", StringComparison.Ordinal)))];

        public void RunPosted()
        {
            while (Posted.TryDequeue(out Action? act)) act();
        }

        public void Dispose() => Profile.Dispose();
    }

    private sealed class FakePorts : IMidiPorts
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

        public event Action? Changed;

        public IReadOnlyList<MidiPortInfo> List { get; set; } = [];

        public IReadOnlyList<MidiPortInfo> Ports => List;

        public List<string> Sent { get; } = [];

        public List<string> To { get; } = [];

        public bool Refuses { get; set; }

        public bool Send(string port, ReadOnlySpan<byte> message)
        {
            To.Add(port);
            Sent.Add(Convert.ToHexString(message).ToLowerInvariant());
            return !Refuses;
        }

        public void Raise() => Changed?.Invoke();

        public void Unplug()
        {
            List = [];
            Raise();
        }
    }
}
