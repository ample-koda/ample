using System.IO;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>LK0, LK1, LK2: the monitor and its log, the transport for a device, and the choices in the settings file.</summary>
public sealed class MidiStudioTests
{
    private bool playing;
    private bool loaded;
    private double seconds;
    private double latency;
    private ProjectInfo? map;
    private WindowTransport? made;
    private readonly List<string> acts = [];

    private WindowTransport Transport() => made = new(new TransportHooks
    {
        Playing = () => playing,
        Loaded = () => loaded,
        Recording = () => false,
        Tempo = () => 90,
        Seconds = () => seconds,
        Latency = () => latency,
        Map = () => map,
        Play = () => acts.Add("play"),
        Stop = () =>
        {
            acts.Add("stop");
            (playing, loaded, seconds) = (false, false, 0);
        },
        Record = () => acts.Add("record"),
        SeekSeconds = s =>
        {
            acts.Add(FormattableString.Invariant($"seek {s:0.###}"));
            made!.Moved();   // as the window does for every jump
        },
    });

    [Fact]
    public void The_transport_tells_beats_and_plays_only_when_nothing_plays()
    {
        WindowTransport transport = Transport();
        transport.Play();
        (playing, loaded, seconds) = (true, true, 4);
        transport.Play();
        Assert.Equal(["play"], acts);
        Assert.Equal(6, transport.PositionBeats);   // 4 s at 90 BPM
        transport.Seek(3);
        Assert.Equal("seek 2", acts[^1]);
    }

    // 120 BPM in 4/4, 90 from bar 5 (8 s, beat 16), 3/4 from bar 9 (18.667 s, beat 32)
    [Fact]
    public void A_song_with_later_tempos_and_meters_tells_its_beats_and_jumps_by_its_map()
    {
        WindowTransport transport = Transport();
        map = Parser.Parse(SongMapStudioTests.Song, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData()).Project;
        (playing, loaded, seconds) = (true, true, 4);
        Assert.Equal((8.0, 120.0), (Math.Round(transport.HeardBeats, 3), transport.Tempo));
        seconds = 10;
        Assert.Equal((19.0, 90.0), (Math.Round(transport.HeardBeats, 3), transport.Tempo));   // 2 s after beat 16, at 90
        transport.Seek(35);
        Assert.Equal("seek 20.667", acts[^1]);   // bar 10: one bar of three beats after bar 9
        (double From, double To)? loop = TakeLoop.Of(true, true, (8, 10), 60, 0, 120, map);
        Assert.Equal((16.0, 19.0), (Math.Round(loop!.Value.From, 3), Math.Round(loop.Value.To, 3)));
    }

    [Fact]
    public void The_place_is_the_one_that_is_heard()
    {
        WindowTransport transport = Transport();
        (playing, loaded, seconds, latency) = (true, true, 4, 0.04);
        Assert.Equal(5.94, transport.PositionBeats, 9);   // 3.96 s at 90 BPM
        seconds = 0.02;
        Assert.Equal(0, transport.PositionBeats);
        Assert.Equal(-0.03, transport.HeardBeats, 9);
        playing = false;
        Assert.Equal(0.03, transport.PositionBeats, 9);   // paused: nothing is on its way
    }

    [Fact]
    public void Every_jump_is_told_once_also_one_of_the_window()
    {
        WindowTransport transport = Transport();
        (playing, loaded) = (true, true);
        transport.Refresh();
        int told = 0;
        transport.Changed += () => told++;
        transport.Seek(3);
        Assert.Equal(1, told);
        transport.Moved();   // the person dragged the slider
        Assert.Equal(2, told);
        (playing, loaded) = (false, false);
        transport.Refresh();
        Assert.Equal(3, told);
    }

    [Fact]
    public void A_place_chosen_before_the_song_is_loaded_is_used_when_it_starts()
    {
        WindowTransport transport = Transport();
        transport.Seek(3);
        Assert.Empty(acts);
        Assert.Equal(3, transport.PositionBeats);
        transport.Play();
        transport.Refresh();
        Assert.Equal(["play"], acts);   // it is still being built
        (playing, loaded) = (true, true);
        transport.Refresh();
        transport.Refresh();
        Assert.Equal(["play", "seek 2"], acts);
    }

    [Fact]
    public void A_change_is_told_once()
    {
        WindowTransport transport = Transport();
        transport.Refresh();
        int told = 0;
        transport.Changed += () => told++;
        transport.Refresh();
        Assert.Equal(0, told);
        playing = true;
        transport.Refresh();
        transport.Refresh();
        Assert.Equal(1, told);
    }

    [Fact]
    public void Start_stop_continue_and_the_position_of_a_device_do_what_MIDI_says()
    {
        TransportMessages messages = new(Transport());
        messages.Apply(LiveMidiKind.Stop, 0);
        Assert.Empty(acts);   // nothing plays
        messages.Apply(LiveMidiKind.Start, 0);
        Assert.Equal(["play"], acts);
        (playing, loaded, seconds) = (true, true, 4);
        messages.Apply(LiveMidiKind.Start, 0);
        Assert.Equal(["play", "seek 0"], acts);   // from the beginning again
        messages.Apply(LiveMidiKind.Stop, 0);
        loaded = true;
        messages.Apply(LiveMidiKind.Continue, 0);
        Assert.Equal(["play", "seek 0", "stop", "seek 4", "play"], acts);   // where it stopped
        playing = true;
        messages.Apply(LiveMidiKind.SongPosition, 24);
        Assert.Equal("seek 4", acts[^1]);   // 24 sixteenth notes are 6 beats, 4 s at 90 BPM
    }

