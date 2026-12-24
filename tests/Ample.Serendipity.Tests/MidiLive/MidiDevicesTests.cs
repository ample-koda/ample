using System.Text;
using System.Windows;
using System.Windows.Media;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;
#if EXPERIMENTAL
using Ample.Serendipity.Performance;
#endif
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>The rules behind the MIDI panels: devices of ports, their status, the clock, presets, the error of a clip, the touch per device, and high contrast. Pure.</summary>
public sealed class MidiDevicesTests
{
    private static readonly string[] Backs = ["Back", "Chrome", "Field", "Panel", "PopupBack", "Selection", "Hover", "StatusBack"];
    private static readonly string[] Texts = ["Text", "Muted"];
    private static readonly string[] Lines = ["Line", "FocusLine", "Accent"];

    private const string Keys = "Launchkey Mini MK4 37", Buttons = "MIDIIN2 (Launchkey Mini MK4 37)", ButtonsOut = "MIDIOUT2 (Launchkey Mini MK4 37)";

    private static MidiPortInfo Port(string name, MidiPortRole role = MidiPortRole.Keyboard, string? error = null) => new(name, role, true, error);

    private static IReadOnlyList<MidiDevice> Group(IReadOnlyList<MidiPortInfo> inputs, IReadOnlyList<string>? outputs = null, IEnumerable<string>? known = null) =>
        MidiDevices.Group(inputs, [.. inputs.Select(p => p.Name)], outputs ?? [], known);

    [Fact]
    public void The_two_ports_of_a_Launchkey_are_one_device()
    {
        MidiDevice device = Assert.Single(Group([Port(Buttons, MidiPortRole.Control), Port(Keys)], [ButtonsOut, Keys]));
        Assert.Equal((Keys, "Launchkey", true), (device.Name, device.Profile, device.There));
        Assert.Equal([Keys, Buttons], device.Inputs.Select(p => p.Name));   // the keys first, whatever the order of Windows
        Assert.Equal((Keys, Keys), (device.Key, device.MusicOutput));
        Assert.Equal(["Keys and pads", "Buttons, lights and display"], device.Inputs.Select(p => MidiDevices.PartOf(device, p.Name)));
    }

    [Fact]
    public void A_device_can_have_a_profile_by_choice_or_be_a_plain_keyboard()
    {
        Assert.Null(MidiDevices.Group([Port(Keys)], [Keys], [], profiled: _ => false).Single().Profile);
        Assert.Equal("Launchkey", MidiDevices.Group([Port("USB MIDI")], ["USB MIDI"], [], profiled: _ => true).Single().Profile);
    }

    [Fact]
    public void A_name_that_Windows_cut_off_still_finds_its_device()
    {
        const string name = "A Keyboard With A Very Long Nam", second = "MIDIIN2 (A Keyboard With A Very";
        Assert.Equal(31, name.Length);
        Assert.Equal(31, second.Length);
        Assert.Single(Group([Port(name), Port(second)]));
        // two plain names that only begin alike are two devices
        Assert.Equal(2, Group([Port("A Keyboard With A Very Long Nam"), Port("A Keyboard With A Very Long Na")]).Count);
    }

    [Theory]
    [InlineData(new[] { "2- Stage Piano" }, new[] { "Stage Piano" })]
    [InlineData(new[] { "Stage Piano", "2- Stage Piano" }, new[] { "Stage Piano", "2- Stage Piano" })]   // two of them: the number tells them apart
    [InlineData(new[] { "Keys", "Keys (2)" }, new[] { "Keys", "Keys (2)" })]
    [InlineData(new[] { "Agjpqy ÉÅ" }, new[] { "Agjpqy ÉÅ" })]
    public void The_count_of_Windows_is_shown_only_when_it_is_needed(string[] ports, string[] names) =>
        Assert.Equal(names, Group([.. ports.Select(p => Port(p))]).Select(d => d.Name));

