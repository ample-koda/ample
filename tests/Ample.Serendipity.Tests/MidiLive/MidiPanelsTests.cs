using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;
#if EXPERIMENTAL
using Ample.Serendipity.Performance;
#endif
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>The panels of live MIDI without a window: what they show, what a choice changes, what can be taken back, and that a closed panel listens to nothing.</summary>
public sealed class MidiPanelsTests
{
    private const string Keys = "Launchkey Mini MK4 37", Buttons = "MIDIIN2 (Launchkey Mini MK4 37)", ButtonsOut = "MIDIOUT2 (Launchkey Mini MK4 37)";

    private static T Named<T>(DependencyObject root, string name)
        where T : DependencyObject => All(root).OfType<T>().Single(e => AutomationProperties.GetName(e) == name);

    private static IEnumerable<DependencyObject> All(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => All(c).Prepend(c));

    private static IEnumerable<string> Texts(DependencyObject root) => All(root).OfType<TextBlock>().Select(t => t.Text);

    private static IEnumerable<string> Messages(DependencyObject root) => All(root).OfType<InlineMessage>().Select(m => m.Text).Where(t => t.Length > 0);

    private static void Press(ButtonBase button)
    {
        if (button is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private sealed class Room : IDisposable
    {
        private readonly IDisposable? open;

        public Room(Backend machine, MidiSettings settings, Dictionary<string, MidiOutSetting>? sent = null, Func<string, ClipProblem?>? why = null)
        {
            Settings = settings;
            Ports = new MidiPorts(machine, name => settings.Ports.GetValueOrDefault(name)?.ChosenRole(), watched: false);
            if (settings.On) open = Ports.Open();
            else Ports.Refresh();
            Panel = new MidiDevicesPanel(new MidiDevicesHost
            {
                Ports = Ports,
                Settings = settings,
                Changed = () => Used++,
                Clips = () => ["lead", "low"],
                Outputs = () => sent,
                WhySilent = why ?? (_ => null),
                GoToLine = line => Line = line,
                Clock = () => "120.0 BPM",
                Profile = () => "Connected",
                SwitchOn = () => settings.On = true,
            });
            Panel.Opened();
        }

        public MidiSettings Settings { get; }

        public MidiPorts Ports { get; }

        public MidiDevicesPanel Panel { get; }

        public int Used { get; private set; }

        public int Line { get; private set; }

        public void Dispose()
        {
            Panel.Closed();
            open?.Dispose();
            Ports.Dispose();
        }
    }

    private static Backend Launchkey()
    {
        Backend machine = new();
        machine.In.AddRange([Keys, Buttons]);
        machine.Out.AddRange([Keys, ButtonsOut]);
        return machine;
    }

    [Fact]
    public void One_line_per_device_and_no_port_name_outside_Advanced() => WpfThread.Run(() =>
    {
        using Room room = new(Launchkey(), new MidiSettings { On = true });
        ListBox list = Named<ListBox>(room.Panel, "Devices");
        ListBoxItem item = Assert.Single(list.Items.OfType<ListBoxItem>());
        Assert.Equal(Keys + ", Connected", AutomationProperties.GetName(item));
        Assert.DoesNotContain(Texts(list), t => t.Contains("MIDIIN2", StringComparison.Ordinal));
        Assert.Equal(ScrollBarVisibility.Disabled, ScrollViewer.GetHorizontalScrollBarVisibility(list));   // the status is never cut
        SectionHead advanced = All(room.Panel).OfType<SectionHead>().Last();
        Assert.False(advanced.IsOpen);
        Assert.Contains(Buttons, Texts(advanced));   // there for who looks for it
    });

    [Fact]
    public void Off_is_for_the_whole_device_and_a_keyboard_is_never_made_of_the_buttons() => WpfThread.Run(() =>
    {
        using Room room = new(Launchkey(), new MidiSettings { On = true });
        SegmentedChoice Use() => Named<SegmentedChoice>(room.Panel, "Use");
        ((RadioButton)Use().Children[2]).IsChecked = true;
        Assert.False(room.Ports.IsOpen(Keys));
        Assert.False(room.Ports.IsOpen(Buttons));
        WpfThread.PumpUntil(() => Use().SelectedIndex == 2, 0);
        ((RadioButton)Use().Children[0]).IsChecked = true;
        Assert.Equal((MidiPortRole.Keyboard, MidiPortRole.Control), (room.Ports.RoleOf(Keys), room.Ports.RoleOf(Buttons)));
        Assert.True(room.Ports.IsOpen(Buttons));
    });

    [Fact]
    public void A_busy_device_says_so_and_Try_again_opens_it_when_it_is_free() => WpfThread.Run(() =>
    {
        Backend machine = new();
        machine.In.Add("Stage Piano");
        machine.Busy.Add("Stage Piano");
        using Room room = new(machine, new MidiSettings { On = true });
        Assert.Contains("Stage Piano is in use by another program. Close that program, then try again.", Messages(room.Panel));
        machine.Busy.Clear();
        Press(Named<Button>(room.Panel, "Try again"));
        Assert.True(room.Ports.IsOpen("Stage Piano"));
        Assert.DoesNotContain(Messages(room.Panel), m => m.Contains("another program", StringComparison.Ordinal));
    });

    [Fact]
    public void A_device_that_is_gone_keeps_its_choices_until_it_is_forgotten_and_that_can_be_undone() => WpfThread.Run(() =>
    {
        MidiSettings settings = new() { On = true };
        settings.PortOf("Old Keys").KeysVelocity = VelocityCurves.Hard;
        using Room room = new(new Backend(), settings);
        Assert.Equal("Old Keys", room.Panel.Chosen);
        Press(Named<Button>(room.Panel, "Forget"));
        Assert.Empty(settings.Ports);
        Assert.Empty(room.Panel.Devices);
        Press(Named<Button>(room.Panel, "Undo"));
        Assert.Equal(VelocityCurves.Hard, settings.Ports["Old Keys"].KeysVelocity);
    });

    [Fact]
    public void With_MIDI_in_off_the_list_is_there_and_one_button_turns_it_on() => WpfThread.Run(() =>
    {
        Backend machine = Launchkey();
        using Room room = new(machine, new MidiSettings());
        Assert.Empty(machine.Opened);   // looking at the panel opens nothing
        Assert.Equal("MIDI in is off.", Messages(room.Panel).First());
        Press(Named<Button>(room.Panel, "Turn on"));
        Assert.True(room.Settings.On);
    });

    [Fact]
    public void Choosing_a_clock_source_switches_its_clock_off_says_it_and_goes_back() => WpfThread.Run(() =>
    {
        Backend machine = new();
        machine.In.AddRange(["Synth", "Piano"]);
        machine.Out.Add("Synth");
        MidiSettings settings = new() { On = true };
        settings.PortOf("Synth").ClockOut = true;
        using Room room = new(machine, settings);
        ComboBox Source() => Named<ComboBox>(room.Panel, "Clock source");
        Assert.Equal(["AMPLE", "Synth", "Piano"], Source().Items.Cast<string>());
        Source().SelectedIndex = 1;
        Assert.Equal(("Synth", true, false), (settings.ClockInPort, settings.FollowClock, settings.Ports["Synth"].ClockOut));
        Assert.StartsWith("AMPLE now follows Synth", room.Panel.Said, StringComparison.Ordinal);
        // the panel is drawn again after the choice
        WpfThread.PumpUntil(() => !Named<CheckBox>(room.Panel, "Send clock").IsEnabled, 0);
        Assert.Equal(1, Source().SelectedIndex);
        Assert.Contains("AMPLE follows this device", Texts(room.Panel));
        Press(Named<Button>(room.Panel, "Undo"));
        Assert.Equal((string.Empty, true), (settings.ClockInPort, settings.Ports["Synth"].ClockOut));
        Assert.Equal(0, Source().SelectedIndex);
    });

    [Fact]
    public void A_clip_is_sent_says_its_error_with_the_line_and_comes_back_with_Undo() => WpfThread.Run(() =>
    {
        Backend machine = new();
        machine.Out.Add("Synth");
        Dictionary<string, MidiOutSetting> sent = [];
        using Room room = new(machine, new MidiSettings { On = true }, sent, clip => clip == "lead" ? new ClipProblem("\"lead\" is not sent (line 14).", 14, true) : null);
        Press(Named<Button>(room.Panel, "Send the clip"));
        Press(Named<Button>(room.Panel, "Send the clip"));
        Assert.Equal(["lead", "low"], sent.Keys.Order());
        Press(Named<Button>(room.Panel, "Go to line 14"));
        Assert.Equal(14, room.Line);
        Press(Named<Button>(room.Panel, "Do not send lead"));
        Assert.Equal(["low"], sent.Keys);
        Press(Named<Button>(room.Panel, "Undo"));
        Assert.Equal(["lead", "low"], sent.Keys.Order());
    });

    [Fact]
    public void A_closed_panel_follows_nothing() => WpfThread.Run(() =>
    {
        Backend machine = new();
        Room room = new(machine, new MidiSettings { On = true });
        room.Panel.Closed();
        machine.In.Add("New");
        room.Ports.Refresh();
        bool pumped = false;
        room.Panel.Dispatcher.BeginInvoke(() => pumped = true);
        WpfThread.PumpUntil(() => pumped, 0);
        Assert.Empty(room.Panel.Devices);
        room.Panel.Opened();
        Assert.Equal(["New"], room.Panel.Devices.Select(d => d.Name));
        room.Dispose();
    });

    // ---- the pads

    private static PadMappingPanel Pads(MidiPorts ports, MidiSettings settings, Ample.Language.BlockNode? kit, List<int>? heard = null, Func<string, string, bool>? confirm = null) =>
        new(new PadMappingHost
        {
            Ports = ports,
            Settings = settings,
            Changed = () => { },
            Kit = () => (kit, "kit"),
            Listen = drum => heard?.Add(drum),
            Confirm = confirm ?? ((_, _) => true),
        });

    private static Button Pad(PadMappingPanel panel, int place) =>
        panel.Pads.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b).StartsWith($"Pad {place},", StringComparison.Ordinal));

