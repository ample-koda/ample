using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Screens;
using Ample.Serendipity.Tests.Screens;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// The display of a Launchkey as one of the screens (M25, LK8): the logo once the device answered, the modes, the pace, an unplug in the middle, a display that says
/// nothing and a profile that was chosen by hand. Fake ports and a fake clock; no thread.
/// </summary>
public sealed class LaunchkeyDisplayTests
{
    private const string Keys = "Launchkey Mini MK4 37", Daw = "MIDIIN2 (Launchkey Mini MK4 37)";
    private const string Bitmap = "f0002029021309", Still = "f000202902130920", Moment = "f000202902130921";   // page 20
    private const string HideStill = "f00020290213042000f7", HideMoment = "f00020290213042100f7";   // page 18
    private static readonly byte[] Taken = [0xF0, 0x00, 0x20, 0x29, 0x02, 0x13, 0x09, 0x7F, 0xF7];   // page 20

    [Fact]
    public void The_logo_comes_with_the_first_answer_and_not_with_the_name_of_a_port()
    {
        using Desk d = new();
        d.Plug();
        d.Run(5);
        Assert.DoesNotContain(d.Sent, m => m.StartsWith(Bitmap, StringComparison.Ordinal));
        Assert.Null(d.Center.Device);
        d.Prove();
        Assert.Equal(ScreenKind.Splash, d.Center.Director.Model.Kind);
        Assert.Equal("Launchkey Mini MK4", d.Center.Device?.Name);
        d.Run(1);
        Assert.Single(d.Sent, m => m.StartsWith(Still, StringComparison.Ordinal));
        d.Studio.Block = "lead";   // another block is no new connection
        d.Ports.Answer(Daw, Taken);
        d.Run(1);
        d.Pass(ScreenDirector.SplashMs);
        Assert.Equal(ScreenKind.Rest, d.Center.Director.Model.Kind);
        d.Ports.Raise();
        d.RunPosted();
        d.Prove();
        Assert.Equal(ScreenKind.Rest, d.Center.Director.Model.Kind);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("button")]
    [InlineData("knob")]
    [InlineData("answer")]
    public void A_key_a_button_or_a_knob_ends_the_logo_once_it_was_seen_and_an_answer_does_not(string what)
    {
        using Desk d = new();
        d.Plug();
        d.Prove();
        Assert.False(d.Profile.Handle(new(Keys, LiveMidiKind.NoteOn, 1, 60, 90, 0)));   // before a screen took it
        d.RunPosted();
        Assert.Equal(ScreenKind.Splash, d.Center.Director.Model.Kind);
        d.Run(1);
        d.Ports.Answer(Daw, Taken);
        d.Run(1);
        d.Pass(ScreenDirector.SplashLeastMs);
        if (what == "key") Assert.False(d.Profile.Handle(new(Keys, LiveMidiKind.NoteOn, 1, 60, 90, 0)));   // the note goes on to the music
        else if (what == "button") d.Hear(LiveMidiKind.Control, 16, 104, 127);
        else if (what == "knob") d.Hear(LiveMidiKind.Control, 16, 21, 0);
        else d.Hear(LiveMidiKind.Control, 7, 30, 2);   // Plugin, as it was
        d.RunPosted();
        Assert.Equal(what == "answer", d.Center.Director.Model.Kind == ScreenKind.Splash);
    }

