using Ample.Language;
using Ample.Serendipity.MidiLive;
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>LK1 and LK3: the one way from a key to a sound. One destination per message, a note off where its note on went, pads to the drums, the pedal per channel.</summary>
public sealed class InputRouterTests
{
    private const string Keys = "Keys";
    private readonly Chain chain = new();
    private readonly HeardTake take = new();
    private readonly Sound bass = new();
    private readonly Sound kit = new();
    private readonly InputRouter router;

    public InputRouterTests()
    {
        router = new InputRouter(chain, take);
        router.SetSounds(bass, "bassline", kit, "beat");
    }

    [Fact]
    public void The_screen_the_computer_keys_and_a_MIDI_keyboard_give_the_same_sound_and_the_same_take()
    {
        foreach (string port in new[] { LivePorts.Screen, LivePorts.Computer, Keys })
        {
            bass.Heard.Clear();
            take.Heard.Clear();
            Assert.True(router.Hear(Of(port, 0x90, 60, 100)));
            Assert.True(router.Hear(Of(port, 0x80, 60)));
            Assert.Equal(["on 1 60 100", "off 1 60"], bass.Heard);
            Assert.Equal(["NoteOn 60 100 Melody bassline", "NoteOff 60 0 Melody bassline"], take.Lines);
        }
    }

    [Fact]
    public void A_chord_of_ten_notes_sounds_with_ten_notes()
    {
        for (int i = 0; i < 10; i++) router.Hear(Of(Keys, 0x90, 48 + i, 100));
        Assert.Equal(10, bass.Heard.Count);
        Assert.Equal(10, router.Sounding);
        for (int i = 0; i < 10; i++) router.Hear(Of(Keys, 0x90, 48 + i, 0));
        Assert.Equal(0, router.Sounding);
        Assert.Equal(10, bass.Heard.Count(h => h.StartsWith("off", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_Fuse_chain_plays_the_note_when_it_can_and_nothing_else_does()
    {
        chain.Playing = true;
        Assert.True(router.Hear(Of(Keys, 0x90, 60, 100)));
        chain.Playing = false;   // the chain stops while the key is down
        router.Hear(Of(Keys, 0x80, 60));
        Assert.Equal(["on 60 100", "off 60"], chain.Heard);
        Assert.Empty(bass.Heard);
        router.Hear(Of(Keys, 0x90, 60, 100));
        chain.Playing = true;   // and starts while one is down that the bass plays
        router.Hear(Of(Keys, 0x80, 60));
        Assert.Equal(["on 1 60 100", "off 1 60"], bass.Heard);
    }

    [Fact]
    public void Pads_play_the_drums_while_the_keys_play_the_chosen_block()
    {
        chain.Playing = true;
        router.Hear(Of(Keys, 0x99, 36, 110));
        chain.Playing = false;
        router.Hear(Of(Keys, 0x90, 36, 90));
        router.Hear(Of(Keys, 0x89, 36));
        Assert.Equal(["on 10 36 110", "off 10 36"], kit.Heard);   // not the chain: a pad is a drum (B3)
        Assert.Equal(["on 1 36 90"], bass.Heard);
        Assert.Equal(["NoteOn 36 110 Drums beat", "NoteOn 36 90 Melody bassline", "NoteOff 36 0 Drums beat"], take.Lines);
    }

    [Fact]
    public void Pads_follow_the_chosen_block_for_the_port_that_says_so()
    {
        router.SetOptions(new RouterOptions { Rules = new Dictionary<string, PortRules> { [Keys] = new() { Channel10IsDrums = false } } });
        router.Hear(Of(Keys, 0x99, 36, 110));
        router.Hear(Of("Other", 0x99, 38, 110));
        Assert.Equal(["on 10 36 110"], bass.Heard);
        Assert.Equal(["on 10 38 110"], kit.Heard);
    }

    [Fact]
    public void A_pad_plays_the_drum_it_is_given_and_lets_go_of_that_one_after_a_change()
    {
        router.SetOptions(new RouterOptions { Pads = new Dictionary<int, int> { [40] = 49 } });
        router.Hear(Of(Keys, 0x99, 40, 100));
        router.SetOptions(new RouterOptions());
        router.Hear(Of(Keys, 0x89, 40));
        router.Hear(Of(Keys, 0x90, 40, 100));   // the keys have no pad map
        Assert.Equal(["on 10 49 100", "off 10 49"], kit.Heard);
        Assert.Equal(["on 1 40 100"], bass.Heard);
        Assert.Equal(49, take.Heard[0].Message.Number);
    }

    [Fact]
    public void A_note_ends_on_the_sound_it_started_on_after_a_change_of_block()
    {
        Sound lead = new();
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x90, 64, 100));
        router.SetSounds(lead, "lead", kit, "beat");
        router.Hear(Of(Keys, 0x80, 60));
        Assert.Equal(["on 1 60 100", "on 1 64 100", "off 1 60"], bass.Heard);
        router.Hear(Of(Keys, 0x80, 64));
        Assert.Equal(["off 1 64", "all off"], bass.Heard[^2..]);   // its last note is over: bend and controllers go back
        Assert.Empty(lead.Heard);
        Assert.Equal("NoteOff 64 0 Melody bassline", take.Lines.Last());
    }

    [Fact]
    public void A_note_ends_after_the_channel_that_is_listened_to_changed()
    {
        router.Hear(Of(Keys, 0x91, 60, 100));
        router.SetOptions(new RouterOptions { Channel = 1 });
        Assert.False(router.Hear(Of(Keys, 0x91, 62, 100)));   // not listened to
        router.Hear(Of(Keys, 0x81, 60));
        Assert.Equal(["on 2 60 100", "off 2 60"], bass.Heard);
        Assert.Equal(0, router.Sounding);
    }

    [Fact]
    public void The_pedal_holds_the_notes_of_its_own_channel_and_port()
    {
        router.Hear(Of(Keys, 0xB0, 64, 127));
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x99, 36, 100));
        router.Hear(Of("Other", 0x90, 72, 100));
        router.Hear(Of(Keys, 0x80, 60));
        router.Hear(Of(Keys, 0x89, 36));
        router.Hear(Of("Other", 0x80, 72));
        Assert.Equal(["on 10 36 100", "off 10 36"], kit.Heard);   // B12: a pad is not held by the pedal of the keys
        Assert.Equal(["on 1 60 100", "on 1 72 100", "off 1 72"], bass.Heard);
        router.Hear(Of(Keys, 0xB0, 64, 0));
        Assert.Equal("off 1 60", bass.Heard[^1]);
        Assert.DoesNotContain(bass.Heard, h => h.StartsWith("control", StringComparison.Ordinal));   // the router holds the notes, the sound does not hold them again
    }

