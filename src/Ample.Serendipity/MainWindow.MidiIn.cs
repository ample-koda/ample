using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using Ample.Serendipity.Tracker;

namespace Ample.Serendipity;

/// <summary>
/// Live MIDI in the window (M25): the one place where the ports, the router, the sounds, the take, the device profile and the transport are tied together
/// (<see cref="WireLiveMidi"/>). Every key goes one way: port or screen, router, sound. MIDI in (K2), the channel and the learned knobs (K3) are switched here.
/// </summary>
public partial class MainWindow
{
    private readonly ClockIn clockIn = new(Stopwatch.Frequency);
    private readonly DispatcherTimer songClockTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private volatile Dictionary<string, MidiPortRole> chosenRoles = [];   // read on the thread that looks at the ports
    private WindowTransport? liveTransport;
    private MidiOutEngine? midiOut;
    private IDisposable? midiInLease;
    private IDisposable? midiOutLease;
    private ClockFollow? clockFollow;   // the clock of a device that leads
    private string? liveSong;   // the song the keys play for
    private volatile Dictionary<string, bool> transportOf = [];   // the devices with a choice of their own for Play and Stop; read on the threads of the drivers
    private readonly List<(string From, string To)> kitNames = [];   // the drum blocks that were renamed since the start, for an undo of it
    private bool stoppedByPerson;   // Stop was pressed and nothing plays since: what is still being made is not the song that goes on
    private readonly TakeSession takes = new();   // hears every key all the time, also while the keyboard is closed
    private LiveSoundFollower? liveSounds;
    private AudioSetupWindow? audioSetup;
    private readonly LatestOnly sentNotes = new();
    private MadeNotes pipelines = MadeNotes.None;   // what the pipelines of the song that is sent make
    private string padsKit = string.Empty;
    private string padsVoices = string.Empty;   // the voices on the keys of that kit
    private Func<IMidiPorts, IStudioTransport, IDeviceProfile?>? makeProfile;   // the Launchkey
    private IDeviceProfile? deviceProfile;
    private bool trackerHangs;   // the last wait for a tracker took too long
    private LaunchkeyReset? launchkeyReset;   // puts a Launchkey back that a crash left in its DAW mode, when the integration is off

    // the ports, before the panels that show them are made; none is opened here
    private void MakeMidiPorts()
    {
        LiveMidi.Ports = new MidiPorts(LiveMidi.Machine, name => chosenRoles.TryGetValue(name, out MidiPortRole role) ? role : null, aside: LiveMidi.OutputThreads);
        takes.Settings = settings.Midi.Take;   // the Keyboard panel shows them when it is made
    }

