using Ample.Audio.Live;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The sounds of the live keys and pads (plan M25, LK1, LK3 and LK5), on the shared output of the Studio. There is one <see cref="ILiveInstrument"/> per target for the
/// whole run: a change of the block, the song or the own sound puts another sound behind it, and the notes of the sound before ring out. While one is in use the
/// output asks for small buffers (LK4); <see cref="Stop"/> gives the output back.
/// </summary>
public sealed class LiveInstruments : ILiveInstruments, IDisposable
{
    private static readonly Lazy<LiveInstruments> SharedInstance = new(() => new LiveInstruments(StudioAudioOutput.Shared));

    private readonly object gate = new();   // the window's side only: no note waits for it, and nothing is read from disk under it
    private CancellationTokenSource looks = new();   // ends what the making of a sound asks of its project
    private readonly StudioAudioOutput output;
    private readonly Slot melody, drums;
    private readonly List<LiveVoice> leaving = [];
    private readonly List<LiveVoice> gone = [];   // out of everything, to be closed once the gate is free: closing one can wait for its thread
    private readonly object closing = new();   // taken before the gate, never under it
    private SpecData? spec;
    private LivePressure keysPressure = LivePressure.Sound;
    private LivePressure padsPressure = LivePressure.Volume;
    private double rollSeconds = 0.125;
    internal const string NoDevice = "The sound device could not be opened";
    private static readonly TimeSpan FollowEvery = TimeSpan.FromMilliseconds(100);
    private Timer? follow;
    private static readonly TimeSpan SweepEvery = TimeSpan.FromSeconds(1);
    private Timer? sweep;
    private int wanted;   // the changes of the choice for plugins
    private bool switching;
    private int following;
    private static readonly TimeSpan KnobEvery = TimeSpan.FromMilliseconds(40);
    private readonly object turning = new();   // of the two below: the window's thread does not wait for the gate at every step of a knob
    private bool knobsTurned;
    private bool knobsBusy;
    private string liveEffects = LiveEffectChoices.Fast;
    private string? sequencerChannel;
    private bool disposed;

    private const long DeviceTryEveryMs = 1000;
    private long triedDevice = -DeviceTryEveryMs;   // when a key tried the device last

    /// <summary>The clock of that second, in milliseconds (a test).</summary>
    internal Func<long> Ticks { get; set; } = () => Environment.TickCount64;

    /// <summary>Initializes a new instance of the <see cref="LiveInstruments"/> class.</summary>
    /// <param name="output">The output.</param>
    /// <param name="spec">The templates while no song is open, or null for those of the Studio.</param>
    public LiveInstruments(StudioAudioOutput output, SpecData? spec = null)
    {
        this.output = output ?? throw new ArgumentNullException(nameof(output));
        this.spec = spec;
        melody = new Slot { Silenced = () => Fresh(LiveTarget.Melody), Unheard = TryDeviceAgain };
        drums = new Slot { Silenced = () => Fresh(LiveTarget.Drums), Unheard = TryDeviceAgain };
        LiveBends.Moved += Bent;
        output.LiveLost += Again;
        Ample.Plugins.Standard.PluginFollow.Said += PluginSaid;
        Ample.Plugins.Standard.PluginSharedKeys.Joined += Joined;
        PluginKeysChoice.Changed += Switch;
    }

    /// <summary>Raised (on any thread) when a target got another sound: a label reads <see cref="SoundOf"/>.</summary>
    public event Action<LiveTarget>? Changed;

    /// <summary>
    /// Raised for every stroke of a pressure roll after the first: the target, the channel, the pitch, the velocity and the moment. On the audio thread: a handler
    /// returns at once, takes no lock and allocates nothing.
    /// </summary>
    public event Action<LiveTarget, int, int, int, long>? Struck;

    /// <summary>Gets the live instruments of the Studio.</summary>
    public static LiveInstruments Shared => SharedInstance.Value;

    /// <summary>Gets or sets where the song plays or would play from, in seconds: values over time are read there. Null: the live playback of the Studio.</summary>
    public Func<double>? Playhead { get; set; }

    /// <summary>Gets the making of the effects of the last sound that was asked for; done when they are heard.</summary>
    public Task Effects { get; private set; } = Task.CompletedTask;

    /// <summary>Gets the delay the effects (and the resampler to the device) add to a target, in milliseconds.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The delay; 0 when it has no sound.</returns>
    public double DelayOf(LiveTarget target) => SlotOf(target).Voice?.DelayMs ?? 0;

    /// <summary>
    /// Gets what of the effects after the instrument is heard: the list with the reasons, and the words for a label and a tooltip. The one place a window asks. It
    /// changes a moment after the sound does: <see cref="EffectsChanged"/> tells when.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <returns>The report.</returns>
    public LiveEffectsReport EffectsOf(LiveTarget target)
    {
        Slot slot = SlotOf(target);
        LiveLeftOutList left = slot.LeftOut;
        double delay = DelayOf(target);
        if (slot.Voice?.InSong == true)
        {
            return new LiveEffectsReport(slot.Name, liveEffects, [], 0, delay + left.SavesMs + (slot.Rings * FuseBranch.ShortMs), InSong: true);
        }

        return new LiveEffectsReport(slot.Voice is null ? string.Empty : slot.Name, liveEffects, left.Blocks, left.SavesMs, delay, Failed: left.Failed, Kept: left.Kept)
        {
            Older = left.Older,
            Before = left.Before,
        };
    }

    /// <summary>Gets how far the sound is that was chosen last for a target (any thread). A sound that was chosen before it has no part in the answer.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The stage.</returns>
    public LiveStage StageOf(LiveTarget target) => SlotOf(target).Stage;