    [Fact]
    public void A_port_can_have_its_own_rules_for_the_pedal_and_for_what_is_learned()
    {
        // one channel per note: the pedal of channel 1 holds them all, and a controller of another channel belongs to its note
        PortRules own = new() { Channel10IsDrums = false, PedalHolds = (pedal, note) => pedal == 1 || pedal == note, Learnable = m => m.Channel == 1 };
        router.SetOptions(new RouterOptions { Rules = new Dictionary<string, PortRules> { [Keys] = own } });
        using IDisposable learn = router.Capture(m => m is { Kind: LiveMidiKind.Control, Number: 74 });
        router.Hear(Of(Keys, 0xB0, 64, 127));
        router.Hear(Of(Keys, 0x92, 60, 100));
        router.Hear(Of(Keys, 0xB2, 74, 30));
        router.Hear(Of(Keys, 0xB0, 74, 31));   // learned
        router.Hear(Of(Keys, 0x82, 60));
        Assert.Equal(["on 3 60 100", "control 3 74 30"], bass.Heard);
        router.Hear(Of(Keys, 0xB2, 64, 127));
        router.Hear(Of(Keys, 0xB0, 64, 0));
        Assert.Equal(1, router.Sounding);   // its own pedal is still down
        router.Hear(Of(Keys, 0xB2, 64, 0));
        Assert.Equal("off 3 60", bass.Heard[^1]);
    }