    // at the start of the window, before anything plays: no port is opened here
    private void WireLiveMidi()
    {
        makeProfile = (made, transport) => new LaunchkeyHost(
            made, transport, m => LiveMidi.Router.Hear(m), () => ActiveSong ?? lastSong, OpenPerform, SetShownLoop)
        {
            DrumOf = note => LiveMidi.Router.Options.Pads.GetValueOrDefault(note, note),   // the lights and the display follow Pad Mapping
            LookOf = note => padLooks.GetValueOrDefault(note),
            Given = IsMappedEncoder,
            OwnSound = OwnSoundOfKeys,
            Sets = () => soundSets,
            OwnProgram = () => settings.Midi.OwnProgram,
            UseOwnProgram = UseOwnProgram,
            Volume = keys => keys
                ? new LaunchkeyVolume(StudioLevel.Keys.Name, StudioLevel.Keys.Value, StudioLevel.Keys.Lowest, StudioLevel.Keys.Highest)
                : new LaunchkeyVolume(
                    "Studio volume",
                    Math.Max(LowestVolumeDb, 20 * Math.Log10(Math.Max(StudioLevel.Studio.Value, 1e-6))),
                    LowestVolumeDb,
                    20 * Math.Log10(StudioLevel.Studio.Highest)),
            SetVolume = (keys, db) =>
            {
                if (keys) StudioLevel.Keys.Set(db);
                else StudioLevel.Studio.Set(db <= LowestVolumeDb ? 0 : Math.Pow(10, db / 20));   // the listening volume, no part of a take
            },
            Mapped = encoder => KnobLearn.KnobOf(ControlKeys.Cc(16, LaunchkeyProtocol.FirstKnob + encoder)),

            // the review is in the Keyboard panel, which opens with every take; while it is closed Play is the song
            Take = () => keyboardPanel is { IsReviewing: true } panel ? new LaunchkeyTake(panel.ChosenBars, panel.IsPlayingTake) : null,
            PlayTake = () => keyboardPanel?.TogglePlayTake() == true,
        };
        liveTransport = new WindowTransport(new TransportHooks
        {
            Playing = () => TransportRules.Act(TransportLoaded, transportPaused) == TransportAct.Pause,
            Loaded = () => TransportLoaded,
            Remaking = () => FuseChainHost.Shared is { Making: true } && !transportPaused && !stoppedByPerson,
            Song = () => FuseChainHost.Shared is { Playing: true } fuse && !audio.Playing ? fuse.PlayingSong : playingSong,
            Recording = () => takes.IsOn,
            Tempo = () => SoundingLine.TempoOf(LineThatSounds()),
            Map = LineThatSounds,
            Seconds = SongSeconds,
            Latency = () => audio.Playing ? AudioPlayer.LatencyMs / 1000.0 : LiveOutputLatency(),   // a built song has an output of its own
            Play = () =>
            {
                if (!builds.ManualBusy) PlayPauseClick(this, new RoutedEventArgs());
            },
            Stop = StopAll,
            Record = () =>
            {
                if (RefusedInLook("Record")) return;   // also for the button of a device
                ShowKeyboard();   // the take is shown there
                takes.Toggle();
            },
            SeekSeconds = SeekTo,
        });
        liveTransport.Changed += () => stoppedByPerson &= !liveTransport.IsPlaying;
        MidiPorts ports = LiveMidi.Ports;
        InputRouter router = LiveMidi.Router = new InputRouter(new StudioChain(), takes, ports.RoleOf);
        ports.Received += message =>
        {
            if (message.Kind == LiveMidiKind.Bend) ShowWheelOf(router, message);
            router.Hear(message);
        };
        ports.Closed += router.PortGone;
        ports.Closed += name =>
        {
            if (ports.InputNames.Contains(name) || MidiPortNames.IsControlPort(name)) return;   // switched off, not pulled out
            Dispatcher.BeginInvoke(() => Say($"{MidiPortNames.DeviceOf(name)} was disconnected. Its notes were ended.", ToastKind.Warning));
        };
        ports.Changed += () => Dispatcher.BeginInvoke(ShowMidiState);
        router.Sounded += (port, pitch, on) =>
        {
            if (port is not (LivePorts.Screen or LivePorts.Computer)) MidiNoteSeen(pitch, on ? 1 : 0);   // the keys on the screen light
        };
        router.Capture(message =>
        {
            if (!KnobLearn.Wants(message)) return false;   // on the thread of the driver: no lock, no allocation
            Dispatcher.BeginInvoke(() => KnobLearn.Hear(message));
            return true;
        });
        LiveInstruments sounds = LiveInstruments.Shared;
        (Func<LiveTarget, SongDocument?, string?, int, Task<ILiveInstrument?>> ask, Action stop) = LiveMidi.Sounds ?? (sounds.ForAsync, sounds.Stop);
        liveSounds = new LiveSoundFollower(router, ask, stop) { AskSet = sounds.ForSetAsync };
        LiveMidi.WantedChanged += RefreshLiveSounds;   // an editor window plays its block
        CurveTurns.Turned += sounds.TurnKnobs;   // a knob that moves is not in the text: the keys take it from here
        sounds.Playhead = SongSeconds;   // the curves of the effects on the keys are read where the song is
        sounds.Struck += router.Restruck;
        sounds.Changed += _ => Dispatcher.BeginInvoke(() => keyboardPanel?.ShowTarget());
        sounds.EffectsChanged += () => Dispatcher.BeginInvoke(() => keyboardPanel?.ShowTarget());
        sounds.JoinedSong += () =>
        {
            if (!settings.Playback.PluginShareTold) Dispatcher.BeginInvoke(() => keyboardPanel?.TellPluginShared());
        };
        StudioAudioOutput.Shared.LatencyStepped += report => Dispatcher.BeginInvoke(() =>
            Status.Text = string.Create(CultureInfo.InvariantCulture, $"Dropouts: live playing uses {report.PeriodMs:0.#} ms buffers now."));
        WireTakes(liveTransport);
        TransportMessages messages = new(liveTransport);
        router.Transport += message => HearTransport(messages, message);
        midiOut = new MidiOutEngine(ports);
        clockFollow = new ClockFollow(new ClockFollowHooks
        {
            Transport = liveTransport,
            HeardBeats = () => liveTransport.HeardBeats,
            Loop = LoopThatPlays,
            ClockOutPorts = () => [.. settings.Midi.Ports.Where(p => p.Value.ClockOut).Select(p => p.Key)],
            Performs = () => FuseChainHost.Shared?.StartOnGrid?.Invoke() == true,
        });
        songClockTimer.Tick += (_, _) =>
        {
            clockFollow.Step();
            midiOut.Song.Observe(liveTransport, liveTransport.HeardBeats, liveTransport.Tempo * SongSpeed.Shared.Speed, Stopwatch.GetTimestamp());
        };
        WireDisplays(liveTransport);
        WirePluginsOnKeys();
        UseMidiChoices();
    }