    [Fact]
    public void A_device_that_was_used_stays_in_the_list_and_the_list_has_an_end()
    {
        IReadOnlyList<MidiDevice> devices = Group([Port("Piano")], known: ["Piano", Keys, Buttons]);
        Assert.Equal([("Piano", true), (Keys, false)], devices.Select(d => (d.Name, d.There)));
        Assert.Equal(DeviceStatus.NotConnected, MidiDevices.StatusOf(devices[1], new DeviceFacts(true)));
        Assert.Equal(MidiDevices.Most, Group([], known: Enumerable.Range(0, 500).Select(i => "Box " + i)).Count);
    }

    [Fact]
    public void The_status_is_that_of_the_worst_port_and_off_is_no_fault()
    {
        const string busy = "In use by another program.";
        DeviceStatus Of(MidiPortInfo keys, MidiPortInfo buttons, DeviceFacts facts) => MidiDevices.StatusOf(Group([keys, buttons]).Single(), facts);
        MidiPortInfo good = Port(Buttons, MidiPortRole.Control), bad = Port(Buttons, MidiPortRole.Control, busy), off = Port(Buttons, MidiPortRole.Off);
        DeviceFacts on = new(true);
        Assert.Equal(DeviceStatus.Connected, Of(Port(Keys), good, on));
        Assert.Equal(DeviceStatus.Active, Of(Port(Keys), good, on with { Active = true }));
        Assert.Equal(DeviceStatus.Partial, Of(Port(Keys), bad, on));
        Assert.Equal(DeviceStatus.Busy, Of(Port(Keys, error: busy), good, on));
        Assert.Equal(DeviceStatus.Connected, Of(Port(Keys), off, on));
        Assert.Equal(DeviceStatus.Off, Of(Port(Keys, MidiPortRole.Off), off, on));
        Assert.Equal(DeviceStatus.Ready, Of(Port(Keys), good, new DeviceFacts(false)));
        Assert.Equal(DeviceStatus.Failed, Of(Port(Keys), good, on with { ProfileFault = "Stopped: it" }));
    }

    [Fact]
    public void Every_fault_says_what_to_do_or_what_still_works()
    {
        MidiDevice device = Group([Port(Keys, error: "In use by another program."), Port(Buttons, MidiPortRole.Control)]).Single();
        Assert.Contains("Close that program", MidiDevices.Fault(device, DeviceStatus.Busy), StringComparison.Ordinal);
        Assert.StartsWith("The keys play.", MidiDevices.Fault(device, DeviceStatus.Partial), StringComparison.Ordinal);
        Assert.Contains("plain keyboard", MidiDevices.Fault(device, DeviceStatus.Failed), StringComparison.Ordinal);
        Assert.Null(MidiDevices.Fault(device, DeviceStatus.Connected));
        Assert.Null(MidiDevices.Fault(device, DeviceStatus.Off));
    }

    [Fact]
    public void A_device_leads_or_follows_never_both()
    {
        MidiSettings settings = new();
        settings.PortOf("Synth").ClockOut = true;
        settings.PortOf("Drum Box").ClockOut = true;
        ClockUndo undo = ClockChoice.Choose(settings, "Synth");
        Assert.Equal(("Synth", true), (settings.ClockInPort, settings.FollowClock));
        Assert.Equal((false, true), (settings.Ports["Synth"].ClockOut, settings.Ports["Drum Box"].ClockOut));
        Assert.Equal("AMPLE now follows Synth, so it no longer sends its clock there.", ClockChoice.Said(settings, undo));
        Assert.False(ClockChoice.MaySend(settings, "Synth"));
        ClockChoice.Undo(settings, undo);
        Assert.Equal((string.Empty, false, true), (settings.ClockInPort, settings.FollowClock, settings.Ports["Synth"].ClockOut));
        Assert.Null(ClockChoice.Said(settings, ClockChoice.Choose(settings, "Piano")));   // nothing was switched off: nothing is said
    }

