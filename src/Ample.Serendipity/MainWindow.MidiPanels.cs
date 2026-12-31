using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using Ample.Serendipity.Screens;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// The panels that are made when they are opened first (M25): MIDI Devices, Pad Mapping, MIDI Monitor, and the ones other parts of the Studio hand over
/// (<see cref="AddPanelMaker"/>). They dock like every panel and their place is kept with the layout. A closed panel listens to nothing.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, Func<UserControl>> panelMakers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UserControl> panelViews = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LayoutAnchorable> panelHolders = new(StringComparer.Ordinal);   // the tab that has the view now
    private readonly HashSet<string> panelsOpen = new(StringComparer.Ordinal);
    private readonly DispatcherTimer newDevices = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool lookingForDevices;
    private DisplayHost? displays;

    private MidiDevicesPanel? DevicesPanel => panelViews.GetValueOrDefault("midi-devices") as MidiDevicesPanel;

    private PadMappingPanel? PadsPanel => panelViews.GetValueOrDefault("pad-mapping") as PadMappingPanel;

    /// <summary>Hands a panel over: it is made when the person opens it. The panel can be an <see cref="IStudioPanel"/> to hear when it opens and closes.</summary>
    /// <param name="id">An id of <see cref="PanelLayout.OnDemand"/>.</param>
    /// <param name="make">Makes it.</param>
    internal void AddPanelMaker(string id, Func<UserControl> make) => panelMakers[id] = make;

    // before a layout is read: the layout can hold these panels
    private void WirePanels()
    {
        if (StudioMaterials.On) AddPanelMaker(MixerId, MakeMixerPanel);
        AddPanelMaker(PatternsId, MakeStrumPanel);
        AddPanelMaker("keyboard", MakeKeyboard);
        AddPanelMaker("midi-mappings", () => new MappingsPanel(new MappingsHost
        {
            Others = PerformMappings,
        }));
        AddPanelMaker("midi-devices", () => new MidiDevicesPanel(DevicesHost()));
        AddPanelMaker("pad-mapping", () => new PadMappingPanel(new PadMappingHost
        {
            Ports = LiveMidi.Ports,
            Settings = settings.Midi,
            Changed = SaveMidiChoices,
            Kit = KitOfPads,
            Keys = block => KeysOfDrums((ActiveSong ?? lastSong)?.Parsed, block),
            Listen = ListenToPad,
            AskSound = AskPadSound,
            UseSound = UsePadSoundAsync,
            HasSound = HasPadSound,
            RemoveSound = RemovePadSound,
            AskOpen = () => AskOpenFile("Load a pad preset", "Pad preset (*.json)|*.json"),
            AskSave = () => AskSaveFile("Save the pads as a preset", "Pad preset (*.json)|*.json", "pads.json"),
            Confirm = (title, question) => StudioMessage.Confirm(this, title, question, "Reset", "Cancel", defaultIsNo: true),
        }));
        AddPanelMaker("midi-monitor", () => new MidiMonitorPanel(
            LiveMidi.Ports,
            PictureRun ? null : Path.Combine(StudioFolder.Default, "midi-logs"),
            () => AskSaveFile("Export the MIDI messages", "Text (*.txt)|*.txt", "midi-messages.txt"))
        { BendRange = () => LiveMidi.Router.BendRange });
        newDevices.Tick += (_, _) => RunInWindow(LookForNewDevicesAsync);
        MidiNotice.Dismissed += () =>
        {
            // the device the notice was about when it was closed; it is not asked again
            if (MidiNotice.Tag is string known && settings.Midi.Remember([known]) && !PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
            MidiNotice.Tag = null;
        };
        if (!PictureRun) newDevices.Start();
    }

    // the display of a device and its simulator (part D); the simulator needs no device
    private void WireDisplays(WindowTransport transport)
    {
        LaunchkeyStudio studio = new(() => ActiveSong ?? lastSong, OpenPerform, SetShownLoop, () => transport.PositionBeats)
        {
            OwnSound = OwnSoundOfKeys,
            Sets = () => soundSets,
            OwnProgram = () => settings.Midi.OwnProgram,
            Looks = note => padLooks.GetValueOrDefault(note),
        };
        displays = new DisplayHost(new DisplayParts
        {
            Settings = settings.Midi.Display,
            Save = () =>
            {
                if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
            },
            // the levels the master meter shows (ShowMasterMeter), and the beats of the count-in
            Feed = new LaunchkeyFeed(
                studio,
                transport,
                () => audio.Playing ? (audio.PeakLeft, audio.PeakRight) : (StudioAudioOutput.Shared.PeakLeft, StudioAudioOutput.Shared.PeakRight),
                () => takes.CountIn?.Beats ?? 0)
            {
                StageNow = () => LiveInstruments.Shared.StageOf(LiveTarget.Melody),
            },
            PortsChanged = () =>
            {
                LiveMidi.Ports.Refresh();
                DevicesPanel?.Build();
            },
            Owner = () => this,
        });
        if (PictureRun) return;
        displays.CountStart();
        Dispatcher.BeginInvoke(displays.Restore);
    }

    private void SimulatorClick(object sender, RoutedEventArgs e) => displays?.ShowSimulator(sender is MenuItem { IsChecked: true });

    private void ClosePanels()
    {
        newDevices.Stop();
        foreach (string id in panelsOpen.ToList()) (panelViews[id] as IStudioPanel)?.Closed();
        panelsOpen.Clear();
    }

    private MidiDevicesHost DevicesHost() => new()
    {
        Ports = LiveMidi.Ports,
        Settings = settings.Midi,
        Changed = SaveMidiChoices,
        Clips = () => [.. (ActiveSong ?? lastSong)?.Parsed?.Blocks.Where(b => b.Type == "midi-clip" && !b.Skipped).Select(b => b.Name) ?? []],
        Outputs = () =>
        {
            if (session is not { } project) return null;
            if (!settings.Midi.Outputs.TryGetValue(project.ProjectRoot, out Dictionary<string, MidiOutSetting>? clips)) settings.Midi.Outputs[project.ProjectRoot] = clips = [];
            return clips;
        },
        WhySilent = clip => ClipOutNotes.WhySilent((ActiveSong ?? lastSong)?.Parsed, clip, pipelines),
        GoToLine = line => (ActiveSong ?? lastSong)?.GoToLine(line, 1),
        Clock = ClockInText,
        Profile = () => (deviceProfile as LaunchkeyHost)?.Status ?? string.Empty,
        ProfilePort = () => (deviceProfile as LaunchkeyHost)?.Port,
        LaunchkeyHint = () => LaunchkeyReset.Hint(LiveMidi.Ports.InputNames, settings.Midi.On, settings.Midi.LaunchkeyIntegration),
        Profiled = name => displays is { } d ? d.ProfileOf(name) switch
        {
            LaunchkeyProfiles.Plain => false,
            LaunchkeyProfiles.Automatic => LaunchkeyProtocol.PortOf(name) is not null,
            _ => true,
        } : LaunchkeyProtocol.PortOf(name) is not null,
        ProfileChoice = port => displays is { } d ? DisplayControls.Profile(d, port) : null,
        More = _ =>
        {
            if (displays is not { } d) return null;
            StackPanel row = new() { Orientation = Orientation.Horizontal };
            ComboBox shows = DisplayControls.Display(d);
            shows.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(shows);
            row.Children.Add(DisplayControls.Simulator(d));
            StackPanel splash = new() { Orientation = Orientation.Horizontal };
            ComboBox which = DisplayControls.Splash(d);
            which.Margin = new Thickness(0, 0, 8, 0);
            splash.Children.Add(which);
            splash.Children.Add(DisplayControls.EasterEggs(d));
            StackPanel rows = new();
            rows.Children.Add(new FieldRow("Display", row));
            rows.Children.Add(new FieldRow("Splash", splash));
            return rows;
        },
        Retry = () =>
        {
            UseProfile(false);   // a profile that gave up is made again
            UseMidiChoices();
        },
        SwitchOn = () => SetMidiIn(true),
        OpenPads = () => ShowPanel("pad-mapping"),
        Pressure = PressureChoices(),
    };

    // what pressure does is a setting of the playback, for every device
    private List<(string Label, IReadOnlyList<string> Names, Func<int> Chosen, Action<int> Choose)> PressureChoices()
    {
        Ample.Audio.Live.LivePressure[] modes = Enum.GetValues<Ample.Audio.Live.LivePressure>();
        string[] names = [.. modes.Select(m => m == Ample.Audio.Live.LivePressure.Sound ? "The sound's own" : m.ToString())];
        return
        [
            ("Key pressure", names, () => Math.Max(0, Array.FindIndex(modes, m => m.ToString() == settings.Playback.KeysPressure)), i =>
            {
                settings.Playback.KeysPressure = modes[i].ToString();
                UsePlayback();
            }),
            ("Pad pressure", names, () => Math.Max(0, Array.FindIndex(modes, m => m.ToString() == settings.Playback.PadsPressure)), i =>
            {
                settings.Playback.PadsPressure = modes[i].ToString();
                UsePlayback();
            }),
        ];
    }

    private string? AskOpenFile(string title, string filter)
    {
        Microsoft.Win32.OpenFileDialog dialog = new() { Title = title, Filter = filter };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? AskSaveFile(string title, string filter, string name)
    {
        Microsoft.Win32.SaveFileDialog dialog = new() { Title = title, Filter = filter, FileName = name };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    // a drum of the kit for a moment, through the router as a pad of a device
    private void ListenToPad(int drum)
    {
        int pad = Enumerable.Range(0, 128).FirstOrDefault(n => LiveMidi.Router.Options.Pads.GetValueOrDefault(n, n) == drum, drum);
        LiveMidi.Router.Hear(new LiveMidiMessage(LivePorts.Pads, LiveMidiKind.NoteOn, InputRouter.PadChannel, pad, 100, System.Diagnostics.Stopwatch.GetTimestamp()));
        DispatcherTimer end = new() { Interval = TimeSpan.FromMilliseconds(250) };
        end.Tick += (_, _) =>
        {
            end.Stop();
            LiveMidi.Router.Hear(new LiveMidiMessage(LivePorts.Pads, LiveMidiKind.NoteOff, InputRouter.PadChannel, pad, 0, System.Diagnostics.Stopwatch.GetTimestamp()));
        };
        end.Start();
    }

    // the view of a panel, made the first time; null for an id nobody makes
    private UserControl? PanelView(string? id)
    {
        if (id is null) return null;
        if (panelViews.TryGetValue(id, out UserControl? view)) return view;
        return panelMakers.TryGetValue(id, out Func<UserControl>? make) ? panelViews[id] = make() : null;
    }

    // a view has one place: the tab of before lets go of it
    private void HoldPanel(LayoutAnchorable panel)
    {
        if (panel.ContentId is not { } id || !panelMakers.ContainsKey(id)) return;
        if (panelHolders.TryGetValue(id, out LayoutAnchorable? before) && !ReferenceEquals(before, panel)) before.Content = null;
        panelHolders[id] = panel;
        panel.IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(SyncPanels);
        panel.Closed += (_, _) => Dispatcher.BeginInvoke(SyncPanels);
    }

    // a panel that is in no layout yet: a tab beside the Error List, or below when that is closed
    private LayoutAnchorable? AddPanel(string id)
    {
        if (PanelLayout.OnDemand.FirstOrDefault(p => p.Id == id) is not { } row || PanelView(id) is not { } view) return null;
        LayoutAnchorable added = new() { ContentId = id, Title = row.Title, CanClose = true };
        HoldPanel(added);
        added.Content = view;
        IEnumerable<string> beside = PanelLayout.OnDemand.Select(p => p.Id).Prepend("errors").Prepend(row.NextTo);
        // the panels of MIDI need more than the three lines the Error List opens with; a height the person gave stays
        const double fits = 280;
        if (beside.Where(b => b != id).Select(Panel).FirstOrDefault(p => p is { Parent: LayoutAnchorablePane }) is { Parent: LayoutAnchorablePane pane } neighbour)
        {
            pane.Children.Insert(row.Directly && neighbour.ContentId == row.NextTo ? pane.Children.IndexOf(neighbour) + 1 : pane.Children.Count, added);
            if (pane.DockHeight is { IsAbsolute: true, Value: 180 }) pane.DockHeight = new GridLength(fits);
        }
        else added.AddToLayout(Dock, AnchorableShowStrategy.Bottom);
        Dispatcher.BeginInvoke(SyncPanels);
        return added;
    }

    /// <summary>Gets the recorder of the window.</summary>
    internal TakeSession Takes => takes;

    // a take that was played for a song is not lost when the song or the Studio closes: the person says where it goes; false when they stay (part C, TakeClosing)
    private bool SettleTake(SongDocument? song)
    {
        try
        {
            return TakeClosing.Settle(
                takes, song, keyboardPanel?.WheelRange ?? 2, (question, answers) => ChoiceDialog.Ask(this, Product.Title, question, answers), Clipboard.SetText);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Say("The take was not copied: another program uses the clipboard. It is still here.", ToastKind.Error);
            return false;
        }
    }

    // the Studio closes: a take that runs ends first, so it is asked about too; one that was opened again from the takes is in its song already
    private bool SettleLastTake()
    {
        takes.Stop();
        if (takes.Pending is not { } waits || takes.Kept.Any(k => ReferenceEquals(k.Take, waits) && k.IsWritten)) return true;
        return SettleTake(takes.PendingSong is SongDocument of && OpenDocuments().Contains(of) ? of : null);
    }

    // a panel hears once that it opened or closed, whatever way the layout went
    private void SyncPanels()
    {
        if (windowClosed) return;
        ShowLookOnPanels();
        foreach ((string id, UserControl view) in panelViews.ToList())
        {
            bool open = Panel(id) is { IsVisible: true };
            if (open == panelsOpen.Contains(id)) continue;
            if (open)
            {
                panelsOpen.Add(id);
                if (view is KeyboardPanel keyboard) keyboardPanel = keyboard;
                (view as IStudioPanel)?.Opened();
            }
            else
            {
                panelsOpen.Remove(id);
                (view as IStudioPanel)?.Closed();
                if (view is KeyboardPanel) keyboardPanel = null;
            }

            if (id == "keyboard") RefreshLiveSounds();   // without MIDI in nobody plays any more when it closes: the live output is given back
        }
    }

    // these two write into the song or the project: off while an older state is looked at
    private void ShowLookOnPanels()
    {
        foreach (string id in new[] { "keyboard", "midi-mappings" }) if (panelViews.TryGetValue(id, out UserControl? view)) view.IsEnabled = !LookOnly;
    }

    private void PanelMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } item) return;
        string id = tag["panel:".Length..];
        TogglePanel(id, item.IsChecked);
        SyncPanels();
    }

    private void CaptureClick(object sender, RoutedEventArgs e)
    {
        ShowKeyboard();   // the take is shown there
        keyboardPanel?.KeepPlayed();
    }

    private void KnobMovesClick(object sender, RoutedEventArgs e)
    {
        settings.Midi.Take.KnobMoves = !settings.Midi.Take.KnobMoves;   // it counts from the next take
        SaveMidiChoices();
        PlayKnobMovesItem.IsChecked = settings.Midi.Take.KnobMoves;
    }

    // D14: a device that was never used, while MIDI in is off. Only the names are asked, on another thread; no port is opened
    internal async Task LookForNewDevicesAsync()
    {
        if (settings.Midi.On)
        {
            MidiNotice.Clear();
            return;
        }

        if (lookingForDevices) return;
        lookingForDevices = true;
        try
        {
            IMidiBackend machine = LiveMidi.Machine;
            IReadOnlyList<string> names = MidiPortNames.Unique(await Task.Run(machine.Inputs));
            if (settings.Midi.On || windowClosed) return;
            string? fresh = names.FirstOrDefault(n => !settings.Midi.Ports.ContainsKey(n) && !MidiPortNames.IsControlPort(n));
            if (fresh is null)
            {
                MidiNotice.Clear();   // it was unplugged
                return;
            }

            if (MidiNotice.Text.Length > 0 && (string?)MidiNotice.Tag == fresh) return;
            MidiNotice.Tag = fresh;
            MidiNotice.Show(MessageKind.Info, $"{MidiPortNames.DeviceOf(fresh)} is connected.", "Play with it", () => SetMidiIn(true));
        }
        finally
        {
            lookingForDevices = false;
        }
    }
}