    private const double LowestVolumeDb = -60;   // of the volumes a device turns: silent

    // what the keys play while no block is chosen
    // another own sound for the keys: from the Keyboard panel or an encoder; the next key plays it
    private void UseOwnProgram(int program)
    {
        settings.Midi.OwnProgram = Math.Clamp(program, 0, 127);
        if (keyboardPanel is { } panel) panel.OwnProgram = settings.Midi.OwnProgram;
        SaveMidiChoices();
        RefreshLiveSounds();
    }

    private string? OwnSoundOfKeys() => !SoundSets.IsOn && (ActiveSong ?? lastSong)?.ChosenBlock is null && LiveInstruments.Shared.SoundOf(LiveTarget.Melody) is { Length: > 0 } sound ? sound : null;

    // an encoder of the Launchkey that a mapping has, as a place or as steps: the profile leaves it alone
    private bool IsMappedEncoder(int encoder)
    {
        int place = LaunchkeyProtocol.FirstKnob + encoder, steps = LaunchkeyProtocol.FirstTurn + encoder;
        bool Learned(int cc) => ControlKeys.Cc(16, cc) is var key && (KnobLearn.State.Find(key) ?? KnobLearn.Global.Find(key)) is not null;
        bool mapped = Learned(place) || Learned(steps);
        if (!mapped) HasPerformMapping(place, steps, ref mapped);
        return mapped;
    }

    // Perform is not in every build (Experimental): these are in MainWindow.Performance.cs, and do nothing where it is left out
    partial void FindPerform(ref ILaunchkeyClips? open);

    partial void HasPerformMapping(int place, int steps, ref bool mapped);

    partial void AddPerformMappings(List<OtherMapping> rows);

    private ILaunchkeyClips? OpenPerform()
    {
        ILaunchkeyClips? open = null;
        FindPerform(ref open);
        return open;
    }

    private List<OtherMapping> PerformMappings()
    {
        List<OtherMapping> rows = [];
        AddPerformMappings(rows);
        return rows;
    }