    /// <summary>Gets or sets how long the song must stand still before a way that builds takes is made: a knob that writes asks one way for each value.</summary>
    internal TimeSpan BeforeMeasuring { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets or sets after how long the log says what the effects wait for.</summary>
    internal TimeSpan SlowWay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets what the making of the effects waits for (a test).</summary>
    internal Func<Task>? BeforeEffects { get; set; }

    /// <summary>Raised (on any thread) when the effects after a live sound were made: <see cref="EffectsOf"/> has their list.</summary>
    public event Action? EffectsChanged;

    /// <summary>Chooses the channel of a sequencer the keys play when a sequencer is chosen.</summary>
    /// <param name="channel">The name of the channel, or null for the first one.</param>
    public void UseSequencerChannel(string? channel)
    {
        if (sequencerChannel == channel) return;
        sequencerChannel = channel;
        if (melody.Request is not null) Effects = Aside(() => Task.Run(Again));
    }

    /// <summary>Raised (on any thread) when a key sounds in the song that plays the same plugin: the moment for <see cref="PluginKeysChoice.Notice"/>.</summary>
    public event Action? JoinedSong;

    /// <summary>Gets a value indicating whether a target plays a plugin of the song, so that <see cref="PluginKeysChoice"/> is about it.</summary>
    /// <param name="target">The target.</param>
    /// <returns>True when it does.</returns>
    public bool PlaysPlugin(LiveTarget target) => SlotOf(target) is { Voice: not null, IsPlugin: true };

    /// <summary>Gets the last look at the level of a SoundFont block after its notes changed (a test waits for it).</summary>
    internal Task Levels { get; private set; } = Task.CompletedTask;

    /// <summary>Gets the volume the sounds play at.</summary>
    internal StudioLevel Volume { get; init; } = StudioLevel.Keys;

    /// <summary>Gets or sets how long a change of the choice waits for another one, so quick changes make one new sound.</summary>
    internal TimeSpan SwitchAfter { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Gets what a target plays now: the name of the block or of the own sound, or an empty text.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The name.</returns>
    public string SoundOf(LiveTarget target) => SlotOf(target).Name;

    /// <summary>Gets why the chosen block does not play itself, or an empty text.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The reason.</returns>
    public string InsteadOf(LiveTarget target) => SlotOf(target).Instead;

    /// <summary>Gets the voice of the kit a pitch plays: that of the live kit, or the General MIDI name when another kit is loaded.</summary>
    /// <param name="kit">The drum block.</param>
    /// <param name="pitch">The pitch.</param>
    /// <returns>The name, or null when it is silent.</returns>
    public string? VoiceOf(Ample.Language.BlockNode kit, int pitch)
    {
        ArgumentNullException.ThrowIfNull(kit);
        // a sound file of a pad, whatever kit is loaded; without a file the pad was silent
        if (kit.Type == "drums" && pitch >= Ample.Language.PadSoundEdits.First)
        {
            return Ample.Language.PadSoundEdits.Of(kit).Any(s => s.Pitch == pitch) ? Ample.Language.PadSoundEdits.VoiceOf(pitch) : null;
        }

        LiveTarget[] targets = [LiveTarget.Drums, LiveTarget.Melody];
        Slot? playing = targets.Select(SlotOf).FirstOrDefault(s => s.Name == kit.Name && s.Voice?.Kit is not null);
        return playing?.Voice?.Kit is { } live ? live.VoiceAt(pitch) : Ample.Language.DrumNoteMap.Gm(pitch);
    }

    /// <summary>Gets what is wrong with a sound that does play (the state of a plugin that could not be copied), or an empty text.</summary>
    /// <param name="target">The target.</param>
    /// <returns>One line.</returns>
    public string SaysOf(LiveTarget target) => SlotOf(target) is { Request: { Root.Length: > 0 } of, Name.Length: > 0 } slot
        ? Ample.Plugins.Standard.PluginFollow.MessageOf(of.Root, slot.Name)
        : string.Empty;

    /// <summary>Gets the notes that sound now.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The number.</returns>
    public int SoundingOf(LiveTarget target) => SlotOf(target).Voice?.Sounding ?? 0;

    /// <summary>Takes the settings of the Studio: the buffers and what pressure does. Call it at the start and after the settings changed.</summary>
    /// <param name="settings">The settings.</param>
    public void UseSettings(PlaybackSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        output.UseLiveBuffers(settings.LiveLatency, settings.LiveBufferMs);
        Ample.Plugins.Standard.PluginSharedKeys.ShortDelay = settings.PluginDelay == PluginDelayChoices.Short;
        string chosen = LiveEffectChoices.Known(settings.LiveEffects);
        if (chosen != liveEffects)
        {
            liveEffects = chosen;
            if (melody.Request is not null || drums.Request is not null) Effects = Aside(() => Task.Run(Again));
        }

        UsePressure(
            PlaybackSettings.PressureOf(settings.KeysPressure, LivePressure.Sound),
            PlaybackSettings.PressureOf(settings.PadsPressure, LivePressure.Volume));
    }

    /// <summary>Sets what pressure does (the settings of the Studio), for the sounds of now and later.</summary>
    /// <param name="keys">Of the keys.</param>
    /// <param name="pads">Of the pads.</param>
    public void UsePressure(LivePressure keys, LivePressure pads)
    {
        lock (gate)
        {
            (keysPressure, padsPressure) = (keys, pads);
            melody.Voice?.UsePressure(keys);
            drums.Voice?.UsePressure(pads);
        }
    }

    /// <summary>Sets the time between two strokes of a roll from the tempo: a sixteenth.</summary>
    /// <param name="tempo">The beats per minute.</param>
    public void UseTempo(double tempo)
    {
        if (!double.IsFinite(tempo) || tempo <= 0) return;
        lock (gate)
        {
            rollSeconds = 60 / Math.Clamp(tempo, 10, 1000) / 4;
            melody.Voice?.RollEvery(rollSeconds);
            drums.Voice?.RollEvery(rollSeconds);
        }
    }

    /// <inheritdoc/>
    public ILiveInstrument? For(LiveTarget target, SongDocument? song, string? block, int ownProgram) =>
        Asked(target, RequestOf(song, block, ownProgram));

    /// <summary>As <see cref="For"/>, with the samples read off the window's thread: the sound before plays until the new one is ready.</summary>
    /// <param name="target">Melody or drums.</param>
    /// <param name="song">The song that is shown, or null.</param>
    /// <param name="block">The chosen block, or null.</param>
    /// <param name="ownProgram">The own General MIDI program.</param>
    /// <returns>The sound, or null when no device could be opened or nothing can sound.</returns>
    public Task<ILiveInstrument?> ForAsync(LiveTarget target, SongDocument? song, string? block, int ownProgram)
    {
        // what the window owns is read here, on its thread
        Request request = RequestOf(song, block, ownProgram);
        long ticket = SlotOf(target).Ask(request);
        return Task.Run<ILiveInstrument?>(() => Give(target, request, ticket));
    }

    /// <summary>As <see cref="ForAsync"/>, for an instrument of a sound set: the song of the set as it was chosen, with its effects, at the tempo of the song that is open.</summary>
    /// <param name="target">Melody or drums.</param>
    /// <param name="set">The set.</param>
    /// <param name="block">The instrument of the set, or null for the drums of the set.</param>
    /// <param name="ownProgram">The own General MIDI program.</param>
    /// <param name="tempo">The tempo of the song that is open: effects in beats follow it, times in milliseconds stay.</param>
    /// <returns>The sound, or null when no device could be opened or nothing can sound.</returns>
    public Task<ILiveInstrument?> ForSetAsync(LiveTarget target, SoundSet set, string? block, int ownProgram, double tempo)
    {
        ArgumentNullException.ThrowIfNull(set);
        // a set of another project has no project of the Fuse chain: its instrument plays alone
        IFuseProject? project = set.OtherProject ? null : FuseChainHost.Shared?.OpenProject;
        Request request = new(set.Document, set.Document.Spec, set.Root, block, ownProgram, project, set.Path, set.Text)
        {
            Set = set,
            Tempo = tempo,
            ToMixer = true,   // plan decision B: the effects up to the first mixer, which is also what Keep writes
        };
        long ticket = SlotOf(target).Ask(request);
        return Task.Run<ILiveInstrument?>(() => Give(target, request, ticket));
    }

    /// <summary>Gets the sound of a target from a parsed song (<see cref="For"/> without the window; any thread).</summary>
    /// <param name="target">Melody or drums.</param>
    /// <param name="doc">The song, or null.</param>
    /// <param name="words">The templates of the song, or null.</param>
    /// <param name="projectRoot">The project, or an empty text.</param>
    /// <param name="block">The chosen block, or null.</param>
    /// <param name="ownProgram">The own General MIDI program.</param>
    /// <param name="project">The project, for the effects after the block; null: the instrument alone.</param>
    /// <param name="path">The song, for the project.</param>
    /// <param name="text">Its text, for the project.</param>
    /// <returns>The sound, or null.</returns>
    public ILiveInstrument? ForSong(
        LiveTarget target, AmpleDocument? doc, SpecData? words, string projectRoot, string? block, int ownProgram, IFuseProject? project = null, string path = "", string text = "") =>
        Asked(target, new Request(doc, words, projectRoot, block, ownProgram, project, path, text));

    private Slot? Asked(LiveTarget target, Request request) => Give(target, request, SlotOf(target).Ask(request));

    private static Request RequestOf(SongDocument? song, string? block, int ownProgram) => new(
        song?.Parsed, song?.Spec, song?.ProjectRoot ?? string.Empty, block, ownProgram,
        song is null ? null : FuseChainHost.Shared?.OpenProject, song?.Path ?? string.Empty, song?.Text ?? string.Empty);

    /// <summary>
    /// A knob was turned, or the song is followed again (<see cref="CurveTurns.Now"/>): the instrument of the keys and the effects after it take the values, before they are
    /// written. Off the thread that calls; while it is at it the newest values count.
    /// </summary>
    public void TurnKnobs()
    {
        lock (turning)
        {
            knobsTurned = true;
            if (knobsBusy) return;
            knobsBusy = true;
        }

        Curves = Aside(TurnKnobsAsync, () =>
        {
            lock (turning) knobsBusy = false;
        });
    }

    /// <summary>Gets the last work of <see cref="TurnKnobs"/> (a test waits for it).</summary>
    internal Task Curves { get; private set; } = Task.CompletedTask;

    private async Task TurnKnobsAsync()
    {
        while (true)
        {
            lock (turning)
            {
                if (!knobsTurned)
                {
                    knobsBusy = false;
                    return;
                }

                knobsTurned = false;
            }

            lock (gate)
            {
                if (disposed) continue;
                foreach (Slot slot in new[] { melody, drums }) if (IsTurned(slot.Request)) slot.Voice?.Guard.Turn(true);   // before a louder value is heard
                if (melody.Moving is not null || drums.Moving is not null)
                {
                    if (follow is null) follow = new Timer(_ => Follow(), null, TimeSpan.Zero, FollowEvery);
                    else follow.Change(TimeSpan.Zero, FollowEvery);
                }
            }

            foreach (LiveTarget target in new[] { LiveTarget.Melody, LiveTarget.Drums })
            {
                Slot slot = SlotOf(target);
                // the first sound of all is still being made: asked again now, whoever asked for it would get none
                while (slot.Voice is null && slot.Stage == LiveStage.Preparing) await Task.Delay(KnobEvery).ConfigureAwait(false);
                if (slot.Voice is null || slot.Request is not { Set: null } request || CurveTurns.Now.TextOf(request.Path, slot.Reads) == slot.Turned) continue;
                if (slot.AskAgain() is var (latest, ticket)) Give(target, latest, ticket);
            }

            while (!Follow()) await Task.Delay(5).ConfigureAwait(false);   // the effects have their values too
            await Task.Delay(KnobEvery).ConfigureAwait(false);   // longer than the glide to the value: the one that was too loud is gone
            lock (gate)
            {
                foreach (Slot slot in new[] { melody, drums }) if (!IsTurned(slot.Request) && slot.Taken.Length == 0) slot.Voice?.Guard.Turn(false);
            }
        }
    }

    // a normalize after the instrument has the gain of the song as it is written: nothing comes out louder than what it was measured on while a knob is not in it
    private static bool IsTurned(Request? request) => request is not null && KnobsOf(request).IsOf(request.Path);

    // a sound set plays its own song, on which no knob is held
    private static HeardKnobs KnobsOf(Request? request) => request is { Set: null } ? CurveTurns.Now : HeardKnobs.None;

    /// <summary>Lets go of every note of both sounds (any thread).</summary>
    public void AllNotesOff()
    {
        melody.AllNotesOff();
        drums.AllNotesOff();
    }

    /// <summary>Ends what is built of a project for the effects of the keys: it is going to be closed. The sound plays on as it is.</summary>
    /// <param name="project">The project, or null.</param>
    public void EndBuilds(IFuseProject? project)
    {
        if (project is null) return;
        lock (gate)
        {
            if (new[] { melody, drums }.Any(s => ReferenceEquals(s.Request?.Project, project))) EndLooks();
            foreach (Slot slot in new[] { melody, drums })
            {
                if (!ReferenceEquals(slot.Request?.Project, project)) continue;
                slot.Voice?.EndWay();
                slot.WayKey = string.Empty;   // opened again, it is asked again
            }
        }
    }

    // under the gate. Not disposed: a look that started on it may still read its token
    // fire-and-forget-ok: a look that ends says so itself; beside this thread, which holds the gate
    private void EndLooks() => _ = Interlocked.Exchange(ref looks, new CancellationTokenSource()).CancelAsync();

    /// <summary>Ends live playing: the sounds leave the output, which goes back to its normal buffers, or closes when nothing else plays.</summary>
    public void Stop()
    {
        lock (gate)
        {
            foreach (Slot slot in new[] { melody, drums })
            {
                slot.Forget();   // a sound that is still being read does not come in any more
                slot.Request = null;
                slot.LetAllGo();
                slot.Older = [];
                if (slot.Take() is { } voice) leaving.Add(voice);
            }

            EndLooks();
            foreach (LiveVoice voice in leaving)
            {
                output.Remove(voice);
                gone.Add(voice);
            }

            leaving.Clear();
            sweep?.Dispose();
            sweep = null;
            follow?.Dispose();
            follow = null;
            output.EndLive();
        }

        CloseGone();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        LiveBends.Moved -= Bent;
        output.LiveLost -= Again;
        Ample.Plugins.Standard.PluginFollow.Said -= PluginSaid;
        Ample.Plugins.Standard.PluginSharedKeys.Joined -= Joined;
        PluginKeysChoice.Changed -= Switch;
        Stop();
        lock (gate) disposed = true;
    }

    private void Joined(string root, string block)
    {
        if (PlaysPlugin(LiveTarget.Melody) && SoundOf(LiveTarget.Melody) == block) JoinedSong?.Invoke();
    }

    // the choice of the project changed: the last one counts, and one sound at a time is made for it
    private void Switch(string root)
    {
        lock (gate)
        {
            wanted++;
            if (switching || disposed) return;
            switching = true;
        }

        Effects = Aside(SwitchAsync);
    }

    private async Task SwitchAsync()
    {
        int seen = 0;
        while (true)
        {
            lock (gate)
            {
                if (seen == wanted)
                {
                    switching = false;
                    return;
                }
            }

            int before;
            do
            {
                before = Volatile.Read(ref wanted);
                await Task.Delay(SwitchAfter).ConfigureAwait(false);
            }
            while (before != Volatile.Read(ref wanted));
            seen = before;
            Again();
        }
    }

    private void PluginSaid(string root, string block, string line)
    {
        foreach (LiveTarget target in new[] { LiveTarget.Melody, LiveTarget.Drums })
        {
            if (SlotOf(target).Name == block) Changed?.Invoke(target);
        }
    }

    private Slot SlotOf(LiveTarget target) => target == LiveTarget.Drums ? drums : melody;

    // the wheel on the screen and the wheel of a device both set LiveBends: the live sounds follow it, also when the router bends them itself (the same value)
    private void Bent(int channel, double semitones)
    {
        melody.Bend(channel, semitones);
        drums.Bend(channel, semitones);
    }

    // silence at once: the sound of now stays silent, and a new one without its tail comes in its place; a plugin has one instance and rings out unheard
    private void Fresh(LiveTarget target)
    {
        Slot slot = SlotOf(target);
        lock (gate)
        {
            if (disposed || slot.Voice is null || slot.IsPlugin) return;
            slot.Outdate();
        }

        Effects = Aside(() =>
        {
            if (slot.AskAgain() is var (request, ticket)) Give(target, request, ticket);
            return Task.CompletedTask;
        });
    }

    // a key on a target whose device could not be opened: tried again, off this thread and not for every key. The key itself stays unheard: no note comes late
    private void TryDeviceAgain()
    {
        long now = Ticks(), last = Interlocked.Read(ref triedDevice);
        if (now - last < DeviceTryEveryMs || Interlocked.CompareExchange(ref triedDevice, now, last) != last) return;
        Effects = Aside(() =>
        {
            Again();
            return Task.CompletedTask;
        });
    }

    // the device went away or came back with another rate: the sounds are made again for the output of now
    private void Again()
    {
        foreach (LiveTarget target in new[] { LiveTarget.Melody, LiveTarget.Drums })
        {
            if (SlotOf(target).AskAgain() is var (request, ticket)) Give(target, request, ticket);
        }
    }

    private Slot? Give(LiveTarget target, Request request, long ticket)
    {
        if (target == LiveTarget.None) return null;
        Slot slot = SlotOf(target);
        try
        {
            return Give(slot, target, request, ticket);
        }
        catch
        {
            slot.Reach(ticket, LiveStage.Failed);
            throw;
        }
        finally
        {
            CloseGone();
        }
    }

    private Slot? Give(Slot slot, LiveTarget target, Request request, long ticket)
    {
        AmpleDocument? doc = request.Played();   // the parts of a component are blocks of their own here, as in a build
        AmpleDocument? played = doc;   // with what a knob holds on a curve of the instrument
        SpecData words;
        LiveSound sound, written;
        bool turned;
        string values;
        (AmpleDocument Song, string Target)? way;
        string key, wayKey, effects, sameWay;
        int deviceRate, channels, rate;
        long frame;
        CancellationToken looking;

        // asked before the gate: a pack can be on a disk that is slow or asleep, and Stop and the next choice wait for the gate
        // It is asked once for a request: a step of a knob asks the same one again, and changes nothing about what is on the disk
        string lacks = request.Lacks(() => Lack(LiveSounds.Choose(target, doc, request.Block, request.Own).Block, request.Root));

        // under the gate: the target has no sound, and the panel says why
        Slot? Silent(string why)
        {
            slot.Refuse(why);
            slot.Reach(ticket, LiveStage.Failed);
            // fire-and-forget-ok: Tell writes what fails to the Build Log
            _ = Task.Run(() => Tell(target));   // not under the gate
            return why == NoDevice ? slot : null;   // without a device the keys still come here: a key tries it again
        }

        // under the gate: what comes after the instrument is made beside it. The voice counts it at once, so the sound is not told ready before that is heard
        void StartWay(LiveVoice voice)
        {
            slot.Level = null;   // the guard of now is for this chain
            int number = voice.AskWay();
            CancellationToken stop = voice.WayStop;
            Ample.Audio.Streaming.NormalizeGuard guard = voice.Guard;   // of the values of now, not of those when it is made
            Effects = Aside(
                () => MakeWayAsync(slot, voice, number, request, doc, way, sound.Block?.Name, effects, rate, frame, sameWay, guard, stop), () => LoseWay(slot, voice, number), sound.Block?.Name);
        }

        // under the gate: a voice has the values of this request. Only then a knob that is back is back for a normalize too
        void Took(LiveVoice voice)
        {
            slot.Taken = values;
            if (!IsTurned(request)) voice.Guard.Turn(false);
        }

        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket)) return Playing(slot);
            looking = looks.Token;
            words = request.Words ?? spec ?? SpecRoot.Find().LoadSpecData();
            spec = words;
            if (output.BeginLive() is not { } format)
            {
                slot.Request = request;
                return Silent(NoDevice);
            }

            (deviceRate, channels) = format;
            rate = doc is null ? deviceRate : FusePlan.TimingOf(doc, 1).SongRate;   // the rate of the song: what is heard is what a build makes
            frame = PlaceOf(rate);
            sound = written = LiveSounds.Choose(target, doc, request.Block, request.Own);
            HeardKnobs knobs = KnobsOf(request);
            turned = knobs.IsOf(request.Path);
            // a kit can take its voices from the drum-voice blocks of the song
            slot.Reads = sound.Block is not { } plays ? [] : !LiveSounds.IsDrums(plays) ? [plays.Name] : [plays.Name, .. doc!.Blocks.Where(b => b.Type == "drum-voice").Select(b => b.Name)];
            slot.Turned = values = knobs.TextOf(request.Path, slot.Reads);
            if (slot.Turned.Length > 0)
            {
                played = doc!.WithBlocksOf([.. doc.Blocks.Select(b => slot.Reads.Contains(b.Name) ? knobs.Over(doc, request.Path, b, b, words) : b)]);
                sound = LiveSounds.Choose(target, played, request.Block, request.Own);
            }

            if (request.Set is not null && sound.Block is not null) sound = sound with { Set = request.Set };
            effects = liveEffects;
            way = effects == LiveEffectChoices.Off || doc is null || sound.Block is null || request.Project is null
                ? null
                : LiveSong.Of(doc, words, sound.Block.Name, frame, rate);
            if (request.ToMixer && way is { } whole) way = LiveSong.UpToFirstMixer(whole.Song, sound.Block!.Name);
            // the same block name in another song, or in a sound set, is another sound: the song of the set is in both keys
            string setPath = request.Set?.Path ?? string.Empty;
            key = LiveSounds.KeyOf(sound, null, played, request.Root, rate, ExtraOf(sound.Block, request.Root, sequencerChannel) + lacks + "|set:" + setPath);
            // what comes after the instrument without its values, as the song writes it: a value that moves is the same one wherever the song stands
            sameWay = way is null ? string.Empty : request.Path + "|" + request.ToMixer + "|"
                + LiveSounds.KeyOf(sound, null, doc, request.Root, rate, effects + "|set:" + setPath, own: false)
                + LiveSounds.WayText(sound.Block!.Name, way.Value.Song, doc!, words);
            // the effects stay when only the instrument changed, unless one of them is measured on its sound
            bool measured = way?.Song.Blocks.Any(b => Ample.Audio.Streaming.StreamingEffects.Measured(b.Type)) == true;
            // of the song as it is written: a knob that is not in it yet does not measure it again
            wayKey = LiveSounds.KeyOf(written, way?.Song, doc, request.Root, rate, effects + "|set:" + setPath, own: measured);
            // The chain that plays is measured on the song of before, and Follow gives it values of the request: it is held to that measurement first. Back at the song it was
            // measured on, with nothing made meanwhile, it is let go
            if (slot.Voice is { } sounds)
            {
                if (slot.WayKey != wayKey)
                {
                    slot.Level ??= sounds.HoldLevel();
                }
                else if (slot.Level is { } back)
                {
                    sounds.LetLevelGo(back);
                    slot.Level = null;
                }
            }

            slot.Request = request;
            if (slot.Voice is { } now && slot.Key == key && now.Channels == channels && now.DeviceRate == deviceRate && output.Has(now))
            {
                slot.Accept();
                if (sound.Block is { Type: "plugin-instrument" } plugin && played is not null)
                {
                    LiveMakers.Follow(plugin, new LiveSource(played, words, request.Root, rate, frame));
                }

                if (now.Font is { } font && sound is { Block: not null, Font.Raw: false } && !ReferenceEquals(slot.LevelOf, request.Doc))
                {
                    slot.LevelOf = request.Doc;
                    Levels = Aside(() =>
                    {
                        // other notes: the level of the block is another one, for the notes it had too
                        if (TakeOf(sound, played, words, request, rate, looking, out bool ended) is { } level && ReferenceEquals(slot.Request, request)) font.Follow(level.Level);
                        lock (gate) if (ended && ReferenceEquals(slot.LevelOf, request.Doc)) slot.LevelOf = null;   // not known yet: it is asked again
                        return Task.CompletedTask;
                    });
                }

                if (turned) now.Guard.Turn(true);
                Took(now);
                if (slot.WayKey != wayKey)
                {
                    slot.WayKey = wayKey;
                    StartWay(now);   // the same instrument, other effects: its notes go on
                }

                slot.Reach(ticket, slot.Home.Length > 0 ? LiveStage.Ready : LiveStage.Failed);   // no home: another sound plays in its place
                return slot;
            }
        }