    [Theory]
    [InlineData(0x90, 60, 100, "1.500\tKeys\tch 1\tnote on C4 (60) velocity 100\t90 3C 64")]
    [InlineData(0xB9, 64, 127, "1.500\tKeys\tch 10\tcontroller 64 value 127\tB9 40 7F")]
    [InlineData(0xE0, 0, 32, "1.500\tKeys\tch 1\tpitch bend -4096\tE0 00 20")]
    [InlineData(0xD0, 9, 0, "1.500\tKeys\tch 1\tchannel pressure 9\tD0 09")]
    [InlineData(0xF2, 16, 0, "1.500\tKeys\t-\tsong position 16\tF2 10 00")]
    [InlineData(0xFA, 0, 0, "1.500\tKeys\t-\tstart\tFA")]
    public void A_message_is_one_line_with_its_bytes(int status, int a, int b, string line) => Assert.Equal(line, MidiLines.Of(Of("Keys", status, a, b), 1.5));

    [Fact]
    public void The_monitor_writes_each_line_to_the_log_at_once_and_leaves_the_clock_out()
    {
        Backend machine = new();
        machine.In.Add("Keys");
        using MidiPorts ports = new(machine, watched: false, now: () => 2_000_000);
        using IDisposable open = ports.Open();
        StringWriter log = new() { NewLine = "\n" };
        using MidiMonitor monitor = new(ports, log, 0, 1_000_000);
        machine.Live("Keys").Send(0xF8);
        machine.Live("Keys").Send(0xFA);
        Assert.Equal(["2.000\tKeys\t-\tstart\tFA"], monitor.Take());
        Assert.Equal("2.000\tKeys\t-\tstart\tFA\n", log.ToString());
        monitor.ShowClock = true;
        machine.Live("Keys").Send(0xF8);
        machine.Live("Keys").SysEx(0xF0, 0x01, 0xF7);
        IReadOnlyList<string> lines = monitor.Take();
        Assert.Equal(2, lines.Count);
        Assert.EndsWith("system exclusive, 3 bytes\tF0 01 F7", lines[1], StringComparison.Ordinal);
        Assert.Empty(monitor.Take());
    }

    [Fact]
    public void The_monitor_does_not_grow_without_end_when_nobody_reads()
    {
        Backend machine = new();
        machine.In.Add("Keys");
        using MidiPorts ports = new(machine, watched: false);
        using IDisposable open = ports.Open();
        using MidiMonitor monitor = new(ports, null, 0, 1_000_000);
        for (int i = 0; i < MidiMonitor.MostWaiting + 5; i++) machine.Live("Keys").Send(0xFA);
        IReadOnlyList<string> lines = monitor.Take();
        Assert.Equal(MidiMonitor.MostWaiting + 1, lines.Count);
        Assert.Equal("5 messages were left out.", lines[^1]);
    }

    [Fact]
    public void The_choices_come_back_from_the_file_within_their_limits()
    {
        const string text = """
            {"Channel": 99, "KeysVelocity": "loud", "PadMaps": {"": {"40": 49, "x": 1, "200": 1, "41": 900}, "empty": {"x": 1}, "none": null},
            "OwnProgram": 500, "Ports": {"Keys": {"Role": "boss", "DelayMs": 9000,
            "Channel10IsDrums": false}, "Pads": {"Role": "off"}, "Nothing": null}, "Outputs": {"C:\\song": {"lead": {"Port": "Synth", "Channel": 40}, "bad": {"Port": ""}}, "none": null}}
            """;
        MidiSettings settings = JsonSerializer.Deserialize<MidiSettings>(text)!;
        settings.Normalize();
        Assert.Equal((16, "linear", 127), (settings.Channel, settings.KeysVelocity, settings.OwnProgram));
        Assert.Equal([new KeyValuePair<int, int>(40, 49)], settings.PadsOf(string.Empty));
        Assert.Equal([string.Empty], settings.PadMaps.Keys);
        Assert.Equal(["Keys", "Pads"], settings.Ports.Keys);
        Assert.Equal((null, 500, false), (settings.Ports["Keys"].ChosenRole(), settings.Ports["Keys"].DelayMs, settings.Ports["Keys"].Channel10IsDrums));
        Assert.Equal((MidiPortRole.Off, true), (settings.Ports["Pads"].ChosenRole(), settings.Ports["Pads"].Channel10IsDrums));   // drums unless it is switched off
        Assert.Equal(16, settings.Outputs["c:\\SONG"].Single().Value.Channel);
        Assert.Equal("lead", settings.Outputs["c:\\SONG"].Single().Key);
    }

