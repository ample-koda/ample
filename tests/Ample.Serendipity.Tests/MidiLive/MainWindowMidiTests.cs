using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Language;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>M25: MIDI in the real main window with a fake machine: the switch, the sounds, a device that is pulled out, all notes off, and a learned knob. No device.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class MainWindowMidiTests
{
    private readonly Backend machine = new();
    private readonly Sound keys = new();
    private readonly Sound pads = new();
    private int stops;

    // the window with the fake machine; what the process had is put back
    private void Check(Action<MainWindowRig> body)
    {
        machine.In.Add("Keys");
        (IMidiBackend was, var sounds, MidiPorts ports, InputRouter router) = (LiveMidi.Machine, LiveMidi.Sounds, LiveMidi.Ports, LiveMidi.Router);
        LiveMidi.Machine = machine;
        LiveMidi.Sounds = ((target, _, _, _) => Task.FromResult<ILiveInstrument?>(target == LiveTarget.Drums ? pads : keys), () => stops++);
        try
        {
            MainWindowRig.Check(body);
        }
        finally
        {
            (LiveMidi.Machine, LiveMidi.Sounds, LiveMidi.Ports, LiveMidi.Router) = (was, sounds, ports, router);
        }
    }

    private static void Switch(MainWindowRig rig, bool on)
    {
        ToggleButton button = (ToggleButton)rig.Window.FindName("MidiInButton");
        button.IsChecked = on;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static MenuItem Item(DependencyObject root, string id) => All(root).OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == id);

    private static IEnumerable<DependencyObject> All(DependencyObject root) =>
        LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().SelectMany(c => All(c).Prepend(c));

    [Fact]
    public void MIDI_in_plays_the_sounds_of_the_window_and_gives_them_back() => Check(rig =>
    {
        Assert.Empty(machine.Opened);   // no port is opened before the person asks
        Switch(rig, true);
        WpfThread.PumpUntil(() => LiveMidi.Router.Hear(Of(LivePorts.Screen, 0x90, 1, 1)), 0);   // the sounds came in
        LiveMidi.Router.AllNotesOff();
        keys.Heard.Clear();
        pads.Heard.Clear();
        machine.Live("Keys").Send(0x90, 60, 100);
        machine.Live("Keys").Send(0x99, 36, 100);
        Assert.Equal(["on 1 60 100"], keys.Heard);
        Assert.Equal(["on 10 36 100"], pads.Heard);

        machine.In.Clear();
        LiveMidi.Ports.Refresh();
        Assert.Equal("off 1 60", keys.Heard[^1]);
        machine.In.Add("Keys");
        LiveMidi.Ports.Refresh();
        machine.Live("Keys").Send(0x90, 62, 100);
        Item(rig.Window, "AllNotesOff").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["off 1 62", "all sound off"], keys.Heard[^2..]);

        Assert.Equal(0, stops);
        Switch(rig, false);
        Assert.False(machine.IsLive("Keys"));
        Assert.Equal(1, stops);   // the keyboard is closed and MIDI in is off
        Assert.False(LiveMidi.Router.Hear(Of(LivePorts.Screen, 0x90, 60, 100)));
    });

    [Fact]
    public void A_learned_knob_turns_its_parameter_and_no_sound() => Check(rig =>
    {
        try
        {
            Switch(rig, true);
            WpfThread.PumpUntil(() => LiveMidi.Router.Hear(Of(LivePorts.Screen, 0x90, 1, 1)), 0);
            LiveMidi.Router.AllNotesOff();
            keys.Heard.Clear();
            machine.Live("Keys").Send(0xB0, 21, 10);
            Assert.Equal(["control 1 21 10"], keys.Heard);   // not learned: the sound gets it
            KnobLearn.Learn(new LearnTarget("low", "gain"));
            machine.Live("Keys").Send(0xB0, 21, 20);
            WpfThread.PumpUntil(() => KnobLearn.State.Lookup(1, 21) is not null, 0);
            machine.Live("Keys").Send(0xB0, 21, 30);
            machine.Live("Keys").Send(0xB0, 22, 40);
            Assert.Equal(["control 1 21 10", "control 1 22 40"], keys.Heard);
            KnobLearn.Remove(KnobLearn.ControlsOf(new LearnTarget("low", "gain")));   // removed: the table follows at once
            machine.Live("Keys").Send(0xB0, 21, 50);
            Assert.Equal("control 1 21 50", keys.Heard[^1]);
        }
        finally
        {
            KnobLearn.Use(null);
        }
    });

    [Fact]
    public void A_Launchkey_a_crash_left_in_its_DAW_mode_is_put_back_once_when_the_integration_is_off() => Check(rig =>
    {
        const string control = "MIDIIN2 (Launchkey Mini MK4 37)", output = "MIDIOUT2 (Launchkey Mini MK4 37)";
        StudioSettings settings = (StudioSettings)typeof(MainWindow)
            .GetField("settings", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(rig.Window)!;
        settings.Midi.LaunchkeyIntegration = false;
        Switch(rig, true);
        Assert.Empty(machine.Sent);   // it is not there yet
        machine.In.Add(control);
        machine.Out.Add(output);
        LiveMidi.Ports.Refresh();
        WpfThread.PumpUntil(() => machine.Sent.Contains(output + ": 9F 0C 00"), 0);   // DAW mode off
        int sent = machine.Sent.Count;
        machine.In.Add("Piano");
        LiveMidi.Ports.Refresh();
        Switch(rig, true);
        Assert.Equal(sent, machine.Sent.Count);
    });

    [Fact]
    public void The_choices_for_recording_are_kept_in_the_settings_file() => Check(rig =>
    {
        LiveMidi.Router.SetOptions(new RouterOptions());
        KnobLearn.RunCommand!("metronome");
        Assert.True(StudioSettings.Load(StudioSettings.DefaultPath).Midi.Take.Metronome);
        Assert.False(LiveMidi.Router.Options.PortsPlay);   // the choices of the window are used again: MIDI in is off
        KnobLearn.RunCommand!("metronome");
        Assert.False(StudioSettings.Load(StudioSettings.DefaultPath).Midi.Take.Metronome);
    });

    private static void Pump(MainWindowRig rig)
    {
        bool pumped = false;
        rig.Window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => pumped = true);
        WpfThread.PumpUntil(() => pumped, 0);
    }

    private static AvalonDock.Layout.LayoutAnchorable? Tab(MainWindowRig rig, string id) =>
        AvalonDock.Layout.Extensions.Descendents(rig.Window.Dock.Layout).OfType<AvalonDock.Layout.LayoutAnchorable>().FirstOrDefault(a => a.ContentId == id);

    // a click on an item of a menu, as the person does it: the menu, then the item
    private static int Menu(MainWindowRig rig, string id)
    {
        MenuItem item = Item(rig.Window, id);
        if (item.IsCheckable) item.IsChecked = !item.IsChecked;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Pump(rig);
        return 2;
    }

    [Fact]
    public void A_panel_opens_beside_the_error_list_listens_only_while_it_is_open_and_comes_back_with_the_layout() => Check(rig =>
    {
        Assert.Null(Tab(rig, "midi-monitor"));   // nothing new is shown before the person asks
        Menu(rig, "MidiMonitor");
        Assert.True(machine.IsLive("Keys"));   // the monitor listens, also with MIDI in off
        Assert.Same(Tab(rig, "errors")!.Parent, Tab(rig, "midi-monitor")!.Parent);
        Menu(rig, "MidiDevices");
        Assert.True(machine.IsLive("Keys"));   // behind another tab it is still open
        string saved = rig.Window.SerializeDock()!;
        Tab(rig, "midi-monitor")!.Hide();
        Pump(rig);
        Assert.False(machine.IsLive("Keys"));
        object? view = Tab(rig, "midi-devices")!.Content;
        Assert.True(rig.Window.RestoreDock(saved));
        Pump(rig);
        Assert.True(machine.IsLive("Keys"));
        Assert.Same(view, Tab(rig, "midi-devices")!.Content);   // one view, in the tab that is there now
    });

    [Fact]
    public void A_new_device_is_offered_once_and_nothing_is_opened_for_it() => Check(rig =>
    {
        InlineMessage notice = (InlineMessage)rig.Window.FindName("MidiNotice");
        MainWindowRig.Do(rig.Window.LookForNewDevicesAsync());
        Assert.Equal("Keys is connected.", notice.Text);
        Assert.Empty(machine.Opened);
        All(notice).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Close the message").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        MainWindowRig.Do(rig.Window.LookForNewDevicesAsync());
        Assert.Equal(string.Empty, notice.Text);   // no is no
        machine.In.Add("Other");
        MainWindowRig.Do(rig.Window.LookForNewDevicesAsync());
        Assert.Equal("Other is connected.", notice.Text);
        machine.In.Remove("Other");
        MainWindowRig.Do(rig.Window.LookForNewDevicesAsync());
        Assert.Equal(string.Empty, notice.Text);
    });

    [Fact]
    public void Plugins_on_the_keys_is_grey_until_it_can_be_chosen_and_then_follows_the_project() => Check(rig =>
    {
        System.Reflection.FieldInfo place = typeof(MainWindow).GetField("pluginsOnKeys", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        MenuItem play = (MenuItem)rig.Window.FindName("PlayMenu"), menu = (MenuItem)rig.Window.FindName("PluginsOnKeysMenu");
        void Open() => play.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, play));
        place.SetValue(rig.Window, null);
        Open();
        Assert.False(menu.IsEnabled);
        Assert.Contains("project", (string)menu.ToolTip, StringComparison.Ordinal);
        Assert.True(rig.Window.Run("plugins-on-keys"));   // it says why, and does nothing
        bool own = false;
        (Func<bool> IsOwn, Action<bool> SetOwn)? function = (() => own, on => own = on);
        place.SetValue(rig.Window, function);
        Open();
        Assert.True(menu.IsEnabled);
        Assert.Equal([true, false], menu.Items.OfType<MenuItem>().Select(i => i.IsChecked));
        rig.Window.Run("plugins-on-keys");
        Assert.True(own);
        Assert.Equal([false, true], menu.Items.OfType<MenuItem>().Select(i => i.IsChecked));
        menu.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.False(own);
        Assert.Equal("plugins-on-keys", Assert.Single(KeyMap.Commands, c => c.DefaultKeys == "Ctrl+Alt+K").Id);
    });

    // walk 1 of the audit: the first keyboard until a recorded clip, at most 4 clicks
    [Fact]
    public void From_a_first_keyboard_to_a_recorded_clip_takes_four_clicks() => Check(rig =>
    {
        int clicks = 0;
        void Click(ButtonBase button)
        {
            clicks++;
            if (button is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump(rig);
        }

        MainWindowRig.Do(rig.Window.LookForNewDevicesAsync());
        InlineMessage notice = (InlineMessage)rig.Window.FindName("MidiNotice");
        Click(All(notice).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Play with it"));
        WpfThread.PumpUntil(() => LiveMidi.Router.Hear(Of(LivePorts.Screen, 0x90, 1, 1)), 0);
        LiveMidi.Router.AllNotesOff();
        ToggleButton rec = (ToggleButton)rig.Window.FindName("RecordButton");
        Click(rec);
        Assert.True(rec.IsChecked);   // it records, without Fuse
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        LiveMidi.Router.Hear(Of("Keys", 0x90, 60, 100, now));
        LiveMidi.Router.Hear(Of("Keys", 0x80, 60, 0, now + (System.Diagnostics.Stopwatch.Frequency / 4)));
        Pump(rig);
        Click(rec);
        Assert.False(rec.IsChecked);
        KeyboardPanel panel = (KeyboardPanel)Tab(rig, "keyboard")!.Content;
        WpfThread.PumpUntil(() => panel.IsReviewing, 0);
        Click(All(panel).OfType<ButtonBase>().First(b => AutomationProperties.GetName(b).StartsWith("Keep in", StringComparison.Ordinal)
            || AutomationProperties.GetName(b).StartsWith("Keep as", StringComparison.Ordinal)));
        SongDocument song = rig.Window.OpenDocuments().OfType<SongDocument>().First();
        Assert.Contains("midi-clip", song.Text, StringComparison.Ordinal);
        Assert.InRange(clicks, 1, 4);

        // another instrument for the next take, without the board: the menu and the block
        clicks = 0;
        song.EditSong((text, _) => SongEditResult.Of(text + "\nsynth chosenhere {\n  wave sine\n}\n"), "Added");
        WpfThread.PumpUntil(() => panel.Instruments.Rows.Any(r => r.Text == "chosenhere (synth)"), 0, 60_000);
        Click(All(panel).OfType<Flyout>().Single(f => ToolTipOf(f) == "What the keys play"));
        Click(All(panel.Instruments).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "chosenhere (synth)"));
        Assert.Equal("chosenhere", song.ChosenBlock);
        Assert.Equal(2, clicks);

        static string? ToolTipOf(FrameworkElement of) => of.ToolTip as string;
    });

    [Fact]
    public void Record_goes_on_when_the_keyboard_is_closed_and_the_take_waits_in_it() => Check(rig =>
    {
        Switch(rig, true);
        ToggleButton rec = (ToggleButton)rig.Window.FindName("RecordButton");
        rec.IsChecked = true;
        rec.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(rig);
        KeyboardPanel panel = (KeyboardPanel)Tab(rig, "keyboard")!.Content;
        Assert.True(panel.Takes.IsOn);   // one recorder
        Tab(rig, "keyboard")!.Hide();
        Pump(rig);
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        LiveMidi.Router.Hear(Of("Keys", 0x90, 60, 100, now));
        LiveMidi.Router.Hear(Of("Keys", 0x80, 60, 0, now + (System.Diagnostics.Stopwatch.Frequency / 4)));
        Assert.True(rec.IsChecked);
        rec.IsChecked = false;
        rec.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(rig);
        Assert.False(panel.Takes.IsOn);
        Assert.Same(panel, Tab(rig, "keyboard")!.Content);   // Stop shows the panel again, with the take
        Assert.True(Tab(rig, "keyboard")!.IsVisible);
    });

    [Fact]
    public void The_Studio_does_not_close_over_a_take_that_waits() => Check(rig =>
    {
        Switch(rig, true);
        ToggleButton rec = (ToggleButton)rig.Window.FindName("RecordButton");
        rec.IsChecked = true;
        rec.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(rig);
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        LiveMidi.Router.Hear(Of("Keys", 0x90, 60, 100, now));
        LiveMidi.Router.Hear(Of("Keys", 0x80, 60, 0, now + (System.Diagnostics.Stopwatch.Frequency / 4)));
        WpfThread.PumpUntil(() => rig.Window.Takes.State == TakeState.Recording, 0);
        rig.Window.Takes.Stop();
        Assert.NotNull(rig.Window.Takes.Pending);
        rig.Expect(Product.Title, dialog => dialog.Close());   // the question about the take; closed without an answer it changes nothing
        rig.Window.Close();
        Assert.True(rig.Window.IsVisible);
        Assert.NotNull(rig.Window.Takes.Pending);
    });

    // the first thing a Launchkey owner tries: MIDI Learn on a fader, then an encoder that the profile uses itself
    [Fact]
    public void A_Launchkey_encoder_is_learned_on_a_fader_and_the_profile_has_it_back_when_the_mapping_goes()
    {
        const string first = "Launchkey Mini MK4 37", control = "MIDIIN2 (Launchkey Mini MK4 37)", output = "MIDIOUT2 (Launchkey Mini MK4 37)";
        machine.In.AddRange([first, control]);
        machine.Out.AddRange([first, output]);
        Check(rig =>
        {
            LearnTarget fader = new("low", "gain");
            try
            {
                Switch(rig, true);
                WpfThread.PumpUntil(() => machine.Sent.Contains(output + ": 9F 0C 7F"), 0);   // the profile took the device over
                List<LiveMidiMessage> profile = [];
                LiveMidi.Router.SetProfiles([new Watcher(profile)]);
                machine.Live(control).Send(0xBF, 21, 60);
                Assert.Single(profile);   // nothing waits: the encoder is the profile's
                KnobLearn.Learn(fader);
                machine.Live(control).Send(0xB6, 0x1E, 2);   // an answer of the device is no control
                Assert.Equal(2, profile.Count);
                machine.Live(control).Send(0xBF, 21, 61);
                WpfThread.PumpUntil(() => KnobLearn.State.Find("16:21")?.Target == fader, 0);
                machine.Live(control).Send(0xBF, 21, 62);
                Assert.Equal(2, profile.Count);   // mapped: the profile gave it up
                machine.Live(control).Send(0xBF, 22, 62);
                Assert.Equal(3, profile.Count);   // the others are still its own
                KnobLearn.Remove(KnobLearn.ControlsOf(fader));
                machine.Live(control).Send(0xBF, 21, 63);
                Assert.Equal(4, profile.Count);
            }
            finally
            {
                KnobLearn.Use(null);
            }
        });
    }

    private sealed class Watcher(List<LiveMidiMessage> heard) : IDeviceProfile
    {
        public string Name => "Watcher";

        public MidiPortRole? RoleOf(string port) => null;

        public bool Handle(LiveMidiMessage message)
        {
            heard.Add(message);
            return true;
        }

        public void Dispose()
        {
        }
    }

    [Fact]
    public void A_value_that_was_turned_just_before_closing_is_in_the_song_before_the_question() => Check(rig =>
    {
        try
        {
            rig.Song.AddBlock("mixer");
            WpfThread.PumpUntil(() => rig.Song.Parsed?.Blocks.Any(b => b.Type == "mixer") == true, 0);
            rig.Song.MarkSaved(rig.Song.Text);
            string block = rig.Song.Parsed!.Blocks.Single(b => b.Type == "mixer").Name;
            Assert.True(KnobLearn.Song!.Turn(new LearnTarget(block, "fader"), 0.25));
            Assert.False(rig.Song.Dirty);
            rig.Expect(Product.Title, dialog => dialog.Close());   // the question to save, which knows of it
            rig.Window.Close();
            Assert.True(rig.Song.Dirty);
            Assert.True(rig.Window.IsVisible);
        }
        finally
        {
            KnobLearn.Use(null);
        }
    });

    // walk 3: a pad on another drum, at most 3 clicks from a closed panel (the menu, the panel, the drum; the pad is hit on the device)
    [Fact]
    public void A_pad_gets_another_drum_in_three_clicks() => Check(rig =>
    {
        Switch(rig, true);
        int clicks = Menu(rig, "PadMapping");
        PadMappingPanel panel = (PadMappingPanel)Tab(rig, "pad-mapping")!.Content;
        // the song of the test has no drums: the General MIDI kit, whose first family is the kicks
        ToggleButton drum = All(panel).OfType<ToggleButton>().First(b => AutomationProperties.GetName(b) == "Drum Bass Drum 1");
        drum.IsChecked = true;
        drum.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        clicks++;
        machine.Live("Keys").Send(0x99, 38, 100);   // the drum waits for a pad: the one that is hit takes it
        WpfThread.PumpUntil(() => LiveMidi.Router.Options.Pads.ContainsKey(38), 0);
        Assert.Equal(36, LiveMidi.Router.Options.Pads[38]);   // and it plays so at once
        Assert.InRange(clicks, 1, 3);
    });
}