    [Fact]
    public void The_tune_and_the_two_pads_call_an_easter_egg_and_every_note_goes_on_to_the_music()
    {
        using Desk d = new();
        d.Center.Director.Eggs = true;
        d.Plug();
        d.Prove();
        d.Run(1);
        foreach (int note in new[] { 60, 64, 67, 72 })
        {
            Assert.False(d.Profile.Handle(new(Keys, LiveMidiKind.NoteOn, 1, note, 90, 0)));   // false: nobody took it, it plays
            Assert.False(d.Profile.Handle(new(Keys, LiveMidiKind.NoteOff, 1, note, 0, 0)));
        }

        d.RunPosted();
        Assert.Equal(SplashLook.Dance, d.Center.Director.Model.Look);
        d.Center.Director.Splash("Version 1", "Connected", "Mini");
        d.Played.Clear();
        d.Hear(LiveMidiKind.NoteOn, 10, 40, 90);   // the pad at the top left
        d.Hear(LiveMidiKind.NoteOn, 10, 47, 90);   // and at the bottom right
        Assert.Equal([40, 47], d.Played);   // before the window looked
        d.RunPosted();
        Assert.Equal(SplashLook.Run, d.Center.Director.Model.Look);
        Assert.Contains(d.Sent, m => m.StartsWith("9928", StringComparison.Ordinal));   // the light of the pad goes on as well
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_a_device_that_was_connected_just_now_arrives(bool connected)
    {
        using Desk d = new();
        bool? arrives = null;
        d.Center.Director.Splashes = (now, _) =>
        {
            arrives = now;
            return default;
        };
        d.Plug();
        d.Prove();
        if (!connected) d.Center.Director.Splash("Version 1", "Connected", "Mini");
        Assert.Equal(connected, arrives);
    }

    [Fact]
    public void The_logo_has_the_version_and_its_time_starts_when_the_display_took_it()
    {
        using Desk d = new();
        d.Profile.Version = "1.2.3";
        d.Plug();
        d.Prove();
        Assert.Equal(("Version 1.2.3", "Connected"), (d.Center.Director.Model.Title, d.Center.Director.Model.Name));
        d.Hear(LiveMidiKind.NoteOn, 10, 36, 90);   // a pad: the drums of the display wait
        d.RunPosted();
        d.Pass(2000);   // the screen of its own thread is late: nothing was sent yet
        Assert.True(d.Center.Director.SplashWaits);
        d.Run(2);   // the first picture is sent; this device never answers
        Assert.False(d.Center.Director.SplashWaits);
        d.Pass(ScreenDirector.SplashMs - 100);
        Assert.Equal(ScreenKind.Splash, d.Center.Director.Model.Kind);
        d.Pass(100);
        Assert.Equal(ScreenKind.Rest, d.Center.Director.Model.Kind);
        d.Ports.Unplug();
        d.RunPosted();
        d.Plug();
        d.Prove();
        Assert.Equal(ScreenKind.Splash, d.Center.Director.Model.Kind);   // and again after an unplug
    }

    [Fact]
    public void The_display_shows_what_a_learned_encoder_turns_on_every_page()
    {
        using Desk d = new();
        d.Studio.Learned[1] = new("parameter\nlead\ncutoff", "lead", "cutoff", 0.5, "632 Hz");
        d.Plug();
        d.Prove();
        d.Hear(LiveMidiKind.Control, 7, 30, 1);   // the page of the volumes (page 11)
        d.RunPosted();
        d.Profile.ShowMapped(1, 64);
        ScreenModel shown = d.Center.Director.Model;
        Assert.Equal((ScreenKind.Knob, "lead", "cutoff", "632 Hz"), (shown.Kind, shown.Title, shown.Name, shown.Value));
    }

    [Fact]
    public void The_sixth_and_seventh_encoder_of_Transport_turn_the_volumes_and_the_display_shows_them()
    {
        using Desk d = new();
        d.Studio.Volumes[true] = new("Keys volume", -0.5, -60, 12);
        d.Studio.Volumes[false] = new("Studio volume", -30, -60, 0);
        d.Plug();
        d.Prove();
        d.Hear(LiveMidiKind.Control, 16, 90, 65);   // encoder 6, one step clockwise (page 13)
        d.RunPosted();
        ScreenModel shown = d.Center.Director.Model;
        Assert.Equal((ScreenKind.Bars, "Keys volume", "0.0 dB", 1), (shown.Kind, shown.Name, shown.Value, shown.BarCount));
        Assert.Equal(60 / 72.0, shown.Bars[0], 9);
        d.Hear(LiveMidiKind.Control, 16, 91, 62);   // encoder 7, two steps back
        d.RunPosted();
        Assert.Equal(("Studio volume", "-31.0 dB"), (d.Center.Director.Model.Name, d.Center.Director.Model.Value));
        Assert.Equal((0, -31), (d.Studio.Volumes[true].Db, d.Studio.Volumes[false].Db));
    }

    [Fact]
    public void The_next_frame_waits_for_a_device_that_answers()
    {
        using Desk d = new();
        d.Plug();
        d.Prove();
        d.Run(1);
        d.Ports.Answer(Daw, Taken);   // it is one that answers
        d.Run(2);   // the letters of the logo come one after another, the first after 80 ms: this one is on its way now
        int first = d.Bitmaps;
        Assert.Equal(2, first);
        d.Run(4);   // 200 ms in which the logo moves
        Assert.Equal(first, d.Bitmaps);
        d.Ports.Answer(Daw, Taken);
        d.Run(1);
        Assert.Equal(first + 1, d.Bitmaps);
        d.Ports.Answer("another port", Taken);
        d.Run(1);
        Assert.Equal(first + 1, d.Bitmaps);
    }

    [Fact]
    public void The_next_frame_goes_on_a_clock_for_a_device_that_never_answered()
    {
        using Desk d = new();
        d.Plug();
        d.Prove();
        d.Run(3);
        int first = d.Bitmaps;
        Assert.Equal(2, first);
        d.Run(4);   // 200 ms in which the logo moves: one every 100 ms
        Assert.Equal(first + 2, d.Bitmaps);
    }

    [Fact]
    public void Another_mode_works_at_once()
    {
        using Desk d = new();
        d.Plug();
        d.Prove();
        d.Run(1);
        d.Sent.Clear();
        d.Center.Mode = DisplayMode.Text;
        Assert.Equal(HideStill, d.Sent[0]);   // the picture goes first
        Assert.Contains("f000202902130420" + "62f7", d.Sent);   // then three lines (page 18)
        Assert.Contains("f000202902130420" + "7ff7", d.Sent);
        int before = d.Bitmaps;
        d.Run(20);
        Assert.Equal(before, d.Bitmaps);

        d.Center.Mode = DisplayMode.Mixed;
        d.Sent.Clear();
        d.Hear(LiveMidiKind.Control, 16, 21, 64);
        d.RunPosted();
        d.Run(1);
        Assert.Single(d.Sent, m => m.StartsWith(Moment, StringComparison.Ordinal));
        d.Ports.Answer(Daw, Taken);
        d.Pass(ScreenDirector.MomentMs);
        d.Run(1);
        Assert.Contains(HideMoment, d.Sent);   // the text of the device comes back
    }

    [Fact]
    public void Without_the_device_its_own_display_comes_back_and_the_lights_go_on()
    {
        using Desk d = new();
        FakeScreen window = new(128, 64);
        d.Center.Add(window);
        d.Plug();
        d.Prove();
        d.Run(1);
        d.Sent.Clear();
        d.Center.OnDevice = false;
        Assert.Contains(HideStill, d.Sent);
        d.Sent.Clear();
        int seen = window.Frames.Count;
        d.Hear(LiveMidiKind.Control, 16, 115, 127);   // Play
        d.RunPosted();
        d.Run(2);
        Assert.Contains("b3737f", d.Sent);   // page 14: the light of Play
        Assert.DoesNotContain(d.Sent, m => m.StartsWith("f0", StringComparison.Ordinal));
        Assert.True(window.Frames.Count > seen);
        d.Center.OnDevice = true;
        d.Run(2);
        Assert.Contains(d.Sent, m => m.StartsWith(Still, StringComparison.Ordinal));
    }

    // the device covers the display with a picture of its own while Shift is down (trial of 24 December): the name was seen for a moment only
    [Fact]
    public void A_sound_chosen_with_Shift_is_tried_over_the_picture_of_the_device_once_and_stays_two_seconds_after_Shift()
    {
        using Desk d = new();
        List<string> noted = [];
        d.Profile.DisplayNoted += noted.Add;
        d.Plug();
        d.Prove();
        d.Pass(10_000);   // the logo is gone
        d.Turns(3);
        d.Sent.Clear();
        d.Hear(LiveMidiKind.Control, 7, 63, 127);
        d.Hear(LiveMidiKind.Control, 1, 103, 127);
        d.RunPosted();
        d.Turns(3);
        int tried = d.Sent.FindIndex(m => m.StartsWith(Moment, StringComparison.Ordinal));
        Assert.InRange(d.Sent.FindIndex(m => m.StartsWith(Still, StringComparison.Ordinal)), 0, tried);
        Assert.Equal("f0002029021304217ff7", d.Sent[tried + 1]);   // Show, page 17
        d.Turns(80);   // the button is held: many sounds, no second try
        Assert.Single(d.Sent, m => m.StartsWith(Moment, StringComparison.Ordinal));
        Assert.True(d.Studio.Log.Count(l => l == "choose 1") > 10);
        d.Hear(LiveMidiKind.Control, 1, 103, 0);
        d.Hear(LiveMidiKind.Control, 7, 63, 0);
        d.RunPosted();
        d.Pass(1999);
        Assert.Equal((ScreenKind.Choice, "bass1"), (d.Center.Director.Model.Kind, d.Center.Director.Model.Name));
        d.Pass(1);
        Assert.Equal(ScreenKind.Rest, d.Center.Director.Model.Kind);
        Assert.StartsWith("Shift: picture to display 21h and show; 0 answers", Assert.Single(noted, n => n.StartsWith("Shift", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    // the Launchkey Mini 37 MK4 of the second trial: it draws every picture and never says so
    [Theory]
    [InlineData(DisplayMode.Graphics)]
    [InlineData(DisplayMode.Mixed)]
    public void A_display_that_draws_and_never_answers_keeps_its_pictures(DisplayMode mode)
    {
        using Desk d = new();
        List<string> noted = [];
        d.Profile.DisplayNoted += noted.Add;
        d.Center.Mode = mode;
        d.Plug();
        d.Prove();
        List<long> sent = [];
        int most = 0;
        for (int i = 0; i < 1200; i++)   // a minute, another value every 50 ms
        {
            d.Hear(LiveMidiKind.Control, 16, 21, i % 128);
            d.RunPosted();
            int before = d.Bitmaps;
            d.Turns(1);
            if (d.Bitmaps > before) sent.Add(d.Clock);
            most = Math.Max(most, d.Bitmaps - before);
        }

        Assert.InRange(sent.Count, 590, 600);
        Assert.Equal(1, most);
        Assert.All(sent.Zip(sent.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 100, "at most ten a second"));
        Assert.DoesNotContain(HideStill, d.Sent);
        Assert.DoesNotContain(HideMoment, d.Sent);
        Assert.Equal(mode, d.Center.DeviceMode);
        Assert.Equal("Connected", d.Profile.Status);
        Assert.StartsWith("Display without answers", Assert.Single(noted), StringComparison.Ordinal);
    }

    [Fact]
    public void A_display_that_answers_later_is_waited_for_from_then_and_one_that_stops_goes_on_the_clock()
    {
        using Desk d = new();
        List<string> noted = [];
        d.Profile.DisplayNoted += noted.Add;
        d.Plug();
        d.Prove();
        d.Turns(30);
        bool answers = true;
        d.Ports.WhenSent = message =>
        {
            if (message[6] == 0x09 && answers) d.Ports.Late.Enqueue(Taken);
        };
        d.Turns(40);
        Assert.Contains(noted, l => l.StartsWith("Display answers", StringComparison.Ordinal));
        answers = false;
        int before = d.Bitmaps;
        for (int i = 0; i < 200; i++)
        {
            d.Studio.Block = "b" + i;
            d.Turns(1);
        }

        Assert.InRange(d.Bitmaps - before, 90, 101);   // 10 s, less the 500 ms of the answer that stayed away
        Assert.StartsWith("Display without answers", noted[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(HideStill, d.Sent);
        Assert.All(noted, l => Assert.DoesNotContain("b1", l, StringComparison.Ordinal));   // nothing of the song
    }

    [Fact]
    public void While_the_driver_has_a_picture_no_other_one_is_sent_and_then_the_newest_goes()
    {
        using Desk d = new();
        d.Plug();
        d.Prove();
        d.Run(1);
        int before = d.Bitmaps;
        d.Ports.Busy = true;
        for (int i = 0; i < 40; i++)
        {
            d.Studio.Block = "b" + i;
            d.Run(1);
        }

        Assert.Equal(before, d.Bitmaps);
        d.Ports.Busy = false;
        d.Run(1);
        Assert.Equal(before + 1, d.Bitmaps);
    }

    [Theory]
    [InlineData(Daw)]
    [InlineData(Keys)]
    public void An_answer_counts_on_either_port_of_the_device(string port)
    {
        using Desk d = new();
        List<string> noted = [];
        d.Profile.DisplayNoted += noted.Add;
        d.Plug();
        d.Prove();
        d.Run(1);
        d.Ports.Answer(port, Taken);
        d.Profile.Poll();
        Assert.StartsWith("Display answers", Assert.Single(noted), StringComparison.Ordinal);
    }

    [Fact]
    public void The_first_five_messages_that_are_not_known_go_to_the_log_in_32_bytes_and_one_a_second()
    {
        using Desk d = new();
        List<(long At, string Line)> noted = [];
        d.Profile.DisplayNoted += line => noted.Add((d.Clock, line));
        d.Plug();
        d.Prove();
        byte[] strange = [0xF0, .. Enumerable.Repeat((byte)0x11, 40), 0xF7];
        for (int i = 0; i < 9; i++) d.Ports.Answer(i % 2 == 0 ? Daw : Keys, strange);
        d.Ports.Answer("another device", strange);
        d.Turns(300);
        string[] lines = [.. noted.Select(n => n.Line).Where(l => l.StartsWith("Unknown SysEx", StringComparison.Ordinal))];
        Assert.Equal(5, lines.Length);
        Assert.Equal("Unknown SysEx on the DAW port, 42 bytes: F0" + string.Concat(Enumerable.Repeat("11", 31)), lines[0]);
        Assert.StartsWith("Unknown SysEx on the keys port", lines[1], StringComparison.Ordinal);
        Assert.All(noted.Zip(noted.Skip(1)), pair => Assert.True(pair.Second.At - pair.First.At >= 1000));
    }

    // 12 messages without a rule and every button once: an evening of playing says what the device sends
    [Fact]
    public void What_no_rule_takes_and_what_a_button_sends_go_to_the_log_once()
    {
        using Desk d = new();
        List<string> noted = [];
        d.Profile.DisplayNoted += noted.Add;
        d.Plug();
        d.Prove();
        for (int again = 0; again < 2; again++)
        {
            for (int i = 0; i < 20; i++) d.Profile.Handle(new(Daw, LiveMidiKind.Control, 3, i, 5, 7));
            d.Profile.Handle(new(Daw, LiveMidiKind.Control, 1, 107, 127, 7));
            d.Profile.Handle(new(Daw, LiveMidiKind.Control, 1, 107, 0, 7));
            d.Profile.Handle(new(Daw, LiveMidiKind.Control, 1, 103, 127, 7));   // with Shift: another number
        }

        d.Turns(400);
        Assert.Equal(12, noted.Count(l => l.StartsWith("No rule for: Control, channel 3, number ", StringComparison.Ordinal)));
        Assert.Equal(
            ["Button Down: Control, channel 1, number 107, value 127", "Button Down: Control, channel 1, number 103, value 127"],
            noted.Where(l => l.StartsWith("Button", StringComparison.Ordinal)));
    }

    // the device can cover the picture with a display of its own and gives no sign: within a second it is there again
    [Fact]
    public void The_same_picture_goes_again_every_second()
    {
        using Desk d = new();
        d.Plug();
        d.Prove();
        d.Turns(100);   // past the logo
        int before = d.Bitmaps;
        d.Turns(100);   // 5 s in which nothing changes
        Assert.InRange(d.Bitmaps - before, 4, 5);
    }

    [Fact]
    public void Unplugged_in_the_middle_of_a_frame()
    {
        using Desk d = new();
        d.Plug();
        d.Prove();
        d.Ports.WhenSent = message =>
        {
            if (message[6] == 0x09) d.Ports.Refuses = true;   // the cable goes while the picture is on its way
        };
        d.Run(1);
        d.Profile.Poll();
        d.Ports.Unplug();
        d.RunPosted();
        Assert.Equal("Not connected", d.Profile.Status);
        Assert.False(d.Center.Active);
        d.Ports.WhenSent = null;
        d.Ports.Refuses = false;
        d.Plug();
        d.Prove();
        Assert.Equal(ScreenKind.Splash, d.Center.Director.Model.Kind);
    }

    [Fact]
    public void The_goodbye_is_the_last_that_is_sent()
    {
        Desk d = new();
        d.Plug();
        d.Prove();
        d.Run(1);
        d.Sent.Clear();
        d.Profile.Dispose();
        Assert.Contains(HideStill, d.Sent);
        Assert.Equal(["b65400", "9f0c00"], d.Sent.TakeLast(2));
        d.Run(10);
        Assert.Equal("9f0c00", d.Sent[^1]);
        Assert.False(d.Center.Active);
    }

    [Fact]
    public void A_port_with_an_unknown_name_is_a_launchkey_when_the_person_says_so()
    {
        using Desk d = new();
        const string Own = "USB MIDI Interface", Other = "MIDIIN2 (USB MIDI Interface)";
        d.Plug(Own, Other);
        Assert.Null(d.Profile.RoleOf(Other));
        Assert.Empty(d.Sent);
        d.Profile.Names = new LaunchkeyProfiles(new Dictionary<string, string> { [Own] = LaunchkeyProfiles.Mini });
        Assert.Equal(MidiPortRole.Control, d.Profile.RoleOf(Other));
        d.Plug(Own, Other);
        Assert.Contains("9f0c7f", d.Sent);
        d.Sent.Clear();
        d.Profile.Names = new LaunchkeyProfiles(new Dictionary<string, string> { [Own] = LaunchkeyProfiles.Plain });
        Assert.Equal("9f0c00", d.Sent[^1]);   // given back
        Assert.Null(d.Profile.RoleOf(Other));
    }

    [Fact]
    public void Nothing_is_sent_to_a_port_that_is_no_launchkey()
    {
        using Desk d = new();
        d.Plug("Stage Piano", "MIDIIN2 (Stage Piano)");
        d.Run(5);
        Assert.Empty(d.Sent);
    }

    private sealed class Desk : IDisposable
    {
        private readonly Queue<Action> posted = new();
        private readonly List<FramePump> pumps = [];
        private long clock = 10_000;

        public Desk()
        {
            Center = new DisplayCenter(new LaunchkeyFeed(Studio, Studio, () => (0, 0), () => 0), () => clock, pump =>
            {
                pumps.Add(pump);
                return new ByHand();
            });
            Studio.Pages[LaunchkeyKnobPage.Plugin].Add(new("parameter\nbass\ndrive", "bass", "Drive", 0, "0"));
            Profile = new LaunchkeyProfile(Ports, Studio, Studio, m => Played.Add(m.Number), posted.Enqueue, () => clock) { Center = Center };
        }

        public DisplayPorts Ports { get; } = new();

        public FakeLaunchkeyStudio Studio { get; } = new();

        public DisplayCenter Center { get; }

        public LaunchkeyProfile Profile { get; }

        public List<string> Sent => Ports.Sent;

        // the drums that were played
        public List<int> Played { get; } = [];

        public int Bitmaps { get; private set; }

        public void Plug(string keys = Keys, string daw = Daw)
        {
            Ports.List = [new(keys, MidiPortRole.Keyboard, true, null), new(daw, MidiPortRole.Control, true, null)];
            Ports.Raise();
            RunPosted();
        }

        // the device answers the question for the pad mode (page 21)
        public void Prove()
        {
            Hear(LiveMidiKind.Control, 7, 29, 1);
            RunPosted();
            Profile.Poll();
        }

        public void Hear(LiveMidiKind kind, int channel, int number, int value) => Profile.Handle(new(Daw, kind, channel, number, value, 0));

        public void RunPosted()
        {
            while (posted.TryDequeue(out Action? act)) act();
        }

        // turns of 50 ms: the source looks at the song, and every screen gets its chance
        public void Run(int turns)
        {
            for (int i = 0; i < turns; i++)
            {
                clock += 50;
                int before = Sent.Count;
                Center.Poll();
                foreach (FramePump pump in pumps) pump.Tick();
                Bitmaps += Sent.Skip(before).Count(m => m.StartsWith(Bitmap, StringComparison.Ordinal));
            }
        }

        public long Clock => clock;

        // the same with the look of the profile, and with a device whose answers wait until after the turn
        public void Turns(int turns)
        {
            for (int i = 0; i < turns; i++)
            {
                Run(1);
                while (Ports.Late.TryDequeue(out byte[]? answer)) Ports.Answer(Daw, answer);
                Profile.Poll();
            }
        }

        public void Pass(int milliseconds)
        {
            clock += milliseconds;
            Center.Poll();
        }

        public void Dispose()
        {
            Profile.Dispose();
            Center.Dispose();
        }
    }

    private sealed class DisplayPorts : IMidiPorts
    {
        public event Action<LiveMidiMessage>? Received
        {
            add { }
            remove { }
        }

        public event Action<string, byte[]>? SysExReceived;

        public event Action? Changed;

        public IReadOnlyList<MidiPortInfo> List { get; set; } = [];

        public IReadOnlyList<MidiPortInfo> Ports => List;

        public List<string> Sent { get; } = [];

        public bool Busy { get; set; }

        public bool IsBusy(string port) => Busy;

        public Queue<byte[]> Late { get; } = new();

        public bool Refuses { get; set; }

        public Action<byte[]>? WhenSent { get; set; }

        public bool Send(string port, ReadOnlySpan<byte> message)
        {
            byte[] bytes = message.ToArray();
            if (bytes[0] == 0xF0) WhenSent?.Invoke(bytes);
            if (Refuses) return false;
            Sent.Add(Convert.ToHexString(bytes).ToLowerInvariant());
            return true;
        }

        public void Answer(string port, byte[] message) => SysExReceived?.Invoke(port, message);

        public void Raise() => Changed?.Invoke();

        public void Unplug()
        {
            List = [];
            Raise();
        }
    }
}