    [Fact]
    public void A_kit_offers_the_voices_of_its_block_and_keeps_pads_of_its_own()
    {
        Ample.Language.AmpleDocument song = Song("drums beat {\n}\ndrum-voice own {\n  map \"60=clang; 36=boom\"\n}\ngm font {\n  channel 9\n}\n");
        Ample.Language.BlockNode Block(string name) => song.Blocks.First(b => b.Name == name);
        Assert.Equal(["kick", "snare", "hat", "open", "clap", "rim", "tom-low", "tom", "tom-hi", "crash", "ride"], KitPads.Of(Block("beat")).Select(v => v.Name));
        Assert.Equal(["boom", "snare", "hat"], KitPads.Of(Block("own")).Take(3).Select(v => v.Name));
        Assert.Contains(new KitVoice("clang", 60), KitPads.Of(Block("own")));
        Assert.Contains(new KitVoice("kick", 35), KitPads.Of(Block("own")));   // the note General MIDI also has for it
        Ample.Audio.Live.DrumKeys keys = Ample.Audio.Live.DrumKeys.Of(["tick", "kick"], new Dictionary<int, string>());
        // only the voices it has, in the order they are written and not that of the keys, each on a key that plays it
        Assert.Equal([new KitVoice("tick", 38), new KitVoice("kick", 36)], KitPads.Of(Block("own"), keys));
        Assert.Equal("tick", KitPads.NameOf(Block("own"), 37, keys));
        Assert.Equal("Crash Cymbal 1", KitPads.NameOf(Block("font"), 49));   // a SoundFont has no voices of its own
        Assert.Equal("crash", KitPads.NameOf(Block("beat"), 49));

        MidiSettings settings = new();
        string beat = KitPads.KeyOf("C:\\song", null, "beat"), own = KitPads.KeyOf("C:\\song", null, "own");
        settings.GivePad(beat, 40, 49);
        settings.GivePad(own, 40, 60);
        Assert.Equal((49, 60), (settings.PadsOf(beat)[40], settings.PadsOf(own)[40]));
        Assert.Empty(settings.PadsOf(string.Empty));
        settings.GivePad(beat, 40, 40);   // its own note again
        Assert.Equal([own], settings.PadMaps.Keys);
        for (int i = 0; i < MidiSettings.MostKits + 36; i++) settings.GivePad("kit" + i, 36, 38);
        Assert.Equal(MidiSettings.MostKits, settings.PadMaps.Count);
        Assert.Equal(38, settings.PadsOf("kit" + (MidiSettings.MostKits + 35))[36]);   // the oldest ones went
    }

    [Theory]
    [InlineData(true, false, null, 0.0, null, null)]   // the player without a loop
    [InlineData(true, true, null, 0.0, 0.0, 16.0)]   // the whole song of 8 s at 120 BPM
    [InlineData(true, true, 2.0, 0.0, 4.0, 8.0)]   // a region from 2 s to 4 s
    [InlineData(false, true, 2.0, 0.0, null, null)]   // nothing plays
    [InlineData(false, false, null, 6.0, 0.0, 12.0)]   // Fuse goes round in its take, whatever the switch says
    public void The_loop_of_a_take_is_the_loop_that_plays(bool built, bool on, double? region, double fuse, double? from, double? to)
    {
        (double, double)? loop = TakeLoop.Of(built, on, region is { } at ? (at, at + 2) : null, 8, fuse, 120);
        Assert.Equal(from is { } f ? (f, to!.Value) : null, loop);
    }

    [Fact]
    public void Many_ports_in_the_file_are_cut_off()
    {
        MidiSettings settings = new() { Ports = Enumerable.Range(0, 500).ToDictionary(i => "p" + i, _ => new MidiPortSettings()) };
        settings.Normalize();
        Assert.Equal(MidiSettings.MostPorts, settings.Ports.Count);
    }

    [Fact]
    public void The_status_line_names_the_keyboards_and_every_port_that_is_busy()
    {
        MidiPortInfo[] ports =
        [
            new("Keys", MidiPortRole.Keyboard, true, null), new("Buttons", MidiPortRole.Control, true, null),
            new("Taken", MidiPortRole.Keyboard, false, "In use by another program."), new("Synth", MidiPortRole.Off, true, null),
        ];
        string[] inputs = ["Keys", "Buttons", "Taken"];
        Assert.Equal("MIDI in: Keys (channel 2). Taken: In use by another program.", MainWindow.MidiStateText(ports, inputs, 2));
        Assert.Equal("MIDI in is on; no keyboard is open.", MainWindow.MidiStateText([], [], 0));
    }

    [Fact]
    public void General_MIDI_has_47_drums_from_note_35_to_81()
    {
        Assert.Equal(47, GmDrums.Names.Count);
        Assert.Equal("Bass Drum 1", GmDrums.NameOf(36));
        Assert.Equal("Closed Hi-Hat", GmDrums.NameOf(42));
        Assert.Equal("Crash Cymbal 1", GmDrums.NameOf(49));
        Assert.Equal("Open Triangle", GmDrums.NameOf(81));
        Assert.Equal("C-1", GmDrums.NameOf(0));
    }
}