    [Fact]
    public void A_pad_and_a_drum_make_a_mapping_in_either_order_and_Undo_takes_it_back() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        PadMappingPanel panel = Pads(ports, settings, Song("drums beat {\n}\n").Blocks[0]);
        // the drum first: it waits for a pad
        Press(Named<ToggleButton>(panel, "Drum crash"));
        Assert.StartsWith("Hit or click a pad for crash", panel.Line, StringComparison.Ordinal);
        Press(Pad(panel, 5));   // note 40
        Assert.Equal(49, settings.PadsOf("kit")[40]);
        Assert.Equal("Pad 5, crash", AutomationProperties.GetName(Pad(panel, 5)));
        // the pad first: it is chosen, the drum goes there
        Press(Pad(panel, 1));
        Assert.Contains("Note C2 (36)", panel.Line, StringComparison.Ordinal);
        Press(Named<ToggleButton>(panel, "Drum clap"));
        Assert.Equal(39, settings.PadsOf("kit")[36]);
        Press(Named<Button>(panel, "Undo"));
        Assert.Equal([40], settings.PadsOf("kit").Keys);
    });

    [Fact]
    public void A_sound_file_on_a_pad_plays_there_and_Undo_takes_the_song_and_the_pad_back() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        Ample.Language.BlockNode plain = Song("drums beat {\n}\n").Blocks[0], with = Song("drums beat {\n  map \"note-100:samples/beat-pads/door\"\n}\n").Blocks[0], now = plain;
        List<(string Path, int? Note)> asked = [];
        PadMappingPanel panel = new(new PadMappingHost
        {
            Ports = ports,
            Settings = settings,
            Changed = () => { },
            Kit = () => (now, "kit"),
            UseSound = (path, note) =>
            {
                asked.Add((path, note));
                now = with;
                return Task.FromResult(new PadSoundMade(null, "door", 100, "kit", 7, () =>
                {
                    now = plain;
                    return true;
                }));
            },
            RemoveSound = pitch =>
            {
                now = plain;
                return new PadSoundMade(null, "door", pitch, "kit", 0, () => false);
            },
        });
        panel.UseSoundAsync(0, "C:/music/door.wav").GetAwaiter().GetResult();
        Assert.Equal([("C:/music/door.wav", (int?)null)], asked);
        Assert.Equal(100, settings.PadsOf("kit")[36]);
        Assert.Equal("door", panel.Pads.FaceOf(0)!.Title);
        Assert.Equal("Pad 1 plays door.", panel.Said);
        panel.UseSoundAsync(0, "C:/music/b.wav").GetAwaiter().GetResult();
        Assert.Equal(100, asked[^1].Note);   // the sound of this pad alone makes room
        settings.GivePad("kit", 38, 100);
        panel.UseSoundAsync(0, "C:/music/c.wav").GetAwaiter().GetResult();
        Assert.Null(asked[^1].Note);   // another pad plays it too: it stays
        settings.GivePad("kit", 38, 38);
        Press(Named<Button>(panel, "Undo"));
        Assert.Equal("kick", KitPads.NameOf(now, 36));
    });

    private static Ample.Language.BlockNode Voices(string map, params string[] names) =>
        Song("drum-voice beat {\n" + map + string.Concat(names.Select(n => $"  voice {n} {{ preset 808-rim }}\n")) + "}\n").Blocks[0];

    // Pins: only another kit or another sound file drew the panel again, so a voice that was added while it was open did not come
    [Fact]
    public void A_voice_that_is_added_and_a_map_that_changes_are_seen_while_the_panel_is_open() => WpfThread.Run(() =>
    {
        static Ample.Audio.Live.DrumKeys? KeysOf(Ample.Language.BlockNode block) => Ample.Audio.Live.DrumKeys.OfBlock(block, null, null);
        Ample.Language.BlockNode now = Voices(string.Empty, "tick");
        using MidiPorts ports = new(new Backend(), watched: false);
        PadMappingPanel panel = new(new PadMappingHost { Ports = ports, Settings = new MidiSettings(), Changed = () => { }, Kit = () => (now, "kit"), Keys = KeysOf });
        HashSet<string> stamps = [KitPads.StampOf(KeysOf(now))];
        string[] Faces() => [.. panel.Pads.Layout.Notes.Select((note, pad) => (note, pad)).Where(p => p.note is 36 or 37).OrderBy(p => p.note).Select(p => panel.Pads.FaceOf(p.pad)!.Title)];
        Assert.Equal(["tick", "tick"], Faces());

        now = Voices(string.Empty, "tick", "blip");
        Assert.True(stamps.Add(KitPads.StampOf(KeysOf(now))), "a voice was added");
        panel.Build();
        Assert.Equal(["tick", "blip"], Faces());

        now = Voices("  map \"36=blip\"\n", "tick", "blip");
        Assert.True(stamps.Add(KitPads.StampOf(KeysOf(now))), "the map changed");
        panel.Build();
        Assert.Equal(["blip", "tick"], Faces());
        Assert.False(stamps.Add(KitPads.StampOf(KeysOf(Voices("  map \"36=blip\"\n", "tick", "blip")))), "nothing changed");
        Assert.Equal(string.Empty, KitPads.StampOf(null));
    });

    [Fact]
    public void The_drums_of_a_kit_stand_in_the_order_they_are_written()
    {
        Ample.Language.BlockNode block = Voices(string.Empty, "tick", "blip", "knock", "snare", "wood");
        Ample.Audio.Live.DrumKeys keys = Ample.Audio.Live.DrumKeys.OfBlock(block, null, null)!;
        IReadOnlyList<KitVoice> drums = KitPads.Of(block, keys);
        Assert.Equal(["tick", "blip", "knock", "snare", "wood"], drums.Select(d => d.Name));
        Assert.All(drums, d => Assert.Equal(d.Name, keys.Names[d.Pitch]));   // and each has a key that plays it
    }

    [Fact]
    public void A_pad_takes_a_colour_and_gets_that_of_its_drum_back() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        PadMappingPanel panel = Pads(ports, settings, Song("drums beat {\n}\n").Blocks[0]);
        MenuItem Colour(string name) => panel.Pads.MenuFor!(0)!.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Colour").Items.OfType<MenuItem>().Single(i => (string)i.Header == name);
        Assert.True(Colour("By kind of drum").IsChecked);
        Colour("Green").RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(PadColour.Of("green")!.Rgb, panel.Pads.FaceOf(0)!.Colour);
        Assert.True(Colour("Green").IsChecked);
        Colour("By kind of drum").RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(KitPads.ColourOf(36), panel.Pads.FaceOf(0)!.Colour);
        Assert.DoesNotContain(panel.Pads.MenuFor!(0)!.Items.OfType<MenuItem>(), i => (string)i.Header == "Choose sound…");   // without a song to put it in
    });

    [Fact]
    public void A_hit_on_the_device_lights_its_pad_and_gives_it_the_drum_that_waits() => WpfThread.Run(() =>
    {
        Backend machine = new();
        machine.In.Add("Box");
        using MidiPorts ports = new(machine, watched: false);
        using IDisposable open = ports.Open();
        MidiSettings settings = new();
        PadMappingPanel panel = Pads(ports, settings, Song("drums beat {\n}\n").Blocks[0]);
        panel.Opened();
        Press(Named<ToggleButton>(panel, "Drum ride"));
        machine.Live("Box").Send(0x99, 38, 90);
        WpfThread.PumpUntil(() => settings.PadsOf("kit").ContainsKey(38), 0);
        Assert.Equal(51, settings.PadsOf("kit")[38]);
        Assert.Equal(90, panel.Pads.LitOf(panel.Pads.Layout.PadOf(38)));
        machine.Live("Box").Send(0x89, 38);
        WpfThread.PumpUntil(() => panel.Pads.LitOf(panel.Pads.Layout.PadOf(38)) == 0, 0);
        machine.Live("Box").Send(0x99, 60, 90);   // a pad that is not in the picture
        WpfThread.PumpUntil(() => All(panel).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Other pad C4 (60)"), 0);
        panel.Closed();
        machine.Live("Box").Send(0x99, 38, 90);
        bool pumped = false;
        panel.Dispatcher.BeginInvoke(() => pumped = true);
        WpfThread.PumpUntil(() => pumped, 100);
        Assert.Equal(0, panel.Pads.LitOf(panel.Pads.Layout.PadOf(38)));
    });

    [Fact]
    public void A_place_learns_its_pad_and_no_note_is_on_two_places() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        List<int> heard = [];
        PadMappingPanel panel = Pads(ports, settings, null, heard);
        ContextMenu menu = panel.Pads.MenuFor!(0)!;
        MenuItem Item(string starts) => menu.Items.OfType<MenuItem>().Single(i => ((string)i.Header).StartsWith(starts, StringComparison.Ordinal));
        Item("Listen").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal([36], heard);
        Item("Set the place").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        panel.Hit(38, 100);
        Assert.Equal((0, 2), (panel.Pads.Layout.PadOf(38), panel.Pads.Layout.PadOf(36)));   // they changed places
        Assert.Equal(16, settings.PadNotes.Single().Value.Distinct().Count());
        Press(Named<Button>(panel, "Undo"));
        Assert.Empty(settings.PadNotes);
        Assert.Equal(0, panel.Pads.Layout.PadOf(36));
    });

    [Fact]
    public void A_hand_that_moves_a_little_on_a_drum_clicks_it() => WpfThread.Run(() =>
    {
        Size chip = new(50, 22);
        Point[] clicks = [new(3, 3), new(40, 18), new(0, 21), new(50, 22), new(-3, 11), new(25, 25)], drags = [new(-20, 11), new(80, 11), new(25, -30), new(25, 60)];
        Assert.All(clicks, at => Assert.False(PadMappingPanel.IsDrag(chip, at)));
        Assert.All(drags, at => Assert.True(PadMappingPanel.IsDrag(chip, at)));
    });

    // the trial of the owner: pad 1, then clap
    [Theory]
    [InlineData("")]
    [InlineData("hit")]     // the device is played between the two clicks
    [InlineData("build")]   // the panel is drawn again
    [InlineData("place")]   // the menu of the pad: Set the place, and no hit came
    public void A_pad_and_then_a_drum_always_gives_it_and_shows_it(string between) => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        PadMappingPanel panel = Pads(ports, settings, Song("drums beat {\n}\n").Blocks[0]);
        Press(Pad(panel, 1));
        if (between == "hit") panel.Hit(40, 90);
        if (between == "build") panel.Build();
        if (between == "place") panel.Pads.MenuFor!(0)!.Items.OfType<MenuItem>().Single(i => ((string)i.Header).StartsWith("Set the place", StringComparison.Ordinal))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Press(Named<ToggleButton>(panel, "Drum clap"));
        Assert.Equal(39, settings.PadsOf("kit")[36]);
        Assert.Equal(("clap", DrumLook.Of(39).Rgb), (panel.Pads.FaceOf(0)!.Title, panel.Pads.FaceOf(0)!.Colour!.Value));
        Assert.StartsWith("Pad 1 plays clap.", panel.Line, StringComparison.Ordinal);
        Assert.Equal("Pad 1 plays clap.", panel.Said);
        Assert.Single(settings.PadsOf("kit"));
        Press(Named<Button>(panel, "Undo"));
        Assert.Empty(settings.PadsOf("kit"));
        Assert.StartsWith("Pad 1 plays kick.", panel.Line, StringComparison.Ordinal);
    });

    [Fact]
    public void A_drum_that_is_clicked_always_gets_an_answer_and_nothing_moves_under_the_mouse() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        PadMappingPanel panel = Pads(ports, new MidiSettings(), Song("drums beat {\n}\n").Blocks[0]);
        Lay(panel, 900);
        ToggleButton clap = Named<ToggleButton>(panel, "Drum clap");
        Point stood = clap.TranslatePoint(default, panel);
        Press(clap);
        Assert.Equal("Hit or click a pad for clap. Esc cancels.", panel.Line);
        Press(clap);
        Assert.Equal(PadMappingPanel.Hint, panel.Line);
        Press(Pad(panel, 1));
        Press(clap);
        Assert.Equal("Pad 1 plays clap.", panel.Said);   // the message is there
        Lay(panel, 900);
        Assert.Equal(stood, clap.TranslatePoint(default, panel));
    });

    [Fact]
    public void Places_that_are_the_usual_ones_are_not_kept() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        PadMappingPanel panel = Pads(ports, settings, null);
        panel.Pads.MenuFor!(0)!.Items.OfType<MenuItem>().Single(i => ((string)i.Header).StartsWith("Set the place", StringComparison.Ordinal))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        panel.Hit(36, 100);   // the pad that lies there already
        Assert.Empty(settings.PadNotes);
        // a file of before this
        settings.PadNotes["launchkey-mini-37"] = [36, 37, 38, 39, 44, 45, 46, 47, 40, 41, 42, 43, 48, 49, 50, 51];
        settings.PadNotes["generic-16"] = [37, 36, .. Enumerable.Range(38, 14)];
        settings.Normalize();
        Assert.Equal(["generic-16"], settings.PadNotes.Keys);
    });

    private static void Lay(FrameworkElement panel, double width)
    {
        panel.Measure(new Size(width, 400));
        panel.Arrange(new Rect(0, 0, width, 400));
        panel.UpdateLayout();
    }

    private static double RightOf(FrameworkElement part, UIElement on) => part.TranslatePoint(new Point(part.ActualWidth, 0), on).X;

    [Fact]
    public void A_pad_shows_the_whole_name_when_there_is_room_and_every_pad_is_in_view_when_there_is_not() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        foreach (Ample.Language.BlockNode? kit in new[] { Song("drums beat {\n}\n").Blocks[0], null })
        {
            PadMappingPanel panel = Pads(ports, new MidiSettings(), kit);
            List<double> widths = [];
            foreach (double width in new double[] { 1400, 340, 800, 1400 })   // narrower and wider again: a size of before stays nowhere
            {
                Lay(panel, width);
                Button[] all = [.. panel.Pads.Children.OfType<Button>()];
                widths.Add(all[0].ActualWidth);
                Assert.Single(all.Select(b => b.ActualWidth).Distinct());
                Assert.All(all, b => Assert.InRange(RightOf(b, panel), 0, width));
                Assert.All(all, b => Assert.False(string.IsNullOrEmpty(b.ToolTip as string)));   // the whole name
                if (width < 800 || (width < 1400 && kit is null)) continue;
                foreach (TextBlock name in all.SelectMany(b => All((DependencyObject)b.Content)).OfType<TextBlock>().Where(t => t.Text.Length > 2))
                {
                    TextBlock whole = new() { Text = name.Text, FontSize = name.FontSize, FontFamily = name.FontFamily };
                    whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Assert.True(name.ActualWidth >= whole.DesiredSize.Width - 0.01, $"{name.Text} at {width}: {name.ActualWidth} of {whole.DesiredSize.Width}");
                }
            }

            Assert.True(widths[1] < widths[2] && widths[2] < widths[0], string.Join(' ', widths));
            Assert.Equal(widths[0], widths[3]);
        }
    });

    [Fact]
    public void Presets_and_Reset_pads_are_on_the_screen_at_every_width() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        PadMappingPanel panel = Pads(ports, new MidiSettings(), null);
        double Top(string name) => Named<Button>(panel, name).TranslatePoint(default, panel).Y;
        List<double> tops = [];
        foreach (double width in new double[] { 1900, 760, 480, 320 })
        {
            Lay(panel, width);
            Assert.InRange(RightOf(Named<Button>(panel, "Presets"), panel), 40, width);
            Assert.InRange(RightOf(Named<Button>(panel, "Reset pads"), panel), 40, width);
            tops.Add(Top("Presets"));
        }

        Assert.Equal(tops[0], tops[1]);
        Assert.True(tops[3] > tops[0] + 10, "under the kit when there is no room");
    });

    [Fact]
    public void The_line_says_what_to_do_until_a_pad_was_chosen_or_hit() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        PadMappingPanel panel = Pads(ports, new MidiSettings(), null);
        Assert.Equal("Click a pad, then a drum.", panel.Line);
        ToggleButton drum = All(panel).OfType<ToggleButton>().First(b => AutomationProperties.GetName(b).StartsWith("Drum ", StringComparison.Ordinal));
        Press(drum);
        Assert.StartsWith("Hit or click a pad for ", panel.Line, StringComparison.Ordinal);
        Press(drum);   // it does not wait any more: still nothing chosen
        Assert.Equal(PadMappingPanel.Hint, panel.Line);
        Press(Pad(panel, 1));
        Assert.StartsWith("Pad 1 plays ", panel.Line, StringComparison.Ordinal);
        panel.Closed();
        panel.Pads.Selected = -1;
        panel.Build();
        Assert.NotEqual(PadMappingPanel.Hint, panel.Line);

        PadMappingPanel hit = Pads(ports, new MidiSettings(), null);
        hit.Hit(38, 90);
        Assert.StartsWith("Pad 3 plays ", hit.Line, StringComparison.Ordinal);
    });

    // who plays while mapping does not change the choice
    [Fact]
    public void A_drum_goes_to_the_pad_that_was_clicked_never_to_the_one_that_was_hit_last() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        PadMappingPanel panel = Pads(ports, settings, null);
        panel.Hit(38, 100);
        ToggleButton crash = All(panel).OfType<ToggleButton>().First(b => AutomationProperties.GetName(b).StartsWith("Drum ", StringComparison.Ordinal) && ((KitVoice)b.Tag).Pitch != 38);
        Press(crash);
        Assert.Empty(settings.PadsOf("kit"));   // nothing was clicked: the drum waits
        panel.Hit(40, 100);
        Assert.Equal([40], settings.PadsOf("kit").Keys);
        panel.Pads.Selected = panel.Pads.Layout.PadOf(36);
        panel.Hit(38, 100);
        Press(crash);
        Assert.Equal([36, 40], settings.PadsOf("kit").Keys.Order());
    });

    [Fact]
    public void Reset_of_all_pads_asks_with_the_number_and_can_be_undone() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        MidiSettings settings = new();
        settings.GivePad("kit", 40, 49);
        settings.GivePad("kit", 41, 49);
        bool answer = false;
        List<string> asked = [];
        PadMappingPanel panel = Pads(ports, settings, null, confirm: (_, question) =>
        {
            asked.Add(question);
            return answer;
        });
        Press(Named<Button>(panel, "Reset pads"));
        Assert.Equal(2, settings.PadsOf("kit").Count);
        answer = true;
        Press(Named<Button>(panel, "Reset pads"));
        Assert.Empty(settings.PadsOf("kit"));
        Assert.All(asked, q => Assert.StartsWith("Reset 2 pads of ", q, StringComparison.Ordinal));
        Press(Named<Button>(panel, "Undo"));
        Assert.Equal(2, settings.PadsOf("kit").Count);
        panel.LoadText("{\"format\":\"ample-pads\",\"version\":1,\"pads\":[{\"note\":36,\"pitch\":56},{\"note\":37,\"drum\":\"bagpipe\"},{}]}");
        Assert.Equal([(36, 56)], settings.PadsOf("kit").Select(p => (p.Key, p.Value)));
        Assert.Equal("Loaded 1 of 2 pads; 1 was not valid. 1 without a drum in General MIDI kit.", panel.Said);
    });

    [Fact]
    public void General_MIDI_is_shown_by_family_and_never_as_47_buttons() => WpfThread.Run(() =>
    {
        using MidiPorts ports = new(new Backend(), watched: false);
        PadMappingPanel panel = Pads(ports, new MidiSettings(), null);
        ComboBox families = Named<ComboBox>(panel, "Family");
        Assert.Equal(KitPads.Families, families.Items.Cast<string>());
        HashSet<string> seen = [];
        for (int i = 0; i < families.Items.Count; i++)
        {
            families.SelectedIndex = i;
            string[] shown = [.. All(panel).OfType<ToggleButton>().Select(AutomationProperties.GetName).Where(n => n.StartsWith("Drum ", StringComparison.Ordinal))];
            Assert.InRange(shown.Length, 1, 27);
            seen.UnionWith(shown);
        }

        Assert.Equal(47, seen.Count);   // none of them is lost
    });

    // ---- the monitor

    private static (Backend Machine, MidiPorts Ports, MidiMonitorPanel Panel) Monitor(Func<string?>? askSave = null)
    {
        Backend machine = new();
        machine.In.AddRange(["Keys", "Pads"]);
        machine.Out.Add("Synth");
        MidiPorts ports = new(machine, watched: false);
        MidiMonitorPanel panel = new(ports, null, askSave);
        panel.Opened();
        return (machine, ports, panel);
    }

    [Fact]
    public void The_monitor_shows_both_directions_and_filters_without_losing_a_message() => WpfThread.Run(() =>
    {
        (Backend machine, MidiPorts ports, MidiMonitorPanel panel) = Monitor();
        machine.Live("Keys").Send(0x90, 60, 100);
        machine.Live("Pads").Send(0xE2, 127, 127);
        ports.Send("Synth", [0xB0, 7, 90]);
        panel.ShowNew();
        Assert.Equal(["in", "in", "out"], panel.Rows.Select(r => r.Direction));
        Assert.Equal("+100 %  (+2 st)", panel.Rows[1].Data);
        Named<ComboBox>(panel, "Device").SelectedItem = "Pads";
        Assert.Equal(["Bend"], panel.Rows.Select(r => r.Type));
        Assert.Equal("3 messages, 2 not shown by the filter", panel.Counts);
        Named<ComboBox>(panel, "Device").SelectedIndex = 0;
        Named<ComboBox>(panel, "Channel").SelectedIndex = 3;
        Assert.Single(panel.Rows);
        Named<ComboBox>(panel, "Channel").SelectedIndex = 0;
        Named<TextBox>(panel, "Search").Text = "velocity 100";
        Assert.Equal(["Note on"], panel.Rows.Select(r => r.Type));
        Named<TextBox>(panel, "Search").Text = string.Empty;
        Assert.Equal(3, panel.Rows.Count);
        panel.Closed();
        Assert.False(machine.IsLive("Keys"));
        ports.Dispose();
    });

    [Fact]
    public void Pause_holds_the_table_and_loses_nothing() => WpfThread.Run(() =>
    {
        (Backend machine, MidiPorts ports, MidiMonitorPanel panel) = Monitor();
        machine.Live("Keys").Send(0x90, 60, 100);
        panel.ShowNew();
        panel.Pause(true);
        machine.Live("Keys").Send(0x90, 61, 100);
        machine.Live("Keys").Send(0xB0, 7, 1);
        panel.ShowNew();
        Assert.Single(panel.Rows);
        Assert.Equal("3 messages. Paused, 2 new.", panel.Counts);
        Named<ComboBox>(panel, "Type").SelectedItem = "Control";
        Assert.Empty(panel.Rows);   // a filter looks at what was there when it was paused
        Named<ComboBox>(panel, "Type").SelectedIndex = 0;
        Assert.Single(panel.Rows);
        panel.Pause(false);
        Assert.Equal(3, panel.Rows.Count);
        panel.Closed();
        ports.Dispose();
    });

    [Fact]
    public void A_flood_stays_within_its_bounds_and_the_driver_never_waits_for_the_window() => WpfThread.Run(() =>
    {
        (Backend machine, MidiPorts ports, MidiMonitorPanel panel) = Monitor();
        Backend.Input keys = machine.Live("Keys");
        // ten seconds of 2,000 messages a second, looked at ten times a second
        for (int look = 0; look < 100; look++)
        {
            for (int i = 0; i < 200; i++) keys.Send(0xB0, 1, i % 128);
            panel.ShowNew();
        }

        Assert.Equal(MidiMonitorPanel.MostRows, panel.Rows.Count);
        Assert.StartsWith("20,000 messages", panel.Counts, StringComparison.Ordinal);
        // nobody looks: the queue is bounded, and what was left out is said
        for (int i = 0; i < MidiMonitor.MostWaiting + 7; i++) keys.Send(0xB0, 1, 5);
        panel.ShowNew();
        Assert.Equal("7 messages were left out.", panel.Rows[^1].Data);
        Assert.Equal(MidiMonitorPanel.MostRows, panel.Rows.Count);
        panel.Closed();
        ports.Dispose();
    });

    [Fact]
    public void A_driver_thread_allocates_nothing_big_and_takes_no_lock_of_the_window() => WpfThread.Run(() =>
    {
        (Backend machine, MidiPorts ports, MidiMonitorPanel panel) = Monitor();
        Backend.Input keys = machine.Live("Keys");
        // the window's thread is this one and does not pump: a driver that waited for it would never end
        Thread driver = new(() =>
        {
            for (int i = 0; i < 1000; i++) keys.Send(0x90, 60, 100);
        });
        driver.Start();
        Assert.True(driver.Join(TimeSpan.FromSeconds(30)), "the thread of the driver waits for the window");
        panel.ShowNew();
        Assert.Equal(1000, panel.Rows.Count);
        panel.Closed();
        ports.Dispose();
    });

    [Fact]
    public void An_export_has_a_head_line_and_every_byte_of_a_long_message() => WpfThread.Run(() =>
    {
        string path = Path.Combine(Path.GetTempPath(), "ample-monitor-" + Guid.NewGuid().ToString("N") + ".txt");
        (Backend machine, MidiPorts ports, MidiMonitorPanel panel) = Monitor(() => path);
        try
        {
            machine.Live("Keys").SysEx([0xF0, .. Enumerable.Repeat((byte)0x11, 200), 0xF7]);
            panel.ShowNew();
            Assert.EndsWith("…", panel.Rows[0].Bytes, StringComparison.Ordinal);   // the row is cut off, the message is not
            Assert.Equal(202, panel.Rows[0].Whole.Split(' ').Length);
            panel.ShowColumns(timeOfDay: true, withBytes: false);
            Assert.Single(panel.Rows);
            panel.Export();
            string[] lines = File.ReadAllLines(path);
            Assert.StartsWith("Seconds\tTime\tDirection", lines[0], StringComparison.Ordinal);
            Assert.EndsWith("11 F7", lines[1], StringComparison.Ordinal);
            Assert.Equal(lines[0].Split('\t').Length, lines[1].Split('\t').Length);
        }
        finally
        {
            panel.Closed();
            ports.Dispose();
            File.Delete(path);
        }
    });