    [Fact]
    public void The_take_hears_the_keys_as_they_were_played_and_the_pedal_as_a_controller()
    {
        router.Hear(Of(Keys, 0xB0, 64, 127));
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x80, 60, 0, ticks: 5));
        router.Hear(Of(Keys, 0xB0, 64, 0, ticks: 9));
        Assert.Equal(["Control 64 127 Melody bassline", "NoteOn 60 100 Melody bassline", "NoteOff 60 0 Melody bassline", "Control 64 0 Melody bassline"], take.Lines);
        Assert.Equal(5, take.Heard[2].Message.Ticks);
    }

    [Fact]
    public void A_key_struck_again_under_the_pedal_ends_its_first_note_and_stays_when_the_pedal_goes_up_while_it_is_down()
    {
        router.Hear(Of(Keys, 0xB0, 64, 127));
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x80, 60));
        router.Hear(Of(Keys, 0x90, 60, 90));
        router.Hear(Of(Keys, 0xB0, 64, 0));
        Assert.Equal(["on 1 60 100", "off 1 60", "on 1 60 90"], bass.Heard);
        router.Hear(Of(Keys, 0x80, 60));
        Assert.Equal(4, bass.Heard.Count);
    }

    [Fact]
    public void All_notes_off_ends_what_the_keys_and_the_pedal_hold_and_puts_everything_back()
    {
        router.Hear(Of(Keys, 0xB0, 64, 127));
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x80, 60));
        router.Hear(Of(LivePorts.Screen, 0x90, 64, 100));
        router.Hear(Of(Keys, 0x99, 36, 100));
        router.AllNotesOff();
        Assert.Equal(0, router.Sounding);
        Assert.Equal(["off 1 60", "off 1 64"], bass.Heard.Where(h => h.StartsWith("off", StringComparison.Ordinal)).Order());
        Assert.Equal("all off", bass.Heard[^1]);
        Assert.Equal(["on 10 36 100", "off 10 36", "all off"], kit.Heard);
        Assert.Equal("rest", chain.Heard[^1]);
        Assert.False(router.Hear(Of(LivePorts.Screen, 0x80, 64)));   // the key goes up later: nothing is left of it
        router.Hear(Of(Keys, 0x90, 62, 100));
        router.Hear(Of(Keys, 0x80, 62));
        Assert.Equal(0, router.Sounding);   // the pedal is up until it is pressed again
    }

    // the key is up and only the pedal holds the note: a take that does not hear the pedal go up makes the note last to its end
    [Theory]
    [InlineData("gone")]
    [InlineData("panic")]
    [InlineData("stop")]
    [InlineData("123")]
    [InlineData("120")]
    public void The_take_hears_the_pedal_go_up_when_its_notes_are_ended_for_it(string how)
    {
        router.Hear(Of(Keys, 0xB0, 64, 127));
        router.Hear(Of("Other", 0xB0, 64, 127));
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x90, 62, 100));
        router.Hear(Of(Keys, 0x80, 60));
        int before = take.Heard.Count;
        switch (how)
        {
            case "gone": router.PortGone(Keys); break;
            case "panic": router.AllSoundOff(); break;
            case "stop": router.AllNotesOff(); break;
            default: router.Hear(Of(Keys, 0xB0, int.Parse(how, System.Globalization.CultureInfo.InvariantCulture), 0, ticks: 9)); break;
        }

        RoutedMidi[] after = [.. take.Heard.Skip(before)];
        RoutedMidi off = Assert.Single(after, r => r.Message.Kind == LiveMidiKind.NoteOff);
        Assert.Equal(62, off.Message.Number);
        RoutedMidi up = Assert.Single(after, r => r.Message is { Kind: LiveMidiKind.Control, Number: 64, Port: Keys });
        Assert.Equal((0, off.Message.Ticks, "bassline"), (up.Message.Value, up.Message.Ticks, up.Block));
        bool all = how is "panic" or "stop";
        Assert.Equal(all ? 2 : 1, after.Count(r => r.Message.Kind == LiveMidiKind.Control));   // the pedal of another device goes up only with all of them
        int heard = take.Heard.Count;
        router.PortGone(Keys);
        Assert.Equal(heard, take.Heard.Count);   // it was up already
    }

    [Theory]
    [InlineData(123)]
    [InlineData(120)]
    public void All_notes_off_of_a_device_is_for_its_own_channel(int controller)
    {
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x91, 61, 100));
        router.Hear(Of(Keys, 0xB0, controller, 0));
        Assert.Equal(["on 1 60 100", "on 2 61 100", "off 1 60"], bass.Heard);
    }

    [Fact]
    public void A_message_has_one_destination_profile_then_learn_then_music()
    {
        List<string> order = [];
        router.SetProfiles([new Device(m =>
        {
            order.Add("profile " + m.Number);
            return m.Number == 1;
        })]);
        using IDisposable learn = router.Capture(m =>
        {
            order.Add("learn " + m.Number);
            return m.Number == 2;
        });
        for (int pitch = 1; pitch <= 3; pitch++) Assert.True(router.Hear(Of(Keys, 0x90, pitch, 100)));
        Assert.Equal(["profile 1", "profile 2", "learn 2", "profile 3", "learn 3"], order);
        Assert.Equal(["on 1 3 100"], bass.Heard);
        router.Hear(Of(LivePorts.Screen, 0x90, 1, 100));   // the keys of the Studio are no device
        Assert.Equal(5, order.Count);
        learn.Dispose();
        router.Hear(Of(Keys, 0x90, 2, 100));
        Assert.Equal("on 1 2 100", bass.Heard[^1]);
    }

    [Fact]
    public void A_note_that_sounds_ends_also_when_its_key_is_learned_or_taken_by_a_device_meanwhile()
    {
        router.Hear(Of(Keys, 0x90, 60, 100));
        using IDisposable learn = router.Capture(_ => true);
        router.SetProfiles([new Device(_ => true)]);
        router.Hear(Of(Keys, 0x80, 60));
        Assert.Equal(["on 1 60 100", "off 1 60"], bass.Heard);
    }

    [Fact]
    public void Buttons_are_not_music_but_can_be_learned_and_nothing_plays_while_MIDI_in_is_off()
    {
        InputRouter withRoles = new(roleOf: port => port == "Buttons" ? MidiPortRole.Control : MidiPortRole.Keyboard);
        withRoles.SetSounds(bass, null, kit, null);
        List<int> learned = [];
        using IDisposable learn = withRoles.Capture(m =>
        {
            if (m.Kind == LiveMidiKind.Control) learned.Add(m.Number);
            return m.Kind == LiveMidiKind.Control;
        });
        Assert.False(withRoles.Hear(Of("Buttons", 0x90, 96, 100)));   // B5
        withRoles.Hear(Of("Buttons", 0xBF, 21, 100));
        Assert.Empty(bass.Heard);
        Assert.Equal([21], learned);
        withRoles.SetOptions(new RouterOptions { PortsPlay = false });
        Assert.False(withRoles.Hear(Of(Keys, 0x90, 60, 100)));
        Assert.True(withRoles.Hear(Of(LivePorts.Screen, 0x90, 60, 100)));   // the keys on the screen always play
        Assert.Equal(["on 1 60 100"], bass.Heard);
    }

    [Fact]
    public void The_wheel_the_modulation_and_the_pressure_reach_the_sound_of_their_channel()
    {
        router.Hear(Of(Keys, 0xE0, 127, 127));
        router.BendRange = 12;
        router.Hear(Of(Keys, 0xE0, 0, 96));   // 96 * 128 = 12288, half way up: 6 of 12 semitones
        router.Hear(Of(Keys, 0xB0, 1, 50));
        router.Hear(Of(Keys, 0xD0, 70));
        router.Hear(Of(Keys, 0xE9, 0, 64));
        Assert.Equal(["bend 1 2", "bend 1 6", "control 1 1 50", "pressure 1 -1 70"], bass.Heard);
        Assert.Equal(["bend 10 0"], kit.Heard);
        Assert.Equal(["bend 1 2", "bend 1 6"], chain.Heard);   // the wheel of the pads does not bend the melody
        Assert.Equal(5, take.Heard.Count);
    }

    [Fact]
    public void The_wheel_on_the_screen_bends_the_keys_of_a_device_on_another_channel_and_not_the_drums()
    {
        router.Hear(Of(Keys, 0x92, 60, 100));   // a key on channel 3
        router.Hear(Of(Keys, 0x99, 36, 100));
        router.Hear(Of(LivePorts.Screen, 0xE0, 127, 127));
        Assert.Contains("bend 1 2", bass.Heard);
        Assert.Contains("bend 3 2", bass.Heard);
        Assert.DoesNotContain("bend 16 2", bass.Heard);   // a take that is listened to
        Assert.Equal(["on 10 36 100"], kit.Heard);
        Assert.Equal(["bend 1 2"], chain.Heard);
        Sound lead = new();
        router.SetSounds(lead, "lead", kit, "beat");
        router.Hear(Of(LivePorts.Screen, 0xE0, 0, 64));   // it springs back, also for the key that still sounds on the block before
        Assert.Equal("bend 3 0", bass.Heard[^1]);
        Assert.Contains("bend 3 0", lead.Heard);
    }

    [Fact]
    public void Pressure_on_a_pad_reaches_the_drum_that_sounds()
    {
        router.SetOptions(new RouterOptions { Pads = new Dictionary<int, int> { [40] = 49 } });
        Assert.False(router.Hear(Of(Keys, 0xA9, 40, 90)));   // no pad is down
        router.Hear(Of(Keys, 0x99, 40, 100));
        router.Hear(Of(Keys, 0xA9, 40, 90));
        Assert.Equal(["on 10 49 100", "pressure 10 49 90"], kit.Heard);
    }

    [Fact]
    public void A_bend_reaches_a_held_note_of_the_block_before_and_a_sound_out_of_use_goes_back_to_rest()
    {
        Sound lead = new();
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.SetSounds(lead, "lead", kit, "beat");
        router.Hear(Of(Keys, 0xE0, 0, 0));
        Assert.Equal("bend 1 -2", bass.Heard[^1]);
        Assert.Equal(["bend 1 -2"], lead.Heard);
        router.SetSounds(null, null, kit, "beat");
        Assert.Equal("all off", lead.Heard[^1]);   // nothing sounds on it: it does not start bent the next time
        Assert.NotEqual("all off", bass.Heard[^1]);   // this one still sounds
    }

    [Fact]
    public void A_port_that_goes_lets_go_of_its_notes_its_wheel_and_its_modulation()
    {
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of("Other", 0x90, 72, 100));
        router.Hear(Of(Keys, 0xE0, 127, 127));
        router.Hear(Of(Keys, 0xB0, 1, 50));
        bass.Heard.Clear();
        router.PortGone(Keys);
        Assert.Equal(["off 1 60", "bend 1 0", "control 1 1 0"], bass.Heard);
        Assert.Equal(1, router.Sounding);
        router.PortGone(Keys);
        router.PortGone("Never seen");
        Assert.Equal(3, bass.Heard.Count);
    }

    [Fact]
    public void Start_stop_and_the_clock_of_a_device_go_to_the_transport()
    {
        List<LiveMidiKind> heard = [];
        router.Transport += m => heard.Add(m.Kind);
        foreach (int status in new[] { 0xFA, 0xF8, 0xFC, 0xFB }) router.Hear(Of(Keys, status));
        router.Hear(Of(Keys, 0xF2, 16, 0));
        Assert.Equal([LiveMidiKind.Start, LiveMidiKind.Clock, LiveMidiKind.Stop, LiveMidiKind.Continue, LiveMidiKind.SongPosition], heard);
        Assert.Empty(take.Heard);
    }

    [Fact]
    public void The_velocity_of_the_keys_and_of_the_pads_have_their_own_curve()
    {
        router.SetOptions(new RouterOptions { KeysVelocity = VelocityCurves.Soft, PadsVelocity = VelocityCurves.Fixed });
        router.Hear(Of(Keys, 0x90, 60, 64));
        router.Hear(Of(Keys, 0x99, 36, 12));
        Assert.Equal(["on 1 60 90"], bass.Heard);   // 1 + 126 * sqrt(63 / 126) = 90.1
        Assert.Equal(["on 10 36 100"], kit.Heard);
        Assert.Equal(90, take.Heard[0].Message.Value);
    }

    [Theory]
    [InlineData("linear", 1, 1)]
    [InlineData("linear", 127, 127)]
    [InlineData("soft", 1, 1)]
    [InlineData("soft", 127, 127)]
    [InlineData("hard", 1, 1)]
    [InlineData("hard", 64, 33)]   // 1 + 126 * 0.25 = 32.5
    [InlineData("hard", 127, 127)]
    [InlineData("fixed", 1, 100)]
    [InlineData("nonsense", 50, 50)]
    public void A_velocity_curve_keeps_its_ends(string curve, int hit, int sounds) => Assert.Equal(sounds, VelocityCurves.Table(curve)[hit]);

    [Fact]
    public void The_keys_on_the_screen_light_for_what_sounds()
    {
        List<string> lit = [];
        router.Sounded += (port, pitch, on) => lit.Add($"{port} {pitch} {on}");
        router.Hear(Of(Keys, 0xB0, 64, 127));
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.Hear(Of(Keys, 0x80, 60));
        Assert.Equal(["Keys 60 True"], lit);   // the pedal holds it
        router.Hear(Of(Keys, 0xB0, 64, 0));
        Assert.Equal(["Keys 60 True", "Keys 60 False"], lit);
    }

    [Fact]
    public void A_note_without_a_sound_is_told_to_the_caller_and_still_recorded()
    {
        router.SetSounds(null, null, null, null);
        Assert.False(router.Hear(Of(LivePorts.Screen, 0x90, 60, 100)));   // the keyboard then plays its own sound
        Assert.True(router.Hear(Of(LivePorts.Screen, 0x80, 60)));
        Assert.Equal(2, take.Heard.Count);
    }

    [Fact]
    public void A_note_makes_no_garbage()
    {
        InputRouter quiet = new(roleOf: _ => MidiPortRole.Keyboard);
        quiet.SetSounds(new Silent(), null, new Silent(), null);
        void Play()
        {
            for (int i = 0; i < 100; i++)
            {
                quiet.Hear(Of(Keys, 0xB0, 64, 127));
                quiet.Hear(Of(Keys, 0x90, 30 + (i % 60), 100));
                quiet.Hear(Of(Keys, 0xE0, i, 64));
                quiet.Hear(Of(Keys, 0xB0, 1, i));
                quiet.Hear(Of(Keys, 0x80, 30 + (i % 60)));
                quiet.Hear(Of(Keys, 0xB0, 64, 0));
            }
        }

        Play();   // the first message of a port makes its place, and the code is compiled
        long before = GC.GetAllocatedBytesForCurrentThread();
        Play();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void The_pads_play_the_chosen_drums_or_the_first_drums_of_the_song()
    {
        AmpleDocument song = Song("bass low {\n}\ndrums beat {\n}\ndrums fills {\n}\n");
        Assert.Equal("beat", MainWindow.DrumBlockOf(song, "low"));
        Assert.Equal("fills", MainWindow.DrumBlockOf(song, "fills"));
        Assert.Equal("beat", MainWindow.DrumBlockOf(song, null));
        Assert.Null(MainWindow.DrumBlockOf(Song("bass low {\n}\n"), "low"));
        Assert.Null(MainWindow.DrumBlockOf(null, null));
        AmpleDocument voices = Song("drums beat {\n}\ndrum-voice snap {\n}\n");
        Assert.Equal("snap", MainWindow.DrumBlockOf(voices, "snap"));   // the same rule as the sound: a drum voice plays from the pads too
    }

    private sealed class Silent : ILiveInstrument
    {
        public void NoteOn(int channel, int pitch, int velocity, long ticks)
        {
        }

        public void NoteOff(int channel, int pitch, long ticks)
        {
        }

        public void Bend(int channel, double semitones)
        {
        }

        public void Control(int channel, int controller, int value)
        {
        }

        public void Pressure(int channel, int pitch, int value)
        {
        }

        public void AllNotesOff()
        {
        }
    }

    [Fact]
    public void The_panic_button_ends_the_notes_and_silences_what_still_rings()
    {
        router.Hear(Of(Keys, 0x90, 60, 100));
        router.AllSoundOff();
        Assert.Equal(0, router.Sounding);
        Assert.Equal(["on 1 60 100", "off 1 60", "all sound off"], bass.Heard);
    }

    private sealed class Pattern : ILiveFront
    {
        public List<string> Heard { get; } = [];

        public void NoteOn(int channel, int pitch, int velocity, long ticks) => Heard.Add($"on {channel} {pitch} {velocity}");

        public void NoteOff(int channel, int pitch, long ticks) => Heard.Add($"off {channel} {pitch}");

        public void Program(int channel, int program) => Heard.Add($"program {channel} {program}");

        public void Bend(int channel, double semitones) => Heard.Add("bend");

        public void Control(int channel, int controller, int value) => Heard.Add("control");

        public void Pressure(int channel, int pitch, int value) => Heard.Add("pressure");

        public void AllNotesOff() => Heard.Add("all off");
    }

    // a pattern of the Tracker plays and writes the notes itself (before, MidiHub gave them to it and the window left them alone)
    [Fact]
    public void A_view_that_has_the_keyboard_takes_the_notes_before_the_melody_and_the_drums()
    {
        Pattern pattern = new();
        Sound melody = new(), drums = new();
        InputRouter desk = new();
        desk.SetSounds(melody, null, drums, null);
        List<int> lit = [];
        desk.Sounded += (_, pitch, _) => lit.Add(pitch);
        desk.SetFront(pattern);
        desk.Hear(Of("Keys", 0x90, 60, 100));
        desk.Hear(Of("Keys", 0x99, 36, 90));   // a pad: its own note, no drum
        desk.Hear(Of(LivePorts.Screen, 0x90, 64, 80));
        desk.Hear(Of("Keys", 0xC0, 5));
        desk.Hear(Of("Keys", 0xA0, 60, 50));
        desk.Hear(Of("Keys", 0x80, 60));
        Assert.Equal(["on 1 60 100", "on 10 36 90", "on 1 64 80", "program 1 5", "off 1 60"], pattern.Heard);
        Assert.Empty(melody.Heard.Concat(drums.Heard));
        Assert.Empty(lit);
    }

    [Fact]
    public void A_note_of_that_view_ends_there_after_the_view_lost_the_keyboard_the_pedal_and_the_device()
    {
        Pattern pattern = new(), other = new();
        Sound melody = new();
        InputRouter desk = new();
        desk.SetSounds(melody, null, null, null);
        desk.SetFront(pattern);
        desk.Hear(Of("Keys", 0x90, 60, 100));
        desk.Hear(Of("Keys", 0x90, 62, 100));
        desk.Hear(Of("Keys", 0xB0, 64, 127));
        desk.Hear(Of("Keys", 0x80, 60));
        Assert.DoesNotContain("off 1 60", pattern.Heard);   // the pedal holds it
        desk.DropFront(other);   // another view that lets go takes nothing from this one
        desk.DropFront(pattern);
        desk.Hear(Of("Keys", 0x90, 64, 100));
        Assert.Contains("on 1 64 100", melody.Heard);
        desk.Hear(Of("Keys", 0xB0, 64, 0));
        Assert.Contains("off 1 60", pattern.Heard);
        desk.PortGone("Keys");
        Assert.Contains("off 1 62", pattern.Heard);
        desk.SetFront(pattern);
        desk.Hear(Of("Keys", 0x90, 65, 100));
        desk.AllNotesOff();
        Assert.Equal("off 1 65", pattern.Heard[^1]);
        Assert.DoesNotContain(pattern.Heard, h => h is "all off" or "control" or "bend");
    }
}