    // before a song, the project or the Studio closes: what was turned a moment ago and waits for its rest is written now, so the question to save knows of it
    private void LandKnobs()
    {
        KnobLearn.Land();
        (deviceProfile as LaunchkeyHost)?.Flush();
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>().ToList()) song.LandTurns();
    }

    // before the question to save, wherever something closes: what was turned is written, and the trackers have put every edit in their text. False: one still works, so
    // nothing closes and it is said; asked again it goes on, so a tracker that hangs does not hold the Studio
    private async Task<bool> SettleEditsAsync(IReadOnlyList<IStudioDocument> closing)
    {
        LandKnobs();
        if (await TrackerSettling.SettleAsync(TrackersOf(closing), TimeSpan.FromSeconds(10), TimeProvider.System) || trackerHangs)
        {
            trackerHangs = false;
            return true;
        }

        trackerHangs = true;
        Say("The tracker is still writing the last change, so nothing was closed. Close again to go on without it.", ToastKind.Error);
        return false;
    }

    private bool filesLost;   // the person was told that a change of a file is written nowhere: closing again goes on without it

    // a sequence changed from a song is on the disk, or kept as a draft, before its song, its project or the window goes
    private async Task<bool> SettleFilesAsync()
    {
        if (session is not { } open) return true;
        (string? said, bool kept) = await open.LeaveFilesAsync();
        if (said is not null) Say(said, ToastKind.Error);
        if (kept || filesLost)
        {
            filesLost = false;
            return true;
        }

        filesLost = true;
        Say(said + " Nothing was closed. Close again to go on without it.", ToastKind.Error);
        return false;
    }

    // the tabs of the sequences write what waits for their short pause: a build that starts now reads the files
    private void SaveSequenceTabs()
    {
        foreach (TextFileDocument tab in OpenDocuments().OfType<TextFileDocument>()) tab.SaveSequenceNow();
    }

    private static List<TrackerController> TrackersOf(IEnumerable<IStudioDocument> documents) =>
        [.. documents.SelectMany(d => d switch
        {
            TextFileDocument { Tracker: { } view } => new[] { view },
            SongDocument song => song.OpenTrackers,
            _ => Enumerable.Empty<TrackerView>(),
        }).Select(v => v.Controller)];

    // the window closes: the device gets its last messages while its port is still open
    private void CloseLiveMidi()
    {
        songClockTimer.Stop();
        LiveMidi.WantedChanged -= RefreshLiveSounds;
        CurveTurns.Turned -= LiveInstruments.Shared.TurnKnobs;
        LiveMidi.Router.AllNotesOff();
        deviceProfile?.Dispose();
        deviceProfile = null;
        displays?.Dispose();   // after the device: it gets its own screen back
        displays = null;
        midiOut?.Dispose();
        LiveMidi.Ports.Dispose();
        if (takes.IsOn) takes.Stop();
        takes.StopPumping();
        LiveInstruments.Shared.Stop();   // an open output can keep the PC awake
    }

    // where the song is, in seconds (any thread)
    private double SongSeconds() => FuseChainHost.Shared is { Playing: true } fuse && !audio.Playing ? fuse.PositionSeconds : audio.Position.TotalSeconds;

    private static double LiveOutputLatency() => StudioAudioOutput.Shared.OutputLatency.TotalSeconds;

    // the recorder: the song it plays along with, and the latency it takes off what is played (TakeTransport: exactly once)
    private void WireTakes(WindowTransport transport)
    {
        takes.Transport = new TakeTransport(transport, LiveOutputLatency);
        takes.OutputLatencyMs = () => LiveOutputLatency() * 1000;
        // the tempo and the meter where the chosen block starts
        takes.Meter = () => SongTime.Here((ActiveSong ?? lastSong)?.Parsed, (ActiveSong ?? lastSong)?.ChosenBlock) is { } here ? (here.Tempo, here.BeatsPerBar) : (120, 4);
        takes.SongLoop = LoopThatPlays;
        takes.Sounds = () => new TakeSounds(settings.Midi.OwnProgram)
        {
            Voice = LiveInstruments.Shared.VoiceOf,
            Effects = () => LiveInstruments.Shared.EffectsOf(LiveTarget.Melody),
        };
        takes.ShownSong = () => ActiveSong ?? lastSong;
        KnobTape.Shown = () => ActiveSong ?? lastSong;   // the same song as the notes that Capture keeps
        SongKnobs.SongBar = () => Ample.Language.SongPlaces.BarsAt((ActiveSong ?? lastSong)?.Parsed?.Project, SongSeconds());
        takes.Changed += transport.Refresh;   // the record light of a device
        takes.Changed += () =>
        {
            RecordButton.IsChecked = takes.IsOn;   // one Record: the toolbar shows the take, whoever started it
            LiveAdapter.Tell();
            RefreshTransport();
        };
        takes.Said += line => Status.Text = line;
        takes.StartPumping();
    }

    // a knob of a device sets the loop of the song that is shown, as the ruler does
    private void SetShownLoop(LoopRange range)
    {
        if ((ActiveSong ?? lastSong) is not { } song) return;
        song.SetLoop(range);
        LoopRangeChanged(song, range);
    }

    private (double From, double To)? LoopThatPlays() => TakeLoop.Of(
        audio.Playing,
        LoopToggle.IsChecked == true,
        ActiveRegion() is { } region ? (region.From, region.To) : null,
        audio.Length.TotalSeconds,
        FuseChainHost.Shared is { Playing: true, SegmentMode: false } fuse ? fuse.LengthSeconds : 0,
        SoundingLine.TempoOf(LineThatSounds()),
        LineThatSounds());

    // the tempo and the meter of what sounds now; the fields of the window are renewed when the position is drawn, which is later
    internal Ample.Language.ProjectInfo? LineThatSounds() => SoundingLine.Of(
        FuseChainHost.Shared is { Playing: true } fuse && !audio.Playing ? fuse.PlayingSong?.Parsed?.Project : null,
        transportLoaded,
        soundingProject,
        (ActiveSong ?? lastSong)?.Parsed?.Project);

    // a key or the wheel of the keyboard on the screen
    private void HearKeyboard(LiveMidiMessage message)
    {
        if (message.Kind == LiveMidiKind.Bend) LiveMidi.Router.BendRange = keyboardPanel?.WheelRange ?? 2;
        LiveMidi.Router.Hear(message);
    }

    // the choices of the person (Options > MIDI devices, MIDI channel) for the ports, the router, the profile and what is sent
    private void UseMidiChoices()
    {
        MidiSettings chosen = settings.Midi;
        ClockChoice.Settle(chosen, LiveMidi.Ports.OutputOf);
        chosenRoles = chosen.Ports.Select(p => (p.Key, Role: p.Value.ChosenRole())).Where(p => p.Role is not null).ToDictionary(p => p.Key, p => p.Role!.Value);
        transportOf = chosen.Ports.Where(p => p.Value.TransportIn is not null).ToDictionary(p => p.Key, p => p.Value.TransportIn!.Value);
        LiveMidi.Router.SetOptions(new RouterOptions
        {
            PortsPlay = chosen.On,
            Channel = chosen.Channel,
            Rules = chosen.Ports.ToDictionary(p => p.Key, p => new PortRules
            {
                Channel10IsDrums = p.Value.Channel10IsDrums,
                Channel = p.Value.Channel,
                KeysVelocity = p.Value.KeysVelocity,
                PadsVelocity = p.Value.PadsVelocity,
            }),
            Pads = chosen.PadsOf(KitOfPads().Key),
            KeysVelocity = chosen.KeysVelocity,
            PadsVelocity = chosen.PadsVelocity,
        });
        LookAtPads();
        UseProfile(chosen.On && chosen.LaunchkeyIntegration);
        clockFollow?.Use(chosen.FollowClock ? chosen.ClockInPort : string.Empty, chosen.ClockRunsOn);
        UseMidiOut();
    }

    // what went wrong in the Launchkey goes to errors.log, each once; the panel says it in words
    // and what its display does (no answer, back again) as a line each
    private static void LogFaultsOf(LaunchkeyHost launchkey)
    {
        Exception? logged = null;
        launchkey.StatusChanged += () =>
        {
            if (launchkey.Fault is not { } fault || ReferenceEquals(fault, logged)) return;
            logged = fault;
            Write(fault + Environment.NewLine);
        };
        launchkey.DisplayNoted += Write;

        static void Write(string line)
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "errors.log"), $"{DateTime.Now:s} Launchkey: {line}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the log cannot be written; the keys play on
            }
        }
    }

    // a profile lives while MIDI in is on: it switches its device to its own mode and back
    private void UseProfile(bool on)
    {
        if (on == (deviceProfile is not null) || (on && makeProfile is null)) return;
        if (on && liveTransport is { } transport)
        {
            deviceProfile = makeProfile!(LiveMidi.Ports, transport);
            if (deviceProfile is LaunchkeyHost launchkey) LogFaultsOf(launchkey);
            displays?.Attach(deviceProfile as LaunchkeyHost);
        }
        else
        {
            displays?.Attach(null);
            deviceProfile?.Dispose();
            deviceProfile = null;
        }

        IDeviceProfile[] devices = deviceProfile is { } device ? [device] : [];
        LiveMidi.Router.SetProfiles(devices);
        LiveMidi.Ports.SetProfiles(devices);
    }

    private void SaveMidiChoices()
    {
        UseMidiChoices();
        ResetLaunchkey();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>Switches MIDI in on or off and remembers it.</summary>
    /// <param name="on">On.</param>
    private void SetMidiIn(bool on)
    {
        settings.Midi.On = on;
        if (on) midiInLease ??= LiveMidi.Ports.Open();   // first: a device profile finds its port open
        SaveMidiChoices();
        if (!on)
        {
            midiInLease?.Dispose();   // last: the profile said goodbye; each port that closes lets go of its notes
            midiInLease = null;
        }

        RefreshLiveSounds();
        ShowMidiState();
        if (on && LiveMidi.Ports.InputNames.Count == 0) Say("No MIDI input. MIDI in stays on.");
    }

    /// <summary>
    /// The keys play the chosen block, or the own sound; the pads the drums of the song. Called when the chosen block, the song or the own sound changes. Another
    /// song lets go of every note.
    /// </summary>
    private void RefreshLiveSounds()
    {
        SongDocument? song = ActiveSong ?? lastSong;
        if (liveSong is not null && song?.Path != liveSong)
        {
            LiveMidi.Router.AllNotesOff();
            KnobLearn.Song?.Land();   // what was turned a moment ago is written into the song it was turned in
        }

        liveSong = song?.Path;
        if (soundSets is { IsOn: true } set) set.Seen(song?.Path, song?.ChosenBlock);   // another block, or another song, ends the set
        // what the keys are given now; a text that is not read yet comes with its own call
        (AmpleDocument? given, long mark) = (song is { IsSettled: true } ? song.Parsed : null, CurveTurns.Mark);
        void Given()
        {
            if (given is not null) CurveTurns.Seen(song!.Path, given, mark);
        }

        if (liveSounds is not { } sounds || windowClosed)
        {
            Given();
            return;
        }

        bool canPlay = settings.Midi.On || keyboardPanel is not null || LiveMidi.Wanted;   // no sound is loaded before somebody can play
        if (canPlay) LiveInstruments.Shared.UseTempo(SongTime.Here(song?.Parsed, song?.ChosenBlock)?.Tempo ?? 120);
        string? block = song?.ChosenBlock;
        // the song is half typed and the block is not readable for a moment: the keys keep the sound they have
        if (block is not null && playedBlock == (song, block) && song?.Parsed?.Blocks.All(b => b.Name != block) == true) return;
        playedBlock = (song, block);
        if (PadsNow() != padsKit)
        {
            FollowKitNames(song);
            padsKit = PadsNow();
            UseMidiChoices();   // each kit has its own pads
            PadsPanel?.Build();
        }
        else if (KeysOfPads().Stamp != padsVoices)
        {
            // the same kit with another voice or another map: the pads get their names again, and what plays is left alone
            LookAtPads();
            PadsPanel?.Build();
        }

        padsVoices = KeysOfPads().Stamp;
        double tempo = SongTime.Here(song?.Parsed, song?.ChosenBlock)?.Tempo ?? 120;
        SoundSet? fromSet = soundSets?.Set;
        string? setBlock = soundSets?.Block;
        RunInWindow(async () =>
        {
            await sounds.UseAsync(canPlay, song, block, DrumBlockOf(song?.Parsed, block), settings.Midi.OwnProgram, fromSet, setBlock, tempo);
            Given();
        });
    }

    private (SongDocument? Song, string? Block) playedBlock;   // what the keys were given last

    // a block got another name: its pads go along
    private void KitRenamed(string from, string to)
    {
        string? song = (ActiveSong ?? lastSong)?.Path;
        (string was, string now) = (KitPads.KeyOf(session?.ProjectRoot, song, from), KitPads.KeyOf(session?.ProjectRoot, song, to));
        if (!settings.Midi.RenameKit(was, now)) return;
        if (kitNames.Count >= 64) kitNames.RemoveAt(0);
        kitNames.Add((from, to));
        SaveMidiChoices();
    }

    // the renaming was undone (or done again): the pads follow the name that is in the song
    private void FollowKitNames(SongDocument? song)
    {
        if (song?.Parsed is not { } doc) return;
        bool Has(string name) => doc.Blocks.Any(b => b.Name == name);
        for (int i = kitNames.Count - 1; i >= 0; i--)
        {
            (string from, string to) = kitNames[i];
            if (Has(to) || !Has(from)) continue;
            if (settings.Midi.RenameKit(KitPads.KeyOf(session?.ProjectRoot, song.Path, to), KitPads.KeyOf(session?.ProjectRoot, song.Path, from))) kitNames[i] = (to, from);
        }
    }

    // a task of the window whose failure is said, not lost
    private async void RunInWindow(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or NAudio.MmException
            or System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.InvalidComObjectException or Ample.Core.Abstractions.AmpleException)
        {
            Say("Live MIDI: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>The drums the pads play, by the rule of the sounds (<see cref="LiveSounds.Choose"/>): the chosen drums, else the first ones of the song.</summary>
    /// <param name="song">The song, or null.</param>
    /// <param name="chosen">The chosen block, or null.</param>
    /// <returns>The block, or null for the General MIDI kit.</returns>
    internal static string? DrumBlockOf(Ample.Language.AmpleDocument? song, string? chosen) => LiveSounds.Choose(LiveTarget.Drums, song, chosen, 0).Block?.Name;

    // the kit the pads play: its block, and the name its pad map is kept under
    private (Ample.Language.BlockNode? Block, string Key) KitOfPads()
    {
        SongDocument? song = ActiveSong ?? lastSong;
        string? name = DrumBlockOf(song?.Parsed, song?.ChosenBlock);
        return (name is null ? null : song?.Parsed?.Blocks.FirstOrDefault(b => b.Name == name), KitPads.KeyOf(session?.ProjectRoot, song?.Path, name));
    }

    // the voice of every key of a drum-voice block, by the rule of the live kit
    private Ample.Audio.Live.DrumKeys? KeysOfDrums(Ample.Language.AmpleDocument? song, Ample.Language.BlockNode block) =>
        Ample.Audio.Live.DrumKeys.OfBlock(block, session?.ProjectRoot, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(song?.Blocks ?? []));

    // the drum block the keys of the screen play now, with the voice of each key when it is a drum-voice; null for any other sound, also one of a sound set
    private KeysDrums? DrumsOfKeys()
    {
        if (soundSets is { IsOn: true }) return null;
        Ample.Language.AmpleDocument? song = (ActiveSong ?? lastSong)?.Parsed;
        string playing = LiveInstruments.Shared.SoundOf(LiveTarget.Melody);
        if (song?.Blocks.FirstOrDefault(b => b.Name == playing) is not { } block)
        {
            return drumsOfKeys is { } before && before.Drums.Block == playing ? before.Drums : null;   // the text is being written: the keys still play the block as it was
        }

        if (!KitPads.HasVoices(block)) return null;
        if (drumsOfKeys is not { } had || !ReferenceEquals(had.Of, song) || had.Drums.Block != block.Name) drumsOfKeys = had = (song, new KeysDrums(block.Name, KeysOfDrums(song, block)));
        return had.Drums;
    }

    private (Ample.Language.AmpleDocument Of, KeysDrums Drums)? drumsOfKeys;

    // what is sent: the clock and the clips of the song that plays (or that is shown)
    private void UseMidiOut()
    {
        if (midiOut is not { } engine) return;
        bool wanted = settings.Midi.Ports.Values.Any(p => p.ClockOut) || SentClips() is { Count: > 0 };
        if (wanted) midiOutLease ??= LiveMidi.Ports.Follow();
        SongDocument? song = FuseChainHost.Shared?.PlayingSong ?? playingSong ?? ActiveSong ?? lastSong;
        songClockTimer.IsEnabled = wanted || clockFollow is { Port.Length: > 0 };
        if (wanted)
        {
            // the pipelines are worked out off the window's thread; while the text changes the last answer counts
            Func<MadeNotes>? work = SentClips() is { Count: > 0 } ? song?.PipelinesNow() : null;
            RunInWindow(() => sentNotes.RunAsync(
                () => work is null ? Task.FromResult(MadeNotes.None) : Task.Run(work),
                made =>
                {
                    bool news = pipelines.Errors.Count != made.Errors.Count || pipelines.Errors.Any(e => made.Errors.GetValueOrDefault(e.Key) != e.Value);
                    pipelines = made;
                    engine.Use(MidiOutPlan.Lines(settings.Midi, SentClips(), song?.Parsed, LiveMidi.Ports.OutputOf, made.Notes));
                    if (news) DevicesPanel?.Build();   // the clip says its error, or no longer
                }));
            return;
        }

        sentNotes.Drop();
        engine.Use([]);
        midiOutLease?.Dispose();
        midiOutLease = null;
    }

    private Dictionary<string, MidiOutSetting>? SentClips() => session is { } open ? settings.Midi.Outputs.GetValueOrDefault(open.ProjectRoot) : null;

    // on the thread of the device: the clock is measured here, the rest is for the window
    private void HearTransport(TransportMessages messages, LiveMidiMessage message)
    {
        if (clockFollow?.Hear(message) == true)
        {
            if (message.Kind == LiveMidiKind.Clock) clockIn.Tick(message.Ticks);
            return;
        }

        bool leads = message.Port == settings.Midi.ClockInPort;
        if (message.Kind == LiveMidiKind.Clock)
        {
            if (leads) clockIn.Tick(message.Ticks);
        }
        else if (leads || (transportOf.TryGetValue(message.Port, out bool own) ? own : settings.Midi.TransportIn))
        {
            Dispatcher.BeginInvoke(() => messages.Apply(message.Kind, message.Value));
        }
    }

    private void ShowWheelOf(InputRouter router, LiveMidiMessage message)
    {
        if (keyboardPanel is not { } keyboard)
        {
            router.BendRange = 2;
            return;
        }

        router.BendRange = keyboard.WheelRange;
        double semitones = LiveBends.FromWheel(message.Value, keyboard.WheelRange);
        Dispatcher.BeginInvoke(() => keyboardPanel?.ShowMidiWheel(semitones));
    }

    // a button of a device that was learned for a command
    private void RunLearnedCommand(string command)
    {
        switch (command)
        {
            case "play":
                liveTransport?.Play();
                break;
            case "stop":
                liveTransport?.Stop();
                break;
            case "record":
                liveTransport?.ToggleRecord();
                break;
            case LearnTarget.PluginKeys:
                TogglePluginsOnKeys();
                break;
            case "metronome":
                ToggleMetronome();
                break;
            case "previousBlock":
                ActiveSong?.SelectNeighbour(-1);
                break;
            case "nextBlock":
                ActiveSong?.SelectNeighbour(1);
                break;
        }
    }

    private bool midiLearnWired;

    // K3: the MIDI-learn bindings of the project that opens, kept in the project; the ones of before are in the Studio's settings and are taken over once
    private void UseMidiLearn(string projectRoot)
    {
        if (!midiLearnWired)
        {
            midiLearnWired = true;
            KnobLearn.Said += line => Status.Text = line;
            KnobLearn.EnsureMidiOn = () =>
            {
                if (!settings.Midi.On) SetMidiIn(true);
            };
            KnobLearn.MidiIsOn = () => settings.Midi.On;
            KnobLearn.HasDevice = () => LiveMidi.Ports.InputNames.Any(n => !MidiPortNames.IsControlPort(n));
            KnobLearn.OpenDevices = () =>
            {
                ShowPanel("midi-devices");
                SyncPanels();
            };
            KnobLearn.Turned += (key, value) =>
            {
                if (ControlKeys.Read(key) is { Note: false, Channel: 16 } control) (deviceProfile as LaunchkeyHost)?.ShowMapped(control.Number - LaunchkeyProtocol.FirstKnob, value);
            };
            KnobLearn.RunCommand = RunLearnedCommand;
            KnobLearn.Song = new SongKnobs(() => ActiveSong ?? lastSong, () => soundSets);
            KnobLearn.DeviceOf = DeviceNameOf;
            KnobLearn.NameOf = MidiDevices.ControlNameOf;
            KnobLearn.OpenMapping = target =>
            {
                ShowPanel("midi-mappings");
                SyncPanels();
                (PanelView("midi-mappings") as MappingsPanel)?.Choose(target);
            };
            KnobLearn.UseGlobal(settings.Midi.GlobalMappings, text =>
            {
                settings.Midi.GlobalMappings = text;
                SaveMidiChoices();
            });
        }

        KnobLearn.UseProject(projectRoot, settings.Midi.Learn.GetValueOrDefault(projectRoot), !LookOnly && !PictureRun);
        takes.UseProject(projectRoot, !LookOnly && !PictureRun);   // the takes that were kept come back
        DevicesPanel?.Build();
        UseMidiOut();   // the clips this project sends
    }

    // the name of the device of a port as the list of devices has it; asked once per port, also on the thread of a driver
    private static string DeviceNameOf(string port)
    {
        MidiPorts ports = LiveMidi.Ports;
        return MidiDevices.Group(ports.Ports, ports.InputNames, ports.OutputNames).FirstOrDefault(d => d.Inputs.Any(p => p.Name == port))?.Name ?? MidiPortNames.DeviceOf(port);
    }

    // at the switch and whenever the ports change; it sends once
    private void ResetLaunchkey()
    {
        if (!settings.Midi.On || settings.Midi.LaunchkeyIntegration) return;
        launchkeyReset ??= new LaunchkeyReset(LiveMidi.Ports);
        launchkeyReset.Look();
    }

    private void ShowMidiState()
    {
        ResetLaunchkey();
        KnobLearn.UseDevices(MidiDevices.Group(LiveMidi.Ports.Ports, LiveMidi.Ports.InputNames, LiveMidi.Ports.OutputNames).Select(d => d.Name));
        bool on = settings.Midi.On;
        MidiInButton.IsChecked = on;
        if (on)
        {
            MidiNotice.Clear();
            // a device that was used stays in the list when it is unplugged
            if (settings.Midi.Remember(LiveMidi.Ports.InputNames.Where(LiveMidi.Ports.IsOpen)) && !PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        }

        DevicesPanel?.Build();
        if (on) Status.Text = MidiStateText(LiveMidi.Ports.Ports, LiveMidi.Ports.InputNames, settings.Midi.Channel);
    }

    /// <summary>The line of the status bar: the keyboards that are open, and each port that could not be opened with the reason.</summary>
    /// <param name="ports">The ports.</param>
    /// <param name="inputs">The names of the inputs.</param>
    /// <param name="channel">The channel that is listened to.</param>
    /// <returns>The line.</returns>
    internal static string MidiStateText(IReadOnlyList<MidiPortInfo> ports, IReadOnlyList<string> inputs, int channel)
    {
        List<MidiPortInfo> used = [.. ports.Where(p => p.Role != MidiPortRole.Off && inputs.Contains(p.Name))];
        string open = string.Join(", ", used.Where(p => p.Error is null && p.Role == MidiPortRole.Keyboard).Select(p => p.Name));
        string line = open.Length > 0 ? "MIDI in: " + open + ChannelText(channel) + "." : "MIDI in is on; no keyboard is open.";
        return line + string.Concat(used.Where(p => p.Error is not null).Select(p => $" {p.Name}: {p.Error}"));
    }

    private static string ChannelText(int channel) => channel == 0 ? " (all channels)" : " (channel " + channel.ToString(CultureInfo.InvariantCulture) + ")";

    private void AllNotesOffClick(object sender, RoutedEventArgs e)
    {
        LiveMidi.Router.AllSoundOff();
        Status.Text = "All notes off.";
    }

    private void AudioLatencyClick(object sender, RoutedEventArgs e)
    {
        if (audioSetup is { } open)
        {
            open.Activate();
            return;
        }

        void Use()
        {
            ApplyAudioDevice();
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        }

        audioSetup = new AudioSetupWindow(new AudioSetupHost(settings, Use, StudioAudioOutput.Shared, LiveInstruments.Shared)) { Owner = this };
        audioSetup.Closed += (_, _) => audioSetup = null;
        audioSetup.Show();
    }

    private string ClockInText()
    {
        if (clockFollow is { Port.Length: > 0 } follows) return follows.Text;
        if (settings.Midi.ClockInPort.Length == 0) return string.Create(CultureInfo.InvariantCulture, $"{liveTransport?.Tempo ?? 120:0.0} BPM");
        if (!clockIn.Runs(Stopwatch.GetTimestamp()) || clockIn.Bpm is not { } bpm) return "No clock";
        return string.Create(CultureInfo.InvariantCulture, $"{bpm:0.0} BPM, song {liveTransport?.Tempo ?? 120:0.0} BPM");
    }

    // at the start: MIDI in back on when it was on
    private void RestoreMidiIn()
    {
        if (settings.Midi.On && !PictureRun)
        {
            MidiInButton.IsChecked = true;
            SetMidiIn(true);
        }
    }
}
