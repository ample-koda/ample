using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The transport of the window beyond play and stop (issues 13, 14, 46, 47, 71, 72): the mode at the start, pattern or song, the start place, the
/// tempo box, the metronome, and a clock that stands still
/// is no "Playing". The commands of plan/nectar/CONTRACTS.md are here: TogglePatternSong, ArmRecord, ToggleMetronome, ToggleCountIn.
/// </summary>
public partial class MainWindow
{
    private readonly StallWatch stall = new();
    private bool playsPattern;
    private MetronomeVoice? metronome;
    private (ProjectInfo? Project, int Bars, int Rate, BeatMap Map)? beats;
    private readonly Dictionary<SongDocument, int> startBars = [];

    // called once by the constructor, when the bar is there
    private void WireTransport()
    {
        ShowStartMode();
        PatSong.Chosen += pattern => SetPlaysPattern(pattern);
        PatSong.LookRequested += rack => ActiveSong?.ShowLane(rack ? LanePart.Rack : LanePart.Playlist);
        PatSong.ModeChosen += ChoosePlayMode;
        PatSong.PatternsRequested += at => ActiveSong?.OpenPatternList(at);
        PatSong.PatternStepped += by => ActiveSong?.StepPattern(by);
        Tempo.TempoCommitted += tempo =>
        {
            if (RefusedInLook("Tempo")) ShowTempoOf(ActiveSong);
            else if (ActiveSong is { } song && !song.SetSongTempo(TempoTyping.Text(tempo))) ShowTempoOf(song);   // refused: the old number comes back
        };
        Tempo.Refused += text => Say(text);
        Tempo.AskedFor += what =>
        {
            if (what == "lane") ActiveSong?.AskTempoRow();
            if (what == "lane") ShowView(2);   // the tempo lane stands above the ruler of the arrangement
            else ShowSongProperties();
        };
        // the first question of the Studio comes after this, and a project can prefer another way to work: the mode follows at once, until somebody chose or played (issues 13, 47)
        StudioBehaviour.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            ShowStartMode();
            ShowTransportModes();
        });
        CurveTurns.Said += text => Say(text);
        CurveTurns.Changed += () => ActiveSong?.ShowMixerAgain();   // a turn on a curve is held, or let go: the strips show it
        KnobTape.Changed += () =>
        {
            if (KnobTape.IsOpen || windowClosed) return;
            ShowProperties();   // a take ended: a knob shows what the song has
            foreach (SongDocument song in OpenDocuments().OfType<SongDocument>()) song.ShowMixerAgain();
        };
        EffectPicker.Favourites = settings.FavouriteEffects;
        EffectPicker.FavouritesChanged += () =>
        {
            settings.FavouriteEffects = EffectPicker.Favourites;
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        InstrumentPanel.Own = settings.SynthSounds ?? [];
        InstrumentPanel.OwnChanged += () =>
        {
            settings.SynthSounds = InstrumentPanel.Own;
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        };
        WireLive();
        ShowTransportModes();
        ShowMetronome();
    }

    // The one door to what plays and records live (LiveAdapter): the commands record, metronome and count-in go through it. The choices are those of the take (TakeSettings): one metronome
    // and one count-in. The record button and the typing keys are in MainWindow.TypingKeys.cs.
    private void WireLive()
    {
        Action click = SwitchMetronome;
        Func<bool> clicks = () => settings.Midi.Take.Metronome;
        Action count = SwitchCountIn;
        Func<bool> counts = () => settings.Midi.Take.CountInBars > 0;
        LiveAdapter.Metronome ??= click;
        LiveAdapter.MetronomeIsOn ??= clicks;
        LiveAdapter.CountIn ??= count;
        LiveAdapter.CountInIsOn ??= counts;
        LiveAdapter.Changed += ShowLive;
        // these outlive the window: a closed one must not be asked
        Closed += (_, _) =>
        {
            LiveAdapter.Changed -= ShowLive;
            if (LiveAdapter.Metronome == click) LiveAdapter.Metronome = null;
            if (LiveAdapter.MetronomeIsOn == clicks) LiveAdapter.MetronomeIsOn = null;
            if (LiveAdapter.CountIn == count) LiveAdapter.CountIn = null;
            if (LiveAdapter.CountInIsOn == counts) LiveAdapter.CountInIsOn = null;
        };
    }

    // a part of the adapter has another state: the button of the metronome and the tick of the typing keys in the menu show it
    private void ShowLive()
    {
        MetronomeButton.IsChecked = PlayMetronomeItem.IsChecked = LiveAdapter.HasMetronome;
        TypingKeysItem.IsChecked = TypingKeysOn;
        ShowCountIn();
    }

    // ---- the modes ----

    private bool modeSettled;   // somebody chose a mode, or played: from then on only a choice changes it

    /// <summary>Puts the mode of the start on (<see cref="PlayModeChoice.AtStart"/>), as long as nobody chose one or played since the Studio opened.</summary>
    private void ShowStartMode()
    {
        if (PictureRun || modeSettled) return;
        PlayMode mode = PlayModeChoice.AtStart(settings.Playback.StartMode, settings.Playback.LastMode, StudioBehaviour.Of("transport.start"));
        if (mode != playModeNow) SetPlayMode(mode);
    }

    /// <summary>A mode the person chose: it is kept for the next start. A demo and a picture call <see cref="SetPlayMode"/> and keep nothing.</summary>
    private void ChoosePlayMode(PlayMode mode)
    {
        modeSettled = true;
        SetPlayMode(PlayModes.Choose(playModeNow, mode));
        settings.Playback.LastMode = PlayModeChoice.Of(playModeNow);
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>Shows Build, Fuse and Pulse, or PAT and SONG, as the person works.</summary>
    private void ShowTransportModes()
    {
        bool patterns = StudioBehaviour.Of("transport.modes") == "pattern-song";
        patterns |= StudioMaterials.On;   // AMPLE Metal has both: Pattern and Song in the plate, the three modes in one key beside it
        ModeWell.Visibility = patterns ? Visibility.Collapsed : Visibility.Visible;
        PatSong.Visibility = patterns ? Visibility.Visible : Visibility.Collapsed;
        if (!patterns) playsPattern = false;   // without the switch nobody would see why only a pattern plays
        ShowPatternSwitch();
    }

    private void ShowPatternSwitch()
    {
        PatSong.Show(playsPattern, WhyNoPattern(), playModeNow);
        (string Name, string Block)? open = StudioMaterials.On && ActiveSong?.Parsed is not null ? ActiveSong.PatternNow() : null;
        PatSong.ShowPattern(open?.Name, open?.Block);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SongDocument, string> lastPatterns = [];   // per song, the block with a pattern that was chosen last

    /// <summary>The block whose pattern PAT plays, or null when the song has none (<see cref="PatternChoice"/>).</summary>
    private string? PatternBlock(SongDocument? song)
    {
        if (song?.Parsed is not { } model) return null;
        string? chosen = song.SelectedNode?.Name, block = PatternChoice.Block(model.Blocks, chosen, lastPatterns.TryGetValue(song, out string? last) ? last : null);
        if (block is not null && block == chosen) lastPatterns.AddOrUpdate(song, block);
        return block;
    }

    private string? WhyNoPattern() => ActiveSong is not { } song ? "Open a song first" : PatternBlock(song) is null ? "There is no pattern in this song: add drums or a sequencer" : null;

    private void SetPlaysPattern(bool pattern)
    {
        if (pattern && WhyNoPattern() is { } why)
        {
            Say(why + ".");
            ShowPatternSwitch();
            return;
        }

        if (playsPattern == pattern)
        {
            ShowPatternSwitch();
            return;
        }

        bool sounds = (TransportLoaded && !transportPaused) || PatternLoops;
        if (PatternLoops) EndStepLoop();
        playsPattern = pattern;
        ShowPatternSwitch();
        if (!sounds) return;
        StopAudio(keepPosition: true);   // what plays follows the switch
        // fire-and-forget-ok: a build says in the Build Log and the status line why it failed
        _ = BuildAndPlayAsync();
    }

    /// <summary>Switches between the pattern and the whole song (command <c>pattern-song</c>).</summary>
    public void TogglePatternSong()
    {
        SetPlaysPattern(!playsPattern);
        Say(playsPattern ? "Play mode: pattern." : "Play mode: song.");
    }

    // true when PAT is on: the pattern of the chosen block plays in a loop, on its own
    private bool PlayPattern()
    {
        if (!playsPattern || ActiveSong is not { } song || PatternBlock(song) is not { } block) return false;
        // fire-and-forget-ok: PlayBlockAsync says why a block could not be made or played
        _ = LoopPatternAsync(song, block);
        return true;
    }

    // ---- where the song starts ----

    private int StartBarOf(SongDocument? song) => song is not null && startBars.TryGetValue(song, out int bar) ? StartPlace.In(bar, StartPlace.BarsOf(song.Parsed)) : 1;

    /// <summary>The place in seconds where Play starts a song.</summary>
    private double StartSecondsOf(SongDocument? song) => StartBarOf(song) is > 1 and var bar ? SongPlaces.SecondsAt(song!.Parsed?.Project, bar) : 0;

    // a click on a ruler while the song stands still: the next Play starts there. The song is not changed
    private void SetStartBar(SongDocument song, double bar)
    {
        int at = StartPlace.In(bar, StartPlace.BarsOf(song.Parsed));
        if (at == 1) startBars.Remove(song);
        else startBars[song] = at;
        ShowStartPlace(song);
        Status.Text = $"Space starts at bar {at}.";
    }

    private void ShowStartPlace(SongDocument? song)
    {
        if (song is null) return;
        int bar = StartBarOf(song);
        song.SetStartBar(bar > 1 ? bar : null);
        if (TransportLoaded || !ReferenceEquals(song, ActiveSong)) return;
        double seconds = StartSecondsOf(song);
        Position.Value = Math.Min(Position.Maximum, seconds);
        Lcd.ShowPosition(seconds);
    }

    // Stop: back to the start bar; standing still already: to bar 1
    private void StoppedAt(SongDocument? song, bool played)
    {
        EndStepLoop();
        if (song is null) return;
        if (StartPlace.AfterStop(played, StartBarOf(song)) == 1) startBars.Remove(song);
        ShowStartPlace(song);
        CurveTurns.Release();
    }

    // ---- the tempo ----

    private void ShowTempoOf(SongDocument? song)
    {
        ProjectInfo? project = song?.Parsed?.Project;
        // read-only goes first: an older checkpoint can be shown before its song is read
        string? why = LookOnly || song?.IsReadOnly == true ? "This version is read-only: its tempo cannot be changed."
            : project is null ? "Open a song with a composition line to change its tempo." : null;
        // song-clock-ok: the box shows and changes the tempo of the composition line, and says when the song has more
        Tempo.Show(project?.Tempo ?? 120, project?.Timeline?.Entries.Any(e => !e.IsMeter) == true, why);
        ShowSongFacts(song);
        FollowStrum(song);
    }

    // a block was opened that has no window: its values are in Properties, and the keyboard goes there
    private void ShowPropertiesOfChosen()
    {
        if (Panel("properties")?.IsVisible != true) TogglePanel("properties", true);

        ShowProperties();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
            new Action(() => Properties.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First))));
    }

    // no block chosen: Properties shows the tempo and the meter of the song
    private void ShowSongProperties()
    {
        ActiveSong?.SelectBlock(null);
        ShowPropertiesOfChosen();
    }

    // ---- the metronome ----

    /// <summary>
    /// Switches the metronome (command <c>metronome</c>), through <see cref="LiveAdapter"/>: one choice for a take and for a song that plays. It is heard only: never in the song, a
    /// build, an export or a take.
    /// </summary>
    public void ToggleMetronome() => LiveAdapter.ToggleMetronome();

    // the take switches it, so a take that runs clicks at once
    private void SwitchMetronome()
    {
        takes.ToggleMetronome();
        ShowMetronome();
        SaveMidiChoices();   // it is one of them: a mapped button and a device read them again
        Say(settings.Midi.Take.Metronome ? "Metronome on." : "Metronome off.");
    }

    private int countInBars = 1;   // how many bars the count-in had when it was switched off

    /// <summary>Switches the count-in before a recording (command <c>count-in</c>).</summary>
    public void ToggleCountIn() => LiveAdapter.ToggleCountIn();

    private void SwitchCountIn()
    {
        TakeSettings take = settings.Midi.Take;
        if (take.CountInBars > 0) countInBars = take.CountInBars;
        take.CountInBars = take.CountInBars > 0 ? 0 : countInBars;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        Say(take.CountInBars switch { 0 => "Count-in off.", 1 => "Count-in on: one bar before a recording.", int bars => $"Count-in on: {bars} bars before a recording." });
    }

    /// <summary>Starts or ends a recording (command <c>record</c>), through <see cref="LiveAdapter"/>, in every mode of playing.</summary>
    public void ArmRecord() => LiveAdapter.ToggleRecord();

    private void MetronomeClick(object sender, RoutedEventArgs e) => ToggleMetronome();

    private void MetronomeMenuOpening(object sender, ContextMenuEventArgs e)
    {
        ContextMenu menu = MetronomeButton.ContextMenu!;
        menu.Items.Clear();
        MenuItem Item(string header, bool on, Action run, string keys = "")
        {
            MenuItem item = new() { Header = header, IsCheckable = true, IsChecked = on, InputGestureText = keys };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
            return item;
        }

        Item("Metronome", LiveAdapter.HasMetronome, ToggleMetronome, KeyMap.KeysOf(settings.Shortcuts.Keys, "metronome"));
        Item("Count in before recording", LiveAdapter.HasCountIn, ToggleCountIn, KeyMap.KeysOf(settings.Shortcuts.Keys, "count-in"));
        MenuItem level = new() { Header = $"Click level {settings.Playback.ClickDb:0} dB" };
        foreach (double db in new[] { -24.0, -18, -12, -6 })
        {
            MenuItem choice = new() { Header = $"{db:0} dB", IsCheckable = true, IsChecked = settings.Playback.ClickDb == db };
            choice.Click += (_, _) => SetClickLevel(db);
            level.Items.Add(choice);
        }

        menu.Items.Add(level);
    }

    private void ClickLevelClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        SetClickLevel(ClickLevelOf(tag));
        SyncPlayMenu();
    }

    private static double ClickLevelOf(string tag) => double.Parse(tag["click:".Length..], System.Globalization.CultureInfo.InvariantCulture);

    private void SetClickLevel(double db)
    {
        settings.Playback.ClickDb = db;
        ShowClickLevel();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    // the click of a song that plays and that of a take have one level
    private void ShowClickLevel()
    {
        ClickVoice.Decibels = settings.Playback.ClickDb;
        if (metronome is { } voice) voice.Decibels = settings.Playback.ClickDb;
    }

    private void ShowMetronome()
    {
        ShowClickLevel();
        ShowLive();
        FollowWithMetronome();
    }

    // 24 times a second while something plays: where the song is, for the clicks. A take has the clicks of its own (ClickVoice), so this voice rests then.
    // The click is a voice beside the song on the output, so no build and no take has it
    private void FollowWithMetronome()
    {
        SongDocument? song = null;
        double seconds = 0;
        (double From, double To)? loop = null;
        long mix = 0;
        StudioAudioOutput output = StudioAudioOutput.Shared;
        if (settings.Midi.Take.Metronome && !takes.IsOn && (solo is null || PatternLoops))
        {
            // the place and the clock belong together: read again when a buffer came in between
            for (int i = 0; i < 4; i++)
            {
                mix = output.FramesPlayed;
                if (PatternLoops)
                {
                    song = soloAudio.Playing ? stepLoop!.Value.Doc : null;
                    seconds = soloAudio.Position.TotalSeconds;   // the pattern counts from its own bar 1
                    loop = soloAudio.Loop is { } round ? (round.From.TotalSeconds, round.To.TotalSeconds) : null;
                }
                else if (audio.Playing)
                {
                    song = playingSong;
                    seconds = audio.Position.TotalSeconds;
                    loop = audio.Loop is { } l ? (l.From.TotalSeconds, l.To.TotalSeconds) : null;
                }
                else if (FuseChainHost.Shared is { Playing: true } fuse && !transportPaused && waiting == Wait.None)
                {
                    song = fuse.PlayingSong;
                    seconds = fuse.PositionSeconds;
                }

                if (mix == output.FramesPlayed) break;
            }
        }

        if (song is null)
        {
            metronome?.Rest();
            if (metronome is { } idle && (!settings.Midi.Take.Metronome || takes.IsOn || !(TransportLoaded || PatternLoops)))
            {
                output.Remove(idle);   // an output with only a silent click would stay open
                metronome = null;
            }

            return;
        }

        (int rate, int channels) = output.ProbeFormat();
        if (metronome is null || metronome.Rate != rate)
        {
            if (metronome is not null) output.Remove(metronome);
            metronome = new MetronomeVoice(rate, channels) { Decibels = settings.Playback.ClickDb };
            if (!output.Add(metronome))
            {
                metronome = null;
                return;
            }
        }

        ProjectInfo? project = song.Parsed?.Project;
        int bars = Math.Max(StartPlace.BarsOf(song.Parsed), (int)Math.Ceiling(SongPlaces.BarsAt(project, seconds)) + 8);
        if (beats is not { } known || !Equals(known.Project, project) || known.Bars < bars || known.Rate != rate) beats = (project, bars + 32, rate, BeatMap.Of(project, bars + 32, rate));
        metronome.Follow(beats.Value.Map, (long)Math.Round(seconds * rate), mix, (long)Math.Round((loop?.From ?? 0) * rate), (long)Math.Round((loop?.To ?? 0) * rate));
    }

    // ---- a clock that stands still (issue 14) ----

    // the lines of the swaps go to the trace file (AMPLE_STUDIO_TRACE_SWAP) as they come; a clock that stands still while the song counts as playing ends the playback and says so
    private bool StoppedByItself(TimeSpan at)
    {
        IReadOnlyList<string> lines = audio.SwapLines();
        if (!stall.Stands(audio.Playing, at.TotalSeconds, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency)) return false;
        audio.NoteStall();
        SwapTrace.Say(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"stalled at {at.TotalSeconds:0.000} of {audio.Length.TotalSeconds:0.000} s, swapping {audio.Swapping}, "
            + $"swaps {audio.Swaps}, underruns {audio.Underruns}, last {(lines.Count > 0 ? lines[^1] : "none")}"));
        bool swapping = audio.Swapping;
        StopWithWord(swapping ? "The change could not come in" : "The sound stopped");
        return true;
    }

    // one check for Build, Fuse and Pulse: the device asks for nothing, so no clock of theirs would go on
    private bool StoppedByDeadDevice()
    {
        bool played = audio.Playing || FuseChainHost.Shared is { Playing: true };
        if (!StudioAudioOutput.Shared.LetGoOfDeadDevice(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency) || !played) return false;
        StopWithWord("The sound stopped");
        return true;
    }

    // playback that ended without the person: stopped for real, so that the button and the place do not say that it plays
    private void StopWithWord(string what)
    {
        string why = StudioAudioOutput.Shared.SongFault is { } fault ? " (" + fault.Message + ")" : string.Empty;
        StopAudio();
        CurveTurns.Release();
        string again = KeyMap.Now("play-pause") is { } keys ? "; press " + keys + " to start again" : string.Empty;
        Say(what + again + why + ".", ToastKind.Info);
    }
}