    [Fact]
    public void The_two_ports_of_a_device_count_as_one_for_the_clock_and_so_does_a_file()
    {
        MidiSettings settings = new() { ClockInPort = Keys, FollowClock = true };
        settings.PortOf(ButtonsOut).ClockOut = true;
        settings.Normalize();
        Assert.False(settings.Ports[ButtonsOut].ClockOut);
        MidiSettings nobody = new() { FollowClock = true };
        nobody.Normalize();
        Assert.False(nobody.FollowClock);
        // two names that only the machine can pair
        MidiSettings paired = new() { ClockInPort = "Box in" };
        paired.PortOf("Box out").ClockOut = true;
        Assert.Equal(["Box out"], ClockChoice.Settle(paired, name => name == "Box in" ? "Box out" : name));
    }

    [Fact]
    public void A_clip_with_an_error_says_which_clip_which_error_and_which_line()
    {
        const string blocks = "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip lead at 1 for 1 {\n  notes a.notes\n    |> transpoze(+12)\n}\n\nmidi-clip none at 1 for 1 {\n}\n";
        MadeNotes made = Pipelines(blocks);
        ClipProblem problem = ClipOutNotes.WhySilent(Song(blocks), "lead", made)!;
        Assert.StartsWith("\"lead\" is not sent: its notes have an error. ", problem.Text, StringComparison.Ordinal);
        Assert.Contains("transpoze", problem.Text, StringComparison.Ordinal);
        // the song has two lines before the blocks: the error stands on the second line of the notes, line 9 of the text
        Assert.Equal((9, true), (problem.Line, problem.IsError));
        Assert.EndsWith("(line 9).", problem.Text, StringComparison.Ordinal);
        Assert.Null(ClipOutNotes.WhySilent(Song(blocks), "a", made));
        Assert.Equal((12, false), (ClipOutNotes.WhySilent(Song(blocks), "none", made)!.Line, ClipOutNotes.WhySilent(Song(blocks), "none", made)!.IsError));
        Assert.Equal("\"gone\" is not in this song.", ClipOutNotes.WhySilent(Song(blocks), "gone", made)!.Text);
        Assert.Contains("not worked out yet", ClipOutNotes.WhySilent(Song(blocks), "lead", null)!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_device_has_its_own_channel_and_touch()
    {
        Sound lead = new(), kit = new();
        InputRouter router = new();
        router.SetSounds(lead, "lead", kit, null);
        router.SetOptions(new RouterOptions
        {
            KeysVelocity = VelocityCurves.Linear,
            Channel = 3,
            Rules = new Dictionary<string, PortRules>
            {
                ["Piano"] = new() { Channel = 0, KeysVelocity = VelocityCurves.Fixed },
                ["Pads"] = new() { Channel = 0, PadsVelocity = VelocityCurves.Fixed },
            },
        });
        router.Hear(Of("Piano", 0x90, 60, 30));
        router.Hear(Of("Other", 0x90, 61, 30));   // channel 1, and the others listen to 3
        router.Hear(Of("Other", 0x92, 62, 30));
        router.Hear(Of("Pads", 0x99, 36, 30));
        router.Hear(Of("Pads", 0x90, 63, 30));
        Assert.Equal(["on 1 60 100", "on 3 62 30", "on 1 63 30"], lead.Heard);
        Assert.Equal(["on 10 36 100"], kit.Heard);
        router.Hear(Of("Piano", 0x80, 60));
        Assert.Contains("off 1 60", lead.Heard);
    }

    [Fact]
    public void The_pads_on_the_screen_play_the_drums_and_need_no_port()
    {
        Sound lead = new(), kit = new();
        InputRouter router = new(roleOf: _ => MidiPortRole.Off);
        router.SetSounds(lead, null, kit, null);
        router.SetOptions(new RouterOptions { PortsPlay = false, Channel = 4 });
        Assert.True(router.Hear(Of(LivePorts.Pads, 0x99, 36, 100)));
        Assert.Equal(["on 10 36 100"], kit.Heard);
        Assert.Empty(lead.Heard);
    }

    [Fact]
    public void What_was_sent_is_seen_and_the_clock_is_no_activity()
    {
        Backend machine = new();
        machine.In.Add("Keys");
        machine.Out.Add("Synth");
        long now = 5;
        using MidiPorts ports = new(machine, watched: false, now: () => now);
        using IDisposable open = ports.Open();
        List<string> sent = [];
        ports.Sent += (port, bytes) => sent.Add(port + " " + Hex(bytes));
        Assert.True(ports.Send("Synth", [0xF8]));
        machine.Live("Keys").Send(0xF8);
        Assert.Equal((0L, 0L), (ports.LastSent("Synth"), ports.LastActivity("Keys")));
        now = 9;
        ports.Send("Synth", [0x90, 60, 100]);
        machine.Live("Keys").Send(0x90, 60, 100);
        Assert.Equal((9L, 9L), (ports.LastSent("Synth"), ports.LastActivity("Keys")));
        Assert.False(ports.Send("Gone", [0x90, 60, 100]));
        Assert.Equal(["Synth F8", "Synth 90 3C 64"], sent);   // what was refused was not sent
    }

    [Fact]
    public void Pads_go_through_a_file_and_fit_another_kit_by_the_name_of_the_drum()
    {
        Ample.Language.AmpleDocument song = Song("drums beat {\n}\ndrum-voice own {\n  map \"60=crash\"\n}\n");
        Ample.Language.BlockNode beat = song.Blocks[0], own = song.Blocks[1];
        PadPreset made = MidiPresets.OfKit("My pads", "launchkey-mini-37", beat, new Dictionary<int, int> { [40] = 49, [41] = 38 });
        (PadPreset? read, string? error) = MidiPresets.ReadPads(MidiPresets.Write(made));
        Assert.Null(error);
        Assert.Equal(["crash", "snare"], read!.Pads.Select(p => p.Drum));
        Assert.Equal(49, MidiPresets.OnKit(read, beat).Pads[40]);
        Assert.Equal("crash", KitPads.NameOf(own, MidiPresets.OnKit(read, own).Pads[40]));
        PadPreset strange = read with { Pads = [new PresetPad(40, "bagpipe", null)] };
        Assert.Equal((0, 1), (MidiPresets.OnKit(strange, beat).Pads.Count, MidiPresets.OnKit(strange, beat).Missing));
    }

    [Fact]
    public void A_renamed_kit_takes_its_pads_along()
    {
        MidiSettings settings = new();
        string beat = KitPads.KeyOf("C:/song", null, "beat"), drums = KitPads.KeyOf("C:/song", null, "drums");
        settings.GivePad(beat, 36, 49);
        settings.GivePad(drums, 38, 42);   // left by a block that is gone
        Assert.True(settings.RenameKit(beat, drums));
        Assert.Equal([(36, 49)], settings.PadsOf(drums).Select(p => (p.Key, p.Value)));
        Assert.Empty(settings.PadsOf(beat));
        Assert.False(settings.RenameKit(beat, drums));
        Assert.True(settings.RenameKit(drums, beat));   // the renaming is undone
        Assert.Single(settings.PadsOf(beat));
    }

    [Fact]
    public void Play_and_stop_are_a_choice_of_the_device_that_goes_before_the_one_for_all()
    {
        MidiSettings settings = new() { TransportIn = true };
        settings.PortOf("Pads").TransportIn = false;
        Assert.False(settings.TransportOf("Pads"));
        Assert.True(settings.TransportOf("Keys"));
    }

    [Fact]
    public void A_picture_for_the_display_is_no_row_unless_asked_for_and_its_bytes_are_bounded()
    {
        PortsFakes.Backend machine = new();
        machine.In.Add(Buttons);
        machine.Out.Add(ButtonsOut);
        using MidiPorts ports = new(machine, watched: false);
        using IDisposable open = ports.Follow();
        using MidiMonitor monitor = new(ports, null, 0, 1000);
        byte[] picture = [0xF0, .. new byte[1223], 0xF7];
        ports.Send(ButtonsOut, picture);
        Assert.Empty(monitor.TakeRows());
        monitor.ShowClock = true;
        ports.Send(ButtonsOut, picture);
        MidiRow row = Assert.Single(monitor.TakeRows());
        Assert.InRange(row.Whole.Length, 1024 * 3, (1024 * 3) + 40);
        Assert.EndsWith("(1225 bytes)", row.Whole, StringComparison.Ordinal);
    }

    [Fact]
    public void Mappings_go_through_a_file_with_everything_they_say()
    {
        PresetMapping[] all =
        [
            new("1:21", "bassline", "cutoff", null) { Encoding = KnobEncoding.Relative64, Takeover = KnobTakeover.Scale, Min = 0.25, Max = 0.5, Invert = true },
            new("n:10:40", null, null, "play") { Momentary = true },
            new("1:22", null, null, null) { Chosen = 3 },
            new("1:23", "bassline", "mute", null) { Toggle = true },
        ];
        (MappingPreset? read, _) = MidiPresets.ReadMappings(MidiPresets.Write(new MappingPreset("Mine", Keys, all)));
        Assert.Equal(all, read!.Mappings);
        Assert.Equal((Keys, 0), (read.Device, read.Skipped));
    }

    [Theory]
    [InlineData(Keys, "n:10:36", "Pad 1")]
    [InlineData(Keys, "n:10:40", "Pad 9")]
    [InlineData(Keys, "16:85", "Knob 1")]
    [InlineData("Box", "n:10:36", null)]
    [InlineData(null, "16:85", null)]
    public void A_control_of_a_known_device_has_the_name_that_is_printed_on_it(string? device, string key, string? name) =>
        Assert.Equal(name, MidiDevices.ControlNameOf(device, key));

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"format\":\"ample-pads\"}")]
    [InlineData("{\"format\":\"other\",\"version\":1,\"pads\":[]}")]
    [InlineData("{\"format\":\"ample-pads\",\"format\":\"ample-pads\",\"version\":1}")]
    [InlineData("{\"format\":\"ample-pads\",\"version\":2,\"pads\":[]}")]
    [InlineData("{\"format\":\"ample-pads\",\"version\":1,\"pads\":[[[[[[[[1]]]]]]]]}")]
    public void A_file_that_is_no_preset_is_refused_with_a_reason(string text)
    {
        (PadPreset? preset, string? error) = MidiPresets.ReadPads(text);
        Assert.Null(preset);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void What_is_not_valid_in_a_preset_is_left_out_and_counted_and_the_lists_have_an_end()
    {
        const string pads = """
            {"format":"ample-pads","version":1,"name":"a\nb","layout":5,"port":"Synth","pads":[{"note":36,"drum":"kick"},{"note":36,"drum":"snare"},{"note":128,"drum":"x"},
            {"note":37},{"note":38,"pitch":49},7,null,{"note":39,"drum":"../x"}]}
            """;
        (PadPreset? preset, _) = MidiPresets.ReadPads(pads);
        Assert.Equal(["snare", null], preset!.Pads.Select(p => p.Drum));   // twice the same pad: the last one counts
        Assert.Equal((6, "ab", string.Empty), (preset.Skipped, preset.Name, preset.Layout));
        Assert.Equal("Loaded 2 of 8 pads; 6 were not valid.", MidiPresets.Said(2, 6, "pads"));

        const string mappings = """
            {"format":"ample-midi-mappings","version":1,"mappings":[{"control":"17:1","command":"play"},{"control":"1:1","command":"format-disk"},
            {"control":"1:2","command":"play","min":0.9,"max":0.1},{"control":"1:3","block":"x"},{"control":"1:4","command":"stop","encoding":"odd"},{"control":"1:5","command":"stop"}]}
            """;
        (MappingPreset? read, _) = MidiPresets.ReadMappings(mappings);
        PresetMapping one = Assert.Single(read!.Mappings);
        Assert.Equal(("1:5", 0.0, 1.0, KnobEncoding.Absolute, 5), (one.Control, one.Min, one.Max, one.Encoding, read.Skipped));

        StringBuilder many = new("{\"format\":\"ample-pads\",\"version\":1,\"pads\":[");
        many.Append(string.Join(',', Enumerable.Repeat("{\"note\":36,\"drum\":\"kick\"}", 4000))).Append("]}");
        Assert.Null(MidiPresets.ReadPads(many.ToString()).Preset);   // more than 64 KB
    }

#if EXPERIMENTAL
    [Fact]
    public void A_control_belongs_to_its_device_and_a_map_of_before_to_every_device()
    {
        MidiMessage launchkey = new(MidiKind.Note, 0, 36, 100) { Device = Keys }, box = launchkey with { Device = "Box" };
        MidiMap map = MidiMap.Empty.Bind(launchkey, MidiTargets.StopAll).Bind(box, MidiTargets.Quantize);
        Assert.Equal((MidiTargets.StopAll, MidiTargets.Quantize), (map.Find(launchkey)!.Target, map.Find(box)!.Target));
        Assert.Equal(MidiTargets.StopAll, map.Find(launchkey with { Device = "2- " + Keys })!.Target);   // on another plug
        Assert.Null(map.Find(launchkey with { Device = "Third" }));
        Assert.Equal(map.Bindings, MidiMap.Parse(map.ToJson()).Bindings);
        MidiMap before = MidiMap.Empty.Bind(launchkey with { Device = null }, MidiTargets.StopAll);
        Assert.NotNull(before.Find(box));
        Assert.DoesNotContain("device", before.ToJson().ToJsonString(), StringComparison.Ordinal);
    }
#endif

    [Fact]
    public void High_contrast_keeps_every_text_readable_on_a_dark_and_on_a_light_Windows() => WpfThread.Run(() =>
    {
        ContrastPalette[] palettes =
        [
            new(Colors.Black, Colors.White, Color.FromRgb(0x1A, 0xEB, 0xFF), Color.FromRgb(0x3F, 0xF2, 0x3F)),
            new(Colors.White, Colors.Black, Color.FromRgb(0x37, 0x00, 0x6E), Color.FromRgb(0x60, 0x00, 0x00)),
        ];
        foreach (ContrastPalette palette in palettes)
        {
            ResourceDictionary copy = [];
            foreach (object key in Application.Current.Resources.Keys) if (Application.Current.Resources[key] is Brush or Color) copy[key] = Application.Current.Resources[key];
            StudioTheme.ContrastColours(copy, palette);
            Color Of(string key) => ((SolidColorBrush)copy[key]).Color;
            foreach (string back in Backs)
            {
                foreach (string text in Texts)
                {
                    Assert.True(ContrastPalette.Ratio(Of(back), Of(text)) >= ContrastPalette.Least, $"{text} on {back}: {ContrastPalette.Ratio(Of(back), Of(text)):0.0}");
                }
            }

            foreach (string line in Lines) Assert.True(ContrastPalette.Ratio(Of("Chrome"), Of(line)) >= 3, line);
            Assert.False(copy.Contains(SystemColors.WindowBrushKey));   // the colours of Windows are no longer replaced
            Assert.NotEqual(Of("Selection"), Of("Back"));
        }
    });

    [Fact]
    public void The_places_of_the_pads_in_the_settings_are_held_to_sixteen_notes()
    {
        MidiSettings settings = new()
        {
            PadNotes = new() { ["good"] = [.. Enumerable.Range(40, 16)], ["twice"] = [.. Enumerable.Repeat(40, 16)], ["short"] = [1, 2], ["high"] = [.. Enumerable.Range(120, 16)] },
        };
        settings.PortOf("Keys").Channel = 99;
        settings.PortOf("Keys").KeysVelocity = "loud";
        settings.Normalize();
        Assert.Equal(["good"], settings.PadNotes.Keys);
        Assert.Equal((16, VelocityCurves.Linear), (settings.Ports["Keys"].Channel, settings.Ports["Keys"].KeysVelocity));
        Assert.True(settings.Remember(["Piano"]));
        Assert.False(settings.Remember(["Piano"]));
        settings.Remember(Enumerable.Range(0, 500).Select(i => "Box " + i));
        Assert.Equal(MidiSettings.MostPorts, settings.Ports.Count);
    }
}