#if EXPERIMENTAL
    // ---- the controller strip of Perform

    private static PerformanceWindow Perform()
    {
        PerformanceLayout layout = PerformanceLayout.Empty.AddLane("Drums").Layout!.AddClip("Drums", "a", "Kick").Layout!.AddClip("Drums", "b", "Snare").Layout!;
        return new PerformanceWindow(layout, new PerformanceHost("song", [], PlayMode.Fuse, _ => (null, null), _ => null, (_, _) => { }));
    }

    private static void With(Backend machine, Action<PerformanceWindow> body) => WpfThread.Run(() =>
    {
        (MidiPorts was, InputRouter router) = (LiveMidi.Ports, LiveMidi.Router);
        using MidiPorts ports = new(machine, watched: false);
        (LiveMidi.Ports, LiveMidi.Router) = (ports, new InputRouter());
        PerformanceWindow window = Perform();
        try
        {
            window.ListenToDevices();
            body(window);
        }
        finally
        {
            window.Close();
            (LiveMidi.Ports, LiveMidi.Router) = (was, router);
        }
    });

    private static MidiMessage Note(int number, string device = "Box") => new(MidiKind.Note, 9, number, 100) { Device = device };

    [Fact]
    public void Perform_needs_no_Connect_and_says_what_is_there()
    {
        Backend machine = new();
        machine.In.Add("Box");
        With(machine, window =>
        {
            Assert.True(LiveMidi.Ports.IsOpen("Box"));
            Assert.DoesNotContain(All(window.Strip).OfType<ButtonBase>(), b => AutomationProperties.GetName(b).Contains("onnect", StringComparison.Ordinal));
            Assert.Contains(Texts(window.Strip), t => t == "Box");
            Assert.Equal("No pads mapped. Press Map, click a clip, then hit a pad.", window.Strip.EmptyText);
        });
        Assert.False(machine.IsLive("Box"));   // closed with the window
        With(new Backend(), window => Assert.StartsWith("No device.", window.Strip.EmptyText, StringComparison.Ordinal));
    }

    [Fact]
    public void Map_ties_a_control_shows_it_on_the_picture_and_asks_before_it_takes_one_that_is_used()
    {
        Backend machine = new();
        machine.In.Add("Box");
        With(machine, window =>
        {
            long now = 0;
            window.MidiNow = () => now;
            Press(Named<Button>(window.Strip, "Map"));
            Press(Named<Button>(window.Strip, "Map Stop all"));
            Assert.Equal(LearnPhase.Waiting, window.Strip.Prompt.Phase);
            window.OnMidiMessage(Note(36));
            Assert.Equal((LearnPhase.Assigned, "Stop all"), (window.Strip.Prompt.Phase, window.Strip.Pads.FaceOf(0)!.Title));

            // the same pad for something else: the first touch asks, more of the same touch is no answer, a second touch replaces
            Press(Named<Button>(window.Strip, "Map Transition"));
            window.OnMidiMessage(Note(36));
            Assert.Equal(LearnPhase.Conflict, window.Strip.Prompt.Phase);
            Assert.Contains("Stop all", window.Strip.Prompt.Text, StringComparison.Ordinal);
            now = 100;
            window.OnMidiMessage(Note(36));
            window.OnMidiMessage(Note(37));   // another control is no answer either
            Assert.Equal(MidiTargets.StopAll, window.Midi.Bindings.Single().Target);
            now = 900;
            window.OnMidiMessage(Note(36));
            Assert.Equal(MidiTargets.Transition, window.Midi.Bindings.Single().Target);
            Press(Named<Button>(window.Strip, "Undo"));
            Assert.Equal(MidiTargets.StopAll, window.Midi.Bindings.Single().Target);
        });
    }

    [Fact]
    public void Map_outlines_what_can_be_mapped_and_a_click_on_it_waits_instead_of_playing()
    {
        Backend machine = new();
        machine.In.Add("Box");
        With(machine, window =>
        {
            FrameworkElement screen = (FrameworkElement)window.Content;
            screen.Measure(new Size(1400, 860));
            screen.Arrange(new Rect(0, 0, 1400, 860));
            screen.UpdateLayout();
            MapOverlay overlay = ((Grid)screen).Children.OfType<MapOverlay>().Single();
            Assert.Equal(Visibility.Collapsed, overlay.Visibility);   // it is in nobody's way while Map is off
            window.SetMapping(true);
            screen.UpdateLayout();
            string pad = MidiTargets.Pad("Drums", "a");
            IReadOnlyList<MapTarget> targets = window.MapTargets();
            Assert.Subset(targets.Select(t => t.Target).ToHashSet(), new HashSet<string> { pad, MidiTargets.Pad("Drums", "b"), MidiTargets.StopAll, MidiTargets.Quantize, MidiTargets.Crossfader });
            Assert.All(targets, t => Assert.True(t.Place.Width > 0 && t.Place.Height > 0));
            Assert.Equal(pad, overlay.TargetAt(Middle(targets.Single(t => t.Target == pad).Place))?.Target);
            Assert.Null(overlay.TargetAt(new Point(1, 1)));   // a click beside them goes to the screen
            overlay.Pick(Middle(targets.Single(t => t.Target == pad).Place));
            Assert.True(window.MapTargets().Single(t => t.Target == pad).Waits);
            window.OnMidiMessage(Note(36));
            MapTarget tied = window.MapTargets().Single(t => t.Target == pad);
            Assert.Equal((false, "Note C2, channel 10"), (tied.Waits, tied.Control));
            window.SetMapping(false);
            Assert.Equal(Visibility.Collapsed, overlay.Visibility);
        });

        static Point Middle(Rect r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));
    }