        // the samples are read outside the gate: Stop and the next choice do not wait for them
        LiveSource from = new(played ?? new AmpleDocument(), words, request.Root, rate, frame, sequencerChannel);
        bool sends = way is { } w && w.Song.Blocks.Any(b => b.Froms.Any(f => f.Block == sound.Block!.Name && f.Output is "send" or "chorus"));
        // what a normalize after it promises, the lowest one: the instrument alone is held to it
        double? alone = way?.Song.Blocks.Where(b => b.Type == "normalize")
            .Select(b => Ample.Audio.Streaming.StreamingEffects.NormalizeTarget(FuseParameters.Of(b, words, songVersion: AmpleVersions.Of(doc!)))).Min();
        // the same block of the same song: a block with that name in another song is another sound
        string home = System.Text.Json.JsonSerializer.Serialize(
            new[] { request.Root, request.Path, sound.Block?.Type ?? string.Empty, sound.Block?.Name ?? string.Empty, sends ? "sends" : string.Empty });
        (double Level, bool Mono)? take = TakeOf(sound, played, words, request, rate, looking, out bool stopped);
        if (stopped)
        {
            // its project was closed: no sound is made with a level nobody measured, the one of before plays on
            slot.Reach(ticket, slot.Voice is null ? LiveStage.None : LiveStage.Ready);
            return Playing(slot);
        }

        // under the gate: the voice of the same block takes its new values, its notes and its effects go on
        bool Stays(Func<LiveVoice, bool> follow)
        {
            if (sound.Block is null || slot.Voice is not { } voice || slot.Home != home || voice.Channels != channels || voice.DeviceRate != deviceRate || voice.Hub.Rate != rate) return false;
            bool mono = voice.Hub.Mono;
            if (!output.Has(voice)) return false;
            if (turned) voice.Guard.Turn(true);   // before the new values are heard
            if (!follow(voice)) return false;

            slot.Put(voice, key, sound);
            Took(voice);
            slot.LevelOf = request.Doc;
            if (slot.WayKey != wayKey || mono != voice.Hub.Mono)
            {
                slot.WayKey = wayKey;
                StartWay(voice);
            }

            slot.Reach(ticket, LiveStage.Ready);
            return true;
        }

        bool stays;
        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket)) return Playing(slot);
            // only a voice that can follow is asked
            stays = slot.Voice?.Font is not null && Stays(v => v.Font is { } font && LiveSounds.Follow(font, sound, from, take));
            if (!stays) slot.Reach(ticket, LiveStage.Preparing);   // also the same block with other values: until it is made the keys have the one before
        }

        if (stays)
        {
            Changed?.Invoke(target);
            return slot;
        }

        (LiveEngine Engine, LiveSound Sound)? made = Made(target, sound, from, request, take, lacks);
        if (made is { } fresh && slot.IsLast(ticket) && slot.Home == home) _ = slot.Voice?.CanBecome(fresh.Engine);   // Stop and the next choice do not wait for it
        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket))
            {
                (made?.Engine as IDisposable)?.Dispose();
                return Playing(slot);
            }

            // here too: only a voice that can take it is asked
            stays = made is { } same && ReferenceEquals(same.Sound, sound) && slot.Voice?.CanBecome(same.Engine) == true && Stays(v => v.Become(same.Engine));
        }

        if (stays)
        {
            (made?.Engine as IDisposable)?.Dispose();   // its sounds have another owner now
            Changed?.Invoke(target);
            return slot;
        }

        // the words can read the disk too: before the gate
        string none = made is null && sound.Block is { } unmade ? LiveSounds.NotMade(unmade, request.Root, lacks: lacks) : "No live sound could be made";
        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket))
            {
                (made?.Engine as IDisposable)?.Dispose();
                return Playing(slot);
            }

            // a value the block cannot be made with: the keys keep the sound of that block, and the panel says why
            if (sound.Block is not null && made is null or { Sound.Block: null } && slot.Plays(sound.Block?.Name, request.Path) is { } still
                && still.Channels == channels && still.DeviceRate == deviceRate && output.Has(still))
            {
                (made?.Engine as IDisposable)?.Dispose();
                slot.Refuse(made?.Sound.Instead ?? none);
                slot.Reach(ticket, LiveStage.Failed);
                // fire-and-forget-ok: Tell writes what fails to the Build Log
                _ = Task.Run(() => Tell(target));   // not under the gate
                return slot;
            }

            // the same block with values its sound cannot take while it plays: the keys that are down stay on the sound they began on
            LiveVoice? before = slot.Plays(sound.Block?.Name, request.Path);
            bool holds = before is not null && !slot.IsPlugin && slot.Request?.Root == slot.Root && output.Has(before) && before.Channels == channels && before.DeviceRate == deviceRate;
            Leave(slot, holds);
            if (made is not { } ready) return Silent(none);

            LiveVoice voice = new(ready.Engine, deviceRate, channels, target == LiveTarget.Drums ? "live drums" : "live keys", sends, Volume);
            if (turned) voice.Guard.Turn(true);
            if (alone is { } most) voice.HoldAlone(most);
            voice.UsePressure(target == LiveTarget.Drums ? padsPressure : keysPressure);
            voice.RollEvery(rollSeconds);
            voice.TellStrokes((channel, pitch, velocity, ticks) => Struck?.Invoke(target, channel, pitch, velocity, ticks));
            for (int c = 1; c <= 16; c++)
            {
                double bend = LiveBends.Of(c);
                if (bend != 0) voice.Bend(c, bend);
            }

            if (!output.Add(voice))
            {
                voice.Dispose();
                return Silent(NoDevice);
            }

            voice.On = output.Current;

            slot.Put(voice, key, ready.Sound);
            Took(voice);
            slot.Home = ReferenceEquals(ready.Sound, sound) ? home : string.Empty;   // another sound in its place does not follow the block
            slot.IsPlugin = ready.Sound.Block?.Type == "plugin-instrument";
            slot.Rings = slot.IsPlugin && LiveSong.Of(doc!, words, ready.Sound.Name, frame, rate) is { } path ? LiveSong.RingsTo(path.Song, ready.Sound.Name, path.Target) : 0;
            slot.WayKey = wayKey;
            slot.LevelOf = request.Doc;
            (slot.Song, slot.Root) = (request.Path, request.Root);
            if (ready.Sound.Block is not null) StartWay(voice);   // after an own sound comes nothing
            slot.Reach(ticket, ReferenceEquals(ready.Sound, sound) ? LiveStage.Ready : LiveStage.Failed);   // another sound in its place
        }

        Changed?.Invoke(target);
        return slot;
    }

    // the effects of the song after the instrument, made beside it; the instrument is heard alone until they are there
    private async Task MakeWayAsync(
        Slot slot, LiveVoice voice, int number, Request request, AmpleDocument? doc, (AmpleDocument Song, string Target)? way, string? instrument, string effects, int rate, long frame,
        string sameWay, Ample.Audio.Streaming.NormalizeGuard guard, CancellationToken stop)
    {
        LiveControls controls = LiveControls.None;
        HashSet<string> begun = new(StringComparer.Ordinal);
        if (BeforeEffects is { } hold) await hold().ConfigureAwait(false);
        if (way is not { } found || doc is null || request.Project is not { } project)
        {
            LiveVoice.LiveUse alone = new();
            Put(new FuseChainVoice(new LiveTap(voice.Hub, null, () => alone.Ended, frame, alone), []), alone, null, LiveLeftOutList.None);
        }
        else
        {
            AmpleDocument still = found.Song;
            BlockNode? player = doc.Blocks.FirstOrDefault(b => b.Name == instrument);
            bool kept = false;   // the chain of before is heard until this one is measured
            string[] waits = [.. still.Blocks.Where(b => FuseChainHost.NeedsTheSong(b.Type)).Select(b => $"{b.Name} ({b.Type})")];
            try
            {
                FuseChainHost.BuildsOfKeys(stop);
                controls = await LiveControls.OfAsync(project, request.Path, request.Text, doc, found.Song).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                still = controls.At(Turned(found.Song, doc, project.Spec), frame);
                if (waits.Length == 0)
                {
                    await MakeAsync(measured: true).ConfigureAwait(false);
                    return;
                }

                // what is before a normalize is built first, up to the whole song: the keys have the other effects meanwhile. A voice that hears one keeps it while its
                // values change, or every value that is turned would be heard once without it. A new voice of the same instrument takes the gain of the one before.
                // The gain is of the sound it was measured on: with other numbers it is held to the loudest of that one, and another preset starts without it
                LiveMeasured? last = slot.Measures;
                bool same = last is not null && player is not null && last.Kit == LiveSounds.KitText(player, doc) && LiveMeasures.OnlyNumbers(last.Block, player);
                LiveMeasures? before = same && last!.Way == sameWay && last.Known.Any ? last.Known : null;
                if (same && voice.HearsMeasured)
                {
                    kept = true;
                    voice.KeepWay(number);
                    SayBefore();
                }
                else if (!await MakeAsync(measured: false, before).ConfigureAwait(false)) return;
                await Task.Delay(BeforeMeasuring, stop).ConfigureAwait(false);
                Task<bool> all = Task.Run(() => MakeAsync(measured: true), stop);
                if (await Task.WhenAny(all, Task.Delay(SlowWay, stop)).ConfigureAwait(false) != all && IsWanted())
                {
                    Say("info", $"The effects after {instrument} wait for {string.Join(", ", waits)}: the song before it is built first.", instrument);
                }

                await all.ConfigureAwait(false);
            }
            catch (Exception ex) when (FuseChainHost.IsEnd(ex, stop))
            {
                // another way was asked for, or the sound or its project is gone
            }
            catch
            {
                NotMeasured(waits);
                throw;   // to the log
            }

            async Task<bool> MakeAsync(bool measured, LiveMeasures? borrowed = null)
            {
                LiveMeasures learnt = new(guard);
                LiveVoice.LiveUse use = new();
                (IFuseInput, bool)? Source(string block, string? port) => block == instrument ? (new LiveTap(voice.Hub, port, () => use.Ended, frame, use), voice.Hub.Mono)
                    : block == LiveSong.Silence ? (new LiveSilence(rate), true) : null;
                (FuseChainVoice? tree, AmpleDocument song, IReadOnlyList<LiveLeftOut> blocks, double saves) = await FuseChainHost.LiveTreeAsync(
                    project, request.Path, request.Text, still, found.Target, Source, rate, effects == LiveEffectChoices.All, measured, stop, borrowed, learnt).ConfigureAwait(false);
                // a build that gives no sound is a measurement that failed, as one that throws: without it the normalize of before would drop out, also one that takes the level down
                if (measured && kept && blocks.FirstOrDefault(b => b.Why == LiveReasons.NotMeasured) is { } failed)
                {
                    throw new InvalidOperationException($"{failed.Shown} {LiveReasons.NotMeasured}");
                }

                bool hasIt = tree is not null && song.Blocks.Any(b => FuseChainHost.NeedsTheSong(b.Type) && blocks.All(l => l.Block != b.Name));   // one that stands in is left out
                LiveLeftOutList skipped = new(blocks, saves)
                {
                    Older = [.. song.Blocks.Where(b => hasIt && borrowed?.Has(b.Name) == true).Select(b => $"{b.Name} ({b.Type})")],
                };
                if (measured && hasIt && player is not null)
                {
                    lock (gate) if (IsWanted()) slot.Measures = new LiveMeasured(sameWay, LiveSounds.KitText(player, doc), player, learnt);
                }

                // nothing could be measured, and the chain before it is heard already: without the block, or with the measurement of before
                if (measured && !hasIt && voice.WasGiven(number))
                {
                    lock (gate)
                    {
                        if (IsWanted() && slot.LeftOut.Older.Count > 0) skipped = slot.LeftOut;
                        if (!Tells(skipped, null)) return false;
                        slot.WayKey = string.Empty;   // the next edit asks it again
                        return true;
                    }
                }

                tree ??= new FuseChainVoice(new LiveTap(voice.Hub, null, () => use.Ended, frame, use), []);
                // the first chain of a new voice has nothing before it that it could differ from
                return Put(tree, use, song, skipped, hasIt, waits: hasIt && (borrowed is null || voice.HeardWay));
            }
        }

        // the effects begin at what a knob has them at; the instrument has it already. Their names are kept: a knob can be let go before this chain is heard
        AmpleDocument Turned(AmpleDocument song, AmpleDocument whole, SpecData templates)
        {
            HeardKnobs curves = KnobsOf(request);
            lock (begun) begun.UnionWith(song.Blocks.Where(b => curves.TextOf(request.Path, b.Name).Length > 0).Select(b => b.Name));
            return !curves.Any ? song : song.WithBlocksOf([.. song.Blocks.Select(b => b.Name == instrument || whole.Blocks.FirstOrDefault(w => w.Name == b.Name) is not { } own
                ? b : curves.Over(whole, request.Path, own, b, templates))]);
        }

        bool IsWanted()
        {
            lock (gate) return !disposed && ReferenceEquals(slot.Voice, voice) && voice.IsLastWay(number);
        }

        // False: it is of a sound, or of effects, that were changed meanwhile
        bool Put(FuseChainVoice tree, LiveVoice.LiveUse use, AmpleDocument? song, LiveLeftOutList skipped, bool measured = false, bool waits = false)
        {
            Moving? moving = song is null || doc is null ? null : new Moving(doc, song, controls, rate, new Dictionary<string, string>(StringComparer.Ordinal));
            lock (begun) moving?.Knobs.UnionWith(begun);
            if (!waits)
            {
                return Tells(skipped, () =>
                {
                    slot.HeardWay = sameWay;
                    slot.Moving = moving;
                    voice.Through(tree, use, number, measured);
                });
            }

            lock (gate)
            {
                if (!IsWanted()) return false;
                voice.Through(tree, use, number, measured, waits: true);
            }

            // fire-and-forget-ok: the chain comes in when no note sounds. Until then the panel and the values that move are of the one that is heard
            _ = Aside(
                async () =>
                {
                    while (voice.Waits(use) && IsWanted()) await Task.Delay(FollowEvery).ConfigureAwait(false);
                    if (voice.Hears(use)) Tells(skipped, () => (slot.HeardWay, slot.Moving) = (sameWay, moving));
                },
                null,
                instrument);
            return true;
        }

        // what the panel says of the chain that is heard
        bool Tells(LiveLeftOutList skipped, Action? also)
        {
            lock (gate)
            {
                if (!IsWanted()) return false;
                slot.LeftOut = skipped;
                if (skipped.Blocks.Any(b => b.Why == LiveReasons.NotMeasured)) slot.WayKey = string.Empty;   // the next edit asks it again
                also?.Invoke();
                if (slot.Moving is { } heard && (heard.Any || heard.Knobs.Count > 0 || KnobsOf(request).Any)) follow ??= new Timer(_ => Follow(), null, FollowEvery, FollowEvery);
            }

            EffectsChanged?.Invoke();
            return true;
        }

        // the chain that is heard stays: the panel says it when that one has other effects than the song now
        void SayBefore()
        {
            LiveLeftOutList said;
            lock (gate)
            {
                bool other = slot.HeardWay != sameWay;
                if (slot.LeftOut.Before == other) return;
                said = slot.LeftOut with { Before = other };
            }

            Tells(said, null);
        }

        // the making of the second chain threw: the first one stays, and its list says so
        void NotMeasured(string[] measured)
        {
            lock (gate)
            {
                if (!IsWanted()) return;
                if (!voice.WasGiven(number))
                {
                    // a kit keeps its chain, so there was no first one: what is heard is measured on the sound before (LoseWay says the rest)
                    if (voice.HearsMeasured) slot.LeftOut = slot.LeftOut with { Older = measured };
                    return;
                }

                slot.WayKey = string.Empty;
                Tells(slot.LeftOut with { Blocks = [.. slot.LeftOut.Blocks.Select(b => b.Why == LiveReasons.NeedsSong ? b with { Why = LiveReasons.NotMeasured } : b)] }, null);
            }
        }
    }

    // a line of the live sound in the Build Log
    private void Say(string level, string text, string? block = null)
    {
        string name = block ?? melody.Name;
        if (FuseChainHost.OpenLog?.Invoke(name, "Live") is not { } run) return;
        run.Note(level, text, name);
        run.Close();
    }

    // tells the panels that the sound of a target changed; one that fails does not stop the keys
    private void Tell(LiveTarget target)
    {
        try
        {
            Changed?.Invoke(target);
        }
#pragma warning disable CA1031 // a listener is any panel; the keys play on
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Say("warn", "The Keyboard panel did not follow the sound: " + ex.Message, SlotOf(target).Name);
        }
    }

    // a failure of the effects leaves the instrument alone; it is said where the reason of a missing sound is said
    private async Task Aside(Func<Task> work, Action? failed = null, string? block = null)
    {
        try
        {
            await Task.Run(work).ConfigureAwait(false);   // never under the gate or on the window's thread
        }
#pragma warning disable CA1031 // the instrument plays on without its effects, whatever stopped them
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // what happened goes to the Build Log; the window says what it means for the person
            Say("warn", "The effects for live playing did not start: " + ex.Message, block);
            failed?.Invoke();
        }
    }

    // only of the sound it was made for: a failure of another instrument, or of effects that were changed meanwhile, says nothing about this one
    private void LoseWay(Slot slot, LiveVoice voice, int number)
    {
        lock (gate)
        {
            if (!ReferenceEquals(slot.Voice, voice) || !voice.IsLastWay(number) || voice.WasGiven(number)) return;
            slot.LeftOut = new LiveLeftOutList([], 0, Failed: true, Kept: voice.HeardWay) { Older = voice.HeardWay ? slot.LeftOut.Older : [] };
            slot.WayKey = string.Empty;   // the next edit tries again
            voice.LoseWay(number);
        }

        EffectsChanged?.Invoke();
    }

    // ten times a second while a value on the way moves: its value at the playhead goes to the effect, which glides to it
    // False: another call is at it
    internal bool Follow()
    {
        if (Interlocked.Exchange(ref following, 1) != 0) return false;
        try
        {
            foreach (Slot slot in new[] { melody, drums })
            {
                if (slot.Moving is not { } moving || slot.Voice is not { } voice || spec is not { } words) continue;
                (HeardKnobs curves, string path) = (KnobsOf(slot.Request), slot.Request?.Path ?? string.Empty);
                if (IsTurned(slot.Request)) voice.Guard.Turn(true);
                long frame = PlaceOf(moving.Rate);
                AmpleDocument newest = (slot.Request is { Set: null } request ? request.Played() : null) ?? moving.Doc;
                foreach (BlockNode begun in moving.With(curves, path))
                {
                    // a knob that was written meanwhile: its block in the text of now, or the old value would come back until the next chain is there
                    BlockNode written = (moving.Knobs.Contains(begun.Name) ? newest.Blocks.FirstOrDefault(b => b.Name == begun.Name && b.Type == begun.Type) : null) ?? begun;
                    BlockNode still = moving.Controls.At(LiveSong.Still(curves.Over(moving.Doc, path, written, written, words), words, moving.Doc, frame, moving.Rate), frame);
                    string print = string.Join('\n', still.Parameters.Select(p => p.Name + "=" + p.Value)) + "\n" + curves.TextOf(path, written.Name);
                    if (moving.Last.GetValueOrDefault(written.Name) == print) continue;
                    moving.Last[written.Name] = print;
                    BlockNode linked = still.CopyHeader();
                    linked.Parameters.AddRange(still.Parameters);
                    linked.Froms.AddRange(moving.Song.Blocks.First(b => b.Name == written.Name).Froms);
                    voice.Heard.TurnAnywhere(
                        linked, FuseParameters.Of(linked, words, AmpleVersions.Of(moving.Doc)), Ample.Audio.Engine.ChannelMode.Of(linked, moving.Doc));
                }
            }
        }
        finally
        {
            Volatile.Write(ref following, 0);
        }

        return true;
    }

    // the frame of the song the values over time are read at: where it plays or would play from
    private long PlaceOf(int rate)
    {
        double seconds = Playhead?.Invoke() ?? (FuseChainHost.Shared is { Playing: true } fuse ? fuse.PositionSeconds : 0);
        return double.IsFinite(seconds) ? (long)(Math.Clamp(seconds, 0, 86_400) * rate) : 0;
    }

    // the level and the channels the take of a SoundFont block has: its level belongs to all its notes together, so they are asked for (a take is measured once)
    private static (double Level, bool Mono)? TakeOf(
        LiveSound sound, AmpleDocument? doc, SpecData words, Request request, int rate, CancellationToken stop, out bool ended)
    {
        ended = false;
        if (sound.Block is not { } block || sound.Font is not { Raw: false } || doc is null || request.Project is not { } project) return null;
        if (block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "notes") is not { } notes) return null;
        try
        {
            (string path, string text) = (request.Path, request.Text);
            (byte[]? data, _, _) = Task.Run(() => project.BuildBlockDataAsync(path, text, notes.Block, notes.Output, stop), stop).GetAwaiter().GetResult();
            if (data is null) return null;
            BlockNode still = LiveSong.Still(block, words, doc, 0, rate);
            still.Froms.AddRange(block.Froms);
            AmpleDocument song = doc.WithBlocksOf([.. doc.Blocks.Select(b => ReferenceEquals(b, block) ? still : b)]);
            if (FuseInstruments.Create(words, request.Root, song, still, data, rate, project.Measures) is not { } twin) return null;
            return StreamingInstruments.LevelOf(twin) is { } level ? (level, twin.Channels == 1) : null;
        }
        catch (Exception ex) when (FuseChainHost.IsEnd(ex, stop))
        {
            ended = true;
            return null;
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or System.IO.IOException or InvalidOperationException or ArgumentException)
        {
            return null;   // the reference note sets the level then
        }
    }

    /// <summary>What else than its block decides a sound.</summary>
    /// <param name="block">The block, or null for the own sound.</param>
    /// <param name="root">The project.</param>
    /// <param name="channel">The channel of a sequencer that was chosen, or null.</param>
    /// <returns>A text for its key.</returns>
    internal static string ExtraOf(BlockNode? block, string root, string? channel) => block?.Type switch
    {
        "sequencer" => channel ?? string.Empty,
        "tracker" => ModuleOf(block, root),   // its instrument is in the block; the module it comes from can be a file
        "macro" => ModuleOf(block, root),   // its wave tables, terrain and FM bank can be files
        "plugin-instrument" => PluginKeysChoice.Of(root),
        _ => string.Empty,
    };

    /// <summary>Gets or sets what looks which samples of a block are not here (a test counts it).</summary>
    internal Func<BlockNode?, string, string> Lack { get; set; } = LackOf;

    /// <summary>Which samples of a block are not here: once they are, it is another sound, though the song did not change. It reads the disk, so never under the gate.</summary>
    /// <param name="block">The block, or null for the own sound.</param>
    /// <param name="root">The project.</param>
    /// <returns>A text for its key; empty when nothing is missing.</returns>
    internal static string LackOf(BlockNode? block, string root) => block is null ? string.Empty : Ample.Audio.Engine.SampleSet.MissingOf(block, root) ?? string.Empty;

    // a module that is saved again is another sound under the keys, though the song did not change; empty when the music is in the song
    private static string ModuleOf(BlockNode block, string root)
    {
        try
        {
            return StreamingInstruments.SampleFilesIdentity(block, root);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            return "unread";   // it is being saved: the next look has it
        }
    }

    private static Slot? Playing(Slot slot) => slot.Voice is null ? null : slot;

    // the sound, else the own sound (or the kit), else the built-in one that needs no pack
    private static (LiveEngine Engine, LiveSound Sound)? Made(LiveTarget target, LiveSound sound, LiveSource from, Request request, (double Level, bool Mono)? take, string lacks)
    {
        string? refused = null;
        if (TwinRefusal.Of(() => LiveSounds.Make(sound, from, take), w => refused = w) is { } first) return (first, sound);
        bool kit = target == LiveTarget.Drums;
        string why = sound.Block is { } block ? LiveSounds.NotMade(block, from.ProjectRoot, refused, lacks) : "The General MIDI pack is not installed";
        if (sound.Block is not null)
        {
            LiveSound own = (kit ? LiveSounds.Kit() : LiveSounds.Own(request.Own)) with { Instead = why };
            if (LiveSounds.Make(own, from) is { } second) return (second, own);
        }

        if (LiveSounds.BuiltIn(kit, from.Spec, from.Rate) is not { } last) return null;
        LiveSounds.SayNoPack();
        return (last, new LiveSound(null, null, kit ? "built-in drums" : "built-in piano", why));
    }

    // at a knob that is dragged every step can leave a sound with a key on it
    private const int MostHeld = 2;

    // under the gate: the sound rings out and leaves the mix; the ones that have ended are let go. With `holds` its keys stay on it until they are up
    private void Leave(Slot slot, bool holds)
    {
        LetGoOfEnded();
        if (slot.Take() is not { } voice) return;
        slot.Older = [.. slot.Older, voice];
        if (voice.Held == 0) slot.End(voice);
        if (!holds) foreach (LiveVoice every in slot.Older) slot.End(every);   // also the ones that kept a key over a change before this one
        LiveVoice[] down = [.. slot.Older.Where(v => v.Held > 0)];
        foreach (LiveVoice oldest in down.SkipLast(MostHeld)) slot.End(oldest);
        voice.Leave();
        leaving.Add(voice);
        LetGoOfEnded();   // a sound of a device that went away does not ring out: nobody reads it
        if (leaving.Count > 0) sweep ??= new Timer(_ => Sweep(), null, SweepEvery, SweepEvery);
    }

    /// <summary>Gets how many sounds that were replaced still ring or have a key down (for the tests).</summary>
    internal int LeavingCount
    {
        get
        {
            lock (gate) return leaving.Count;
        }
    }

    // a sound that rang out is let go within a second, not at the next choice: a plugin has a process of its own
    internal void Sweep()
    {
        lock (gate)
        {
            LetGoOfEnded();
            if (leaving.Count == 0)
            {
                sweep?.Dispose();
                sweep = null;
            }
        }

        CloseGone();
    }

    // not under the gate
    private void CloseGone()
    {
        // one at a time: a second Stop waits for what the first is closing
        lock (closing)
        {
            LiveVoice[] voices;
            lock (gate)
            {
                voices = [.. gone];
                gone.Clear();
            }

            foreach (LiveVoice voice in voices)
            {
                try
                {
                    voice.Dispose();
                }
#pragma warning disable CA1031 // the others are closed too, whatever stopped this one
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    Say("warn", "A sound of the keys did not close: " + ex.Message, voice.Name);
                }
            }
        }
    }

    // under the gate; the caller closes them after it (CloseGone)
    private void LetGoOfEnded()
    {
        foreach (LiveVoice ended in leaving.Where(v => v.Ended || output.IsUnread(v)).ToList())
        {
            // first nothing leads to it any more: a key that comes up later goes to the sound of now
            foreach (Slot slot in new[] { melody, drums })
            {
                slot.LetGo(ended);
                slot.Older = [.. slot.Older.Where(v => !ReferenceEquals(v, ended))];
            }

            // one of a device that went away is in no output, and Remove would close the one of now while nothing is in it yet
            if (ended.Ended && ReferenceEquals(ended.On, output.Current)) output.Remove(ended);
            gone.Add(ended);
            leaving.Remove(ended);
        }
    }

    private sealed record Request(
        AmpleDocument? Doc, SpecData? Words, string Root, string? Block, int Own, IFuseProject? Project = null, string Path = "", string Text = "")
    {
        /// <summary>The song as a build plays it.</summary>
        /// <returns>The song, or null.</returns>
        public AmpleDocument? Played()
        {
            if (Volatile.Read(ref read) is { } before) return before;   // asked again for every step of a knob, and a big song takes long to read
            AmpleDocument? song = Doc is null ? null : Project is not null && Text.Length > 0 ? Project.ParseForPlay(Text) : AmpleVersions.ForBuild(Doc);
            // a set plays at the tempo of the song that is open: a time in beats follows it, a time in milliseconds does not
            song = Tempo is { } tempo && song?.Project is { } line ? song.WithProject(line with { Tempo = tempo, Timeline = null }) : song;
            Volatile.Write(ref read, song);
            return song;
        }

        private AmpleDocument? read;

        /// <summary>Which samples of its block are not here, looked at once: a new text, another choice and packs that were read are another request.</summary>
        /// <param name="look">Reads the disk.</param>
        /// <returns>The words, empty when nothing is missing.</returns>
        public string Lacks(Func<string> look)
        {
            if (Volatile.Read(ref lacks) is { } before) return before;
            string now = look();
            Volatile.Write(ref lacks, now);
            return now;
        }

        private string? lacks;

        /// <summary>Whether it asks for the same instrument: of the same song, or the same own sound.</summary>
        /// <param name="other">The other.</param>
        /// <returns>True when it does; its values can differ.</returns>
        public bool IsSameSound(Request other) =>
            (Root, Path, Set?.Path, Block) == (other.Root, other.Path, other.Set?.Path, other.Block) && (Block is not null || Own == other.Own);

        /// <summary>Gets the sound set the block is of, or null.</summary>
        public SoundSet? Set { get; init; }

        /// <summary>Gets the tempo the song is played at, or null for its own.</summary>
        public double? Tempo { get; init; }

        /// <summary>Gets a value indicating whether the effects stop at the first mixer.</summary>
        public bool ToMixer { get; init; }
    }

    // the instrument that was measured: the text of its way and of the voices of its kit, the block itself, and the measurements
    private sealed record LiveMeasured(string Way, string Kit, BlockNode Block, LiveMeasures Known);

    // the values on the way that move, and what was sent last
    private sealed record Moving(AmpleDocument Doc, AmpleDocument Song, LiveControls Controls, int Rate, Dictionary<string, string> Last)
    {
        /// <summary>Gets the blocks as the song writes them.</summary>
        public IReadOnlyList<BlockNode> Blocks { get; } =
            [.. Doc.Blocks.Where(b => (LiveSong.Moves(b) || Controls.Steers(b.Name)) && Song.Blocks.Any(s => s.Name == b.Name && s.Froms.Count > 0))];

        /// <summary>Gets a value indicating whether a value moves.</summary>
        public bool Any => Blocks.Count > 0;

        /// <summary>Gets the blocks of which a knob was turned.</summary>
        public HashSet<string> Knobs { get; } = new(StringComparer.Ordinal);

        /// <summary>The same with the blocks of which a knob is turned, or was.</summary>
        /// <param name="curves">The knobs.</param>
        /// <param name="path">The song.</param>
        /// <returns>The blocks.</returns>
        public IReadOnlyList<BlockNode> With(HeardKnobs curves, string path)
        {
            if (curves.Any) Knobs.UnionWith(Doc.Blocks.Where(b => curves.TextOf(path, b.Name).Length > 0).Select(b => b.Name));
            return Knobs.Count == 0 ? Blocks
                : [.. Blocks, .. Doc.Blocks.Where(b => !Blocks.Contains(b) && Knobs.Contains(b.Name) && Song.Blocks.Any(s => s.Name == b.Name && s.Froms.Count > 0))];
        }
    }

    /// <summary>The instrument of a target: what the router holds. The sound behind it changes; every call takes the one of now, without a lock.</summary>
    private sealed class Slot : ILiveInstrument, ILiveSounding
    {
        private LiveSound? sounding;

        public LiveSound? Sounding => Volatile.Read(ref sounding);

        private readonly object choosing = new();   // which sound was chosen last, and how far that one is
        private LiveVoice? voice;
        private Request? latest;
        private LiveStage reached;
        private long asked;
        private bool refused;

        public LiveVoice? Voice => Volatile.Read(ref voice);

        public string Key { get; private set; } = string.Empty;

        /// <summary>Gets or sets which block it is, and in which project: a change of that block can be followed. Empty for another sound.</summary>
        public string Home { get; set; } = string.Empty;

        /// <summary>Gets or sets what the effects were made from.</summary>
        public string WayKey { get; set; } = string.Empty;

        // the file of the song it was made for
        public string Song { get; set; } = string.Empty;

        public string Root { get; set; } = string.Empty;

        public LiveVoice? Plays(string? block, string song) => block is not null && Name == block && Song == song ? Voice : null;

        public void Refuse(string why) => (Instead, refused) = (why, true);

        // the value that made no sound is gone again
        public void Accept()
        {
            if (refused) (Instead, refused) = (string.Empty, false);
        }

        // the blocks its instrument is made from, and the values knobs had them at when it was asked for last (HeardKnobs.TextOf)
        public string[] Reads { get; set; } = [];

        public string Turned { get; set; } = string.Empty;

        // the same of what the voice plays: a request that is still being made, or was refused, did not change it
        public string Taken { get; set; } = string.Empty;

        // the guard of the chain that plays, held for a request of which no chain was asked yet
        public Ample.Audio.Streaming.NormalizeGuard? Level { get; set; }

        // the song its level was read from
        public AmpleDocument? LevelOf { get; set; }

        /// <summary>Gets or sets the blocks on the way that are not heard, with the reason, and what that saves.</summary>
        public LiveLeftOutList LeftOut { get; set; } = LiveLeftOutList.None;

        /// <summary>Gets or sets what comes after the instrument in the chain that is heard, as the song wrote it.</summary>
        public string HeardWay { get; set; } = string.Empty;

        /// <summary>Gets or sets what was measured last after an instrument: it outlives the voice.</summary>
        public LiveMeasured? Measures { get; set; }

        /// <summary>Gets or sets a value indicating whether it plays a plugin of the song.</summary>
        public bool IsPlugin { get; set; }

        /// <summary>Gets or sets the rings of the song after the instrument.</summary>
        public int Rings { get; set; }

        /// <summary>Gets or sets the values on the way that move.</summary>
        public Moving? Moving { get; set; }

        public string Name { get; private set; } = string.Empty;

        public string Instead { get; private set; } = string.Empty;

        public Request? Request { get; set; }

        // the stage of the sound that was chosen last. What is told of a sound before it is not heard (Reach), so a slow one never says that this one is ready
        public LiveStage Stage
        {
            get
            {
                lock (choosing)
                {
                    if (reached != LiveStage.Ready) return reached;
                    return Voice?.Stage ?? LiveStage.Preparing;
                }
            }
        }

        // the same sound asked for again (an edit of the song) keeps its stage
        public long Ask(Request request)
        {
            lock (choosing)
            {
                if (latest is null || !latest.IsSameSound(request)) reached = LiveStage.Preparing;
                latest = request;
                return Interlocked.Increment(ref asked);
            }
        }

        // the last question once more; one that comes in meanwhile stays the last
        public (Request Request, long Ticket)? AskAgain()
        {
            lock (choosing) return latest is { } request ? (request, Interlocked.Increment(ref asked)) : null;
        }

        public void Forget()
        {
            lock (choosing)
            {
                (latest, reached) = (null, LiveStage.None);
                Interlocked.Increment(ref asked);
            }
        }

        public void Reach(long ticket, LiveStage stage)
        {
            lock (choosing) if (asked == ticket) reached = stage;
        }

        public bool IsLast(long ticket) => Interlocked.Read(ref asked) == ticket;

        public void Put(LiveVoice next, string key, LiveSound sound)
        {
            (Key, Name, Instead, refused) = (key, sound.Name, sound.Instead, false);
            Volatile.Write(ref sounding, sound);
            Volatile.Write(ref voice, next);
        }

        public LiveVoice? Take()
        {
            (Key, Name, Instead, Home, WayKey, Moving, LeftOut) = (string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, null, LiveLeftOutList.None);
            (Taken, Level) = (string.Empty, null);
            return Interlocked.Exchange(ref voice, null);
        }

        // the sound each key that is down began on: the sound of now, or one it replaced. No lock: a note waits for nothing
        private readonly LiveVoice?[] keys = new LiveVoice?[17 * 128];
        private LiveVoice[] older = [];

        // the sounds this one replaced that did not end yet, the oldest first (written under the gate)
        public LiveVoice[] Older
        {
            get => Volatile.Read(ref older);
            set => Volatile.Write(ref older, value);
        }

        private static int KeyOf(int channel, int pitch) => (Math.Clamp(channel, 1, 16) * 128) + Math.Clamp(pitch, 0, 127);

        public Action? Unheard { get; init; }

        public void NoteOn(int channel, int pitch, int velocity, long ticks)
        {
            if (refused && Instead == NoDevice) Unheard?.Invoke();
            if (Voice is not { } now) return;
            now.Hold();   // before it is seen to have no keys
            LiveVoice? before = Interlocked.Exchange(ref keys[KeyOf(channel, pitch)], now);
            if (before is not null && !ReferenceEquals(before, now)) before.NoteOff(channel, pitch, ticks);   // the same key again
            before?.LetKeyGo();
            now.NoteOn(channel, pitch, velocity, ticks);
        }

        public void NoteOff(int channel, int pitch, long ticks)
        {
            LiveVoice? on = Interlocked.Exchange(ref keys[KeyOf(channel, pitch)], null);
            (on ?? Voice)?.NoteOff(channel, pitch, ticks);
            on?.LetKeyGo();
        }

        public void Bend(int channel, double semitones)
        {
            Voice?.Bend(channel, semitones);
            foreach (LiveVoice v in Older) if (v.Held > 0) v.Bend(channel, semitones);
        }

        public void Control(int channel, int controller, int value)
        {
            Voice?.Control(channel, controller, value);
            foreach (LiveVoice v in Older) if (v.Held > 0) v.Control(channel, controller, value);
        }

        public void Pressure(int channel, int pitch, int value)
        {
            Voice?.Pressure(channel, pitch, value);
            foreach (LiveVoice v in Older) if (v.Held > 0) v.Pressure(channel, pitch, value);
        }

        public void AllNotesOff()
        {
            LetAllGo();
            Voice?.AllNotesOff();
            foreach (LiveVoice v in Older) v.AllNotesOff();
        }

        // the notes of one sound end, whatever keys are down on it; their key up goes to the sound of now, which does not know them
        public void End(LiveVoice voice)
        {
            LetGo(voice);
            voice.AllNotesOff();
        }

        public void LetAllGo() => LetGo(null);

        // null: of every sound
        public void LetGo(LiveVoice? of)
        {
            for (int key = 0; key < keys.Length; key++)
            {
                if (Volatile.Read(ref keys[key]) is not { } on || (of is not null && !ReferenceEquals(on, of))) continue;
                if (ReferenceEquals(Interlocked.CompareExchange(ref keys[key], null, on), on)) on.LetKeyGo();
            }
        }

        // what the sound is made again for
        public Action? Silenced { get; init; }

        public void AllSoundOff()
        {
            LetAllGo();
            foreach (LiveVoice v in Older) v.AllSoundOff();
            if (Voice is not { } sounds) return;
            if (sounds.Idle)
            {
                sounds.AllNotesOff();   // nothing rings
                return;
            }

            sounds.AllSoundOff();
            Silenced?.Invoke();
        }

        // the same sound asked for again is a new one: the one of now has a tail
        public void Outdate() => (Key, Home, WayKey) = (string.Empty, string.Empty, string.Empty);
    }
}