#endif

    // the notes stand on places of the keyboard, whatever letter Windows puts there: the place of Z has the letter W on an azerty one
    [Theory]
    [InlineData("KeyL", System.Windows.Input.ModifierKeys.None, true)]
    [InlineData("KeyL", System.Windows.Input.ModifierKeys.Control, false)]
    [InlineData("KeyZ", System.Windows.Input.ModifierKeys.None, false)]   // a key of the layout with two rows only
    [InlineData("", System.Windows.Input.ModifierKeys.None, false)]
    public void A_letter_that_plays_a_note_is_no_shortcut_in_the_Keyboard_panel(string place, System.Windows.Input.ModifierKeys held, bool plays)
    {
        System.Windows.Input.Key key = place.Length == 0 ? System.Windows.Input.Key.Space
            : Enum.GetValues<System.Windows.Input.Key>().First(k => MainWindow.ScanOf(k) == TypingLayout.ScanOf(place));
        Assert.Equal(plays, MainWindow.OwnsKey(key, held));
    }

#if EXPERIMENTAL
    [Fact]
    public void Removing_all_mappings_asks_with_the_number_and_one_can_be_brought_back()
    {
        Backend machine = new();
        machine.In.Add("Box");
        With(machine, window =>
        {
            window.SetMapping(true);
            foreach ((string text, int note) in new[] { ("Stop all", 36), ("Transition", 37) })
            {
                Press(Named<Button>(window.Strip, "Map " + text));
                window.OnMidiMessage(Note(note));
            }

            MenuItem Item(ItemsControl at, string header) => at.Items.OfType<MenuItem>().Single(i => i.Header is string h && h == header);
            void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            window.MappingRows()[0].Remove();   // the table of MIDI Mappings
            Assert.Single(window.Midi.Bindings);
            Press(Named<Button>(window.Strip, "Undo"));
            Assert.Equal(2, window.Midi.Bindings.Count);

            List<string> asked = [];
            bool answer = false;
            window.AskMidi = (_, question, _) =>
            {
                asked.Add(question);
                return answer;
            };
            Click(Item(window.MidiMenu(), "Remove all mappings…"));
            Assert.Equal(2, window.Midi.Bindings.Count);
            answer = true;
            Click(Item(window.MidiMenu(), "Remove all mappings…"));
            Assert.Empty(window.Midi.Bindings);
            Assert.All(asked, q => Assert.Equal("Remove 2 mappings of this set?", q));
        });
    }

    [Fact]
    public void A_fader_is_picked_up_and_the_crossfader_is_one_of_them()
    {
        Backend machine = new();
        machine.In.Add("Box");
        With(machine, window =>
        {
            MidiMessage Cc(int value) => new(MidiKind.Cc, 0, 7, value) { Device = "Box" };
            Slider fader = Named<Slider>(window, "Crossfader");
            window.SetMapping(true);
            Press(Named<Button>(window.Strip, "Map Crossfader"));
            window.OnMidiMessage(Cc(10));
            window.SetMapping(false);
            window.OnMidiMessage(Cc(12));
            Assert.Equal(0.5, fader.Value);   // it stands elsewhere: nothing jumps
            window.OnMidiMessage(Cc(70));   // it passed the value
            Assert.Equal(70 / 127.0, fader.Value, 6);
        });
    }

    [Fact]
    public void Every_control_of_a_deck_is_a_target_with_a_name_of_its_own()
    {
        Assert.All(MidiTargets.Decks, d => Assert.True(MidiTargets.IsTarget(d.Target)));
        Assert.Equal(MidiTargets.Decks.Count, MidiTargets.Decks.Select(d => d.Target).Concat(MidiTargets.Decks.Select(d => d.Name)).Distinct().Count() / 2);
        Assert.True(MidiTargets.IsContinuous("deck-a-up-fader"));
        Assert.False(MidiTargets.IsContinuous("deck-b-cue"));
        MidiMap map = MidiMap.Empty.Bind(new MidiMessage(MidiKind.Cc, 0, 7, 1), "deck-a-low");
        Assert.Equal("deck-a-low", MidiMap.Parse(map.ToJson()).Bindings.Single().Target);
    }

    [Fact]
    public void The_type_of_a_jog_wheel_is_in_the_menu_and_a_folded_strip_keeps_its_line()
    {
        Backend machine = new();
        machine.In.Add("Box");
        With(machine, window =>
        {
            window.SetMapping(true);
            Press(Named<Button>(window.Strip, "Map Jog A"));
            window.OnMidiMessage(Note(36));   // a pad is no wheel
            Assert.Equal(LearnPhase.Waiting, window.Strip.Prompt.Phase);
            window.OnMidiMessage(new MidiMessage(MidiKind.Cc, 0, 85, 1) { Device = "Box" });
            MenuItem type = window.MidiMenu().Items.OfType<MenuItem>().Single(i => i.Header is "Jog A: knob type");
            Assert.True(type.IsEnabled);
            type.Items.OfType<MenuItem>().First(i => !i.IsChecked).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.NotEqual(KnobEncoding.Twos, window.Midi.Bindings.Single().Encoding);
            window.Strip.Fold(true);
            Assert.True(window.Strip.Folded);
            Assert.Contains(Texts(window.Strip), t => t == "Box");
        });
    }
#endif
}
