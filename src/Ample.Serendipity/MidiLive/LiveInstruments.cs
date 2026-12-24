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
    private readonly StudioAudioOutput output;
    private readonly Slot melody = new();
    private readonly Slot drums = new();
    private readonly List<LiveVoice> leaving = [];
    private SpecData? spec;
    private LivePressure keysPressure = LivePressure.Sound;
    private LivePressure padsPressure = LivePressure.Volume;
    private double rollSeconds = 0.125;
    private static readonly TimeSpan FollowEvery = TimeSpan.FromMilliseconds(100);
    private Timer? follow;
    private static readonly TimeSpan SweepEvery = TimeSpan.FromSeconds(1);
    private Timer? sweep;
    private int wanted;   // the changes of the choice for plugins
    private bool switching;
    private int following;
    private string liveEffects = LiveEffectChoices.Fast;
    private string? sequencerChannel;
    private bool disposed;

    /// <summary>Initializes a new instance of the <see cref="LiveInstruments"/> class.</summary>
    /// <param name="output">The output.</param>
    /// <param name="spec">The templates while no song is open, or null for those of the Studio.</param>
    public LiveInstruments(StudioAudioOutput output, SpecData? spec = null)
    {
        this.output = output ?? throw new ArgumentNullException(nameof(output));
        this.spec = spec;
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
            return new LiveEffectsReport(slot.Name, liveEffects, [], 0, delay + left.SavesMs + (slot.Rings * FuseBranch.InteractiveMs), InSong: true);
        }

        return new LiveEffectsReport(slot.Voice is null ? string.Empty : slot.Name, liveEffects, left.Blocks, left.SavesMs, delay, Failed: left.Failed);
    }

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
        Give(target, RequestOf(song, block, ownProgram), SlotOf(target).Ask());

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
        long ticket = SlotOf(target).Ask();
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
        Give(target, new Request(doc, words, projectRoot, block, ownProgram, project, path, text), SlotOf(target).Ask());

    private static Request RequestOf(SongDocument? song, string? block, int ownProgram) => new(
        song?.Parsed, song?.Spec, song?.ProjectRoot ?? string.Empty, block, ownProgram,
        song is null ? null : FuseChainHost.Shared?.OpenProject, song?.Path ?? string.Empty, song?.Text ?? string.Empty);

    /// <summary>Lets go of every note of both sounds (any thread).</summary>
    public void AllNotesOff()
    {
        melody.AllNotesOff();
        drums.AllNotesOff();
    }

    /// <summary>Ends live playing: the sounds leave the output, which goes back to its normal buffers, or closes when nothing else plays.</summary>
    public void Stop()
    {
        lock (gate)
        {
            foreach (Slot slot in new[] { melody, drums })
            {
                slot.Ask();   // a sound that is still being read does not come in any more
                slot.Request = null;
                if (slot.Take() is { } voice) leaving.Add(voice);
            }

            foreach (LiveVoice voice in leaving)
            {
                output.Remove(voice);
                voice.Dispose();
            }

            leaving.Clear();
            sweep?.Dispose();
            sweep = null;
            follow?.Dispose();
            follow = null;
            output.EndLive();
        }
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

    // the device went away or came back with another rate: the sounds are made again for the output of now
    private void Again()
    {
        foreach (LiveTarget target in new[] { LiveTarget.Melody, LiveTarget.Drums })
        {
            Slot slot = SlotOf(target);
            if (slot.Request is { } request) Give(target, request, slot.Ask());
        }
    }

    private Slot? Give(LiveTarget target, Request request, long ticket)
    {
        if (target == LiveTarget.None) return null;
        Slot slot = SlotOf(target);
        AmpleDocument? doc = request.Played();   // the parts of a component are blocks of their own here, as in a build
        SpecData words;
        LiveSound sound;
        (AmpleDocument Song, string Target)? way;
        string key, wayKey, effects;
        int deviceRate, channels, rate;
        long frame;
        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket)) return Playing(slot);
            slot.Request = request;
            words = request.Words ?? spec ?? SpecRoot.Find().LoadSpecData();
            spec = words;
            if (output.BeginLive() is not { } format) return null;
            (deviceRate, channels) = format;
            rate = doc is null ? deviceRate : FusePlan.TimingOf(doc, 1).SongRate;   // the rate of the song: what is heard is what a build makes
            frame = PlaceOf(rate);
            sound = LiveSounds.Choose(target, doc, request.Block, request.Own);
            effects = liveEffects;
            way = effects == LiveEffectChoices.Off || doc is null || sound.Block is null || request.Project is null
                ? null
                : LiveSong.Of(doc, words, sound.Block.Name, frame, rate);
            key = LiveSounds.KeyOf(sound, null, doc, request.Root, rate, ExtraOf(sound.Block, request.Root, sequencerChannel));
            // the effects stay when only the instrument changed, unless one of them is measured on its sound
            bool measured = way?.Song.Blocks.Any(b => Ample.Audio.Streaming.StreamingEffects.Measured(b.Type)) == true;
            wayKey = LiveSounds.KeyOf(sound, way?.Song, doc, request.Root, rate, effects, own: measured);
            if (slot.Voice is { } now && slot.Key == key && now.Channels == channels && now.DeviceRate == deviceRate && output.Has(now))
            {
                slot.Accept();
                if (sound.Block is { Type: "plugin-instrument" } plugin && doc is not null)
                {
                    LiveMakers.Follow(plugin, new LiveSource(doc, words, request.Root, rate, frame));
                }

                if (now.Font is { } font && sound is { Block: not null, Font.Raw: false } && !ReferenceEquals(slot.LevelOf, request.Doc))
                {
                    slot.LevelOf = request.Doc;
                    Levels = Aside(() =>
                    {
                        // other notes: the level of the block is another one, for the notes it had too
                        if (TakeOf(sound, doc, words, request, rate) is { } level && ReferenceEquals(slot.Request, request)) font.Follow(level.Level);
                        return Task.CompletedTask;
                    });
                }

                if (slot.WayKey == wayKey) return slot;
                slot.WayKey = wayKey;
                Effects = Aside(() => MakeWayAsync(slot, now, request, doc, way, sound.Block?.Name, effects, rate, frame));   // the same instrument, other effects: its notes go on
                return slot;
            }
        }

        // the samples are read outside the gate: Stop and the next choice do not wait for them
        LiveSource from = new(doc ?? new AmpleDocument(), words, request.Root, rate, frame, sequencerChannel);
        bool sends = way is { } w && w.Song.Blocks.Any(b => b.Froms.Any(f => f.Block == sound.Block!.Name && f.Output is "send" or "chorus"));
        // the same block of the same song: a block with that name in another song is another sound
        string home = System.Text.Json.JsonSerializer.Serialize(
            new[] { request.Root, request.Path, sound.Block?.Type ?? string.Empty, sound.Block?.Name ?? string.Empty, sends ? "sends" : string.Empty });
        (double Level, bool Mono)? take = TakeOf(sound, doc, words, request, rate);
        // under the gate: the voice of the same block takes its new values, its notes and its effects go on
        bool Stays(Func<LiveVoice, bool> follow)
        {
            if (sound.Block is null || slot.Voice is not { } voice || slot.Home != home || voice.Channels != channels || voice.DeviceRate != deviceRate || voice.Hub.Rate != rate) return false;
            bool mono = voice.Hub.Mono;
            if (!output.Has(voice) || !follow(voice)) return false;
            slot.Put(voice, key, sound);
            slot.LevelOf = request.Doc;
            if (slot.WayKey != wayKey || mono != voice.Hub.Mono)
            {
                slot.WayKey = wayKey;
                Effects = Aside(() => MakeWayAsync(slot, voice, request, doc, way, sound.Block.Name, effects, rate, frame));
            }

            return true;
        }

        bool stays;
        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket)) return Playing(slot);
            stays = Stays(v => v.Font is { } font && LiveSounds.Follow(font, sound, from, take));
        }

        if (stays)
        {
            Changed?.Invoke(target);
            return slot;
        }

        (LiveEngine Engine, LiveSound Sound)? made = Made(target, sound, from, request, take);
        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket))
            {
                (made?.Engine as IDisposable)?.Dispose();
                return Playing(slot);
            }

            stays = made is { } same && ReferenceEquals(same.Sound, sound) && Stays(v => v.Become(same.Engine));
        }

        if (stays)
        {
            (made?.Engine as IDisposable)?.Dispose();   // its sounds have another owner now
            Changed?.Invoke(target);
            return slot;
        }

        lock (gate)
        {
            if (disposed || !slot.IsLast(ticket))
            {
                (made?.Engine as IDisposable)?.Dispose();
                return Playing(slot);
            }

            // a value the block cannot be made with: the keys keep the sound of that block, and the panel says why
            if (sound.Block is { } wanted && made is null or { Sound.Block: null } && slot.Plays(sound.Block?.Name, request.Path) is { } still
                && still.Channels == channels && still.DeviceRate == deviceRate && output.Has(still))
            {
                (made?.Engine as IDisposable)?.Dispose();
                slot.Refuse(made?.Sound.Instead ?? LiveSounds.NotMade(wanted, request.Root));
                // fire-and-forget-ok: Tell writes what fails to the Build Log
                _ = Task.Run(() => Tell(target));   // not under the gate
                return slot;
            }

            Leave(slot);
            if (made is not { } ready) return null;
            LiveVoice voice = new(ready.Engine, deviceRate, channels, target == LiveTarget.Drums ? "live drums" : "live keys", sends, Volume);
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
                return null;
            }

            slot.Put(voice, key, ready.Sound);
            slot.Home = ReferenceEquals(ready.Sound, sound) ? home : string.Empty;   // another sound in its place does not follow the block
            slot.IsPlugin = ready.Sound.Block?.Type == "plugin-instrument";
            slot.Rings = slot.IsPlugin && LiveSong.Of(doc!, words, ready.Sound.Name, frame, rate) is { } path ? LiveSong.RingsTo(path.Song, ready.Sound.Name, path.Target) : 0;
            slot.WayKey = wayKey;
            slot.LevelOf = request.Doc;
            slot.Song = request.Path;
            if (ready.Sound.Block is not null) Effects = Aside(() => MakeWayAsync(slot, voice, request, doc, way, sound.Block?.Name, effects, rate, frame));
        }

        Changed?.Invoke(target);
        return slot;
    }

    // the effects of the song after the instrument, made beside it; the instrument is heard alone until they are there
    private async Task MakeWayAsync(
        Slot slot, LiveVoice voice, Request request, AmpleDocument? doc, (AmpleDocument Song, string Target)? way, string? instrument, string effects, int rate, long frame)
    {
        LiveVoice.LiveUse use = new();
        FuseChainVoice? tree = null;
        AmpleDocument? song = null;
        LiveLeftOutList skipped = LiveLeftOutList.None;
        LiveControls controls = LiveControls.None;
        if (way is { } found && doc is not null && request.Project is { } project)
        {
            controls = await LiveControls.OfAsync(project, request.Path, request.Text, doc, found.Song).ConfigureAwait(false);
            AmpleDocument still = controls.At(found.Song, frame);
            (IFuseInput, bool)? Source(string block, string? port) => block == instrument ? (new LiveTap(voice.Hub, port, () => use.Ended, frame), voice.Hub.Mono)
                : block == LiveSong.Silence ? (new LiveSilence(rate), true) : null;
            (tree, song, IReadOnlyList<LiveLeftOut> blocks, double saves) = await FuseChainHost.LiveTreeAsync(
                project, request.Path, request.Text, still, found.Target, Source, rate, effects == LiveEffectChoices.All).ConfigureAwait(false);
            skipped = new LiveLeftOutList(blocks, saves);
        }

        lock (gate)
        {
            if (disposed || !ReferenceEquals(slot.Voice, voice)) return;
            tree ??= new FuseChainVoice(new LiveTap(voice.Hub, null, () => use.Ended, frame), []);
            voice.Through(tree, use);
            slot.LeftOut = skipped;
            slot.Moving = song is null || doc is null ? null : new Moving(doc, song, controls, rate, new Dictionary<string, string>(StringComparer.Ordinal));
            if (slot.Moving?.Any == true) follow ??= new Timer(_ => Follow(), null, FollowEvery, FollowEvery);
        }

        EffectsChanged?.Invoke();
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
            if (FuseChainHost.OpenLog?.Invoke(melody.Name, "Live") is not { } run) return;
            run.Note("warn", "The Keyboard panel did not follow the sound: " + ex.Message, melody.Name);
            run.Close();
        }
    }

    // a failure of the effects leaves the instrument alone; it is said where the reason of a missing sound is said
    private async Task Aside(Func<Task> work)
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
            if (FuseChainHost.OpenLog?.Invoke(melody.Name, "Live") is { } run)
            {
                run.Note("warn", "The effects for live playing did not start: " + ex.Message, melody.Name);
                run.Close();
            }

            foreach (Slot slot in new[] { melody, drums })
            {
                if (slot.Voice is not null) slot.LeftOut = new LiveLeftOutList([], 0, Failed: true);
            }

            EffectsChanged?.Invoke();
        }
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
                if (slot.Moving is not { Any: true } moving || slot.Voice is not { } voice || spec is not { } words) continue;
                long frame = PlaceOf(moving.Rate);
                foreach (BlockNode written in moving.Blocks)
                {
                    BlockNode still = moving.Controls.At(LiveSong.Still(written, words, moving.Doc, frame, moving.Rate), frame);
                    string print = string.Join('\n', still.Parameters.Select(p => p.Name + "=" + p.Value));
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
    private static (double Level, bool Mono)? TakeOf(LiveSound sound, AmpleDocument? doc, SpecData words, Request request, int rate)
    {
        if (sound.Block is not { } block || sound.Font is not { Raw: false } || doc is null || request.Project is not { } project) return null;
        if (block.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "notes") is not { } notes) return null;
        try
        {
            (string path, string text) = (request.Path, request.Text);
            (byte[]? data, _, _) = Task.Run(() => project.BuildBlockDataAsync(path, text, notes.Block, notes.Output)).GetAwaiter().GetResult();
            if (data is null) return null;
            BlockNode still = LiveSong.Still(block, words, doc, 0, rate);
            still.Froms.AddRange(block.Froms);
            AmpleDocument song = doc.WithBlocksOf([.. doc.Blocks.Select(b => ReferenceEquals(b, block) ? still : b)]);
            if (FuseInstruments.Create(words, request.Root, song, still, data, rate, project.Measures) is not { } twin) return null;
            return StreamingInstruments.LevelOf(twin) is { } level ? (level, twin.Channels == 1) : null;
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
        "plugin-instrument" => PluginKeysChoice.Of(root),
        _ => string.Empty,
    };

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
    private static (LiveEngine Engine, LiveSound Sound)? Made(LiveTarget target, LiveSound sound, LiveSource from, Request request, (double Level, bool Mono)? take)
    {
        if (LiveSounds.Make(sound, from, take) is { } first) return (first, sound);
        bool kit = target == LiveTarget.Drums;
        string why = sound.Block is { } block ? LiveSounds.NotMade(block, from.ProjectRoot) : "The General MIDI pack is not installed";
        if (sound.Block is not null)
        {
            LiveSound own = (kit ? LiveSounds.Kit() : LiveSounds.Own(request.Own)) with { Instead = why };
            if (LiveSounds.Make(own, from) is { } second) return (second, own);
        }

        if (LiveSounds.BuiltIn(kit, from.Spec, from.Rate) is not { } last) return null;
        LiveSounds.SayNoPack();
        return (last, new LiveSound(null, null, kit ? "built-in drums" : "built-in piano", why));
    }

    // under the gate: the sound rings out and leaves the mix; the ones that have ended are let go
    private void Leave(Slot slot)
    {
        LetGoOfEnded();
        if (slot.Take() is not { } voice) return;
        voice.AllNotesOff();
        voice.Leave();
        leaving.Add(voice);
        sweep ??= new Timer(_ => Sweep(), null, SweepEvery, SweepEvery);
    }

    // a sound that rang out is let go within a second, not at the next choice: a plugin has a process of its own
    internal void Sweep()
    {
        lock (gate)
        {
            LetGoOfEnded();
            if (leaving.Count > 0) return;
            sweep?.Dispose();
            sweep = null;
        }
    }

    private void LetGoOfEnded()
    {
        foreach (LiveVoice gone in leaving.Where(v => v.Ended).ToList())
        {
            output.Remove(gone);
            gone.Dispose();
            leaving.Remove(gone);
        }
    }

    private sealed record Request(
        AmpleDocument? Doc, SpecData? Words, string Root, string? Block, int Own, IFuseProject? Project = null, string Path = "", string Text = "")
    {
        /// <summary>The song as a build plays it.</summary>
        /// <returns>The song, or null.</returns>
        public AmpleDocument? Played() => Doc is null ? null : Project is not null && Text.Length > 0 ? Project.ParseForPlay(Text) : AmpleVersions.ForBuild(Doc);
    }

    // the values on the way that move, and what was sent last
    private sealed record Moving(AmpleDocument Doc, AmpleDocument Song, LiveControls Controls, int Rate, Dictionary<string, string> Last)
    {
        /// <summary>Gets the blocks as the song writes them.</summary>
        public IReadOnlyList<BlockNode> Blocks { get; } =
            [.. Doc.Blocks.Where(b => LiveSong.Moves(b) && Song.Blocks.Any(s => s.Name == b.Name && s.Froms.Count > 0))];

        /// <summary>Gets a value indicating whether a value moves.</summary>
        public bool Any => Blocks.Count > 0;
    }

    /// <summary>The instrument of a target: what the router holds. The sound behind it changes; every call takes the one of now, without a lock.</summary>
    private sealed class Slot : ILiveInstrument, ILiveSounding
    {
        private LiveSound? sounding;

        public LiveSound? Sounding => Volatile.Read(ref sounding);

        private LiveVoice? voice;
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

        public LiveVoice? Plays(string? block, string song) => block is not null && Name == block && Song == song ? Voice : null;

        public void Refuse(string why) => (Instead, refused) = (why, true);

        // the value that made no sound is gone again
        public void Accept()
        {
            if (refused) (Instead, refused) = (string.Empty, false);
        }

        // the song its level was read from
        public AmpleDocument? LevelOf { get; set; }

        /// <summary>Gets or sets the blocks on the way that are not heard, with the reason, and what that saves.</summary>
        public LiveLeftOutList LeftOut { get; set; } = LiveLeftOutList.None;

        /// <summary>Gets or sets a value indicating whether it plays a plugin of the song.</summary>
        public bool IsPlugin { get; set; }

        /// <summary>Gets or sets the rings of the song after the instrument.</summary>
        public int Rings { get; set; }

        /// <summary>Gets or sets the values on the way that move.</summary>
        public Moving? Moving { get; set; }

        public string Name { get; private set; } = string.Empty;

        public string Instead { get; private set; } = string.Empty;

        public Request? Request { get; set; }

        public long Ask() => Interlocked.Increment(ref asked);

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
            return Interlocked.Exchange(ref voice, null);
        }

        public void NoteOn(int channel, int pitch, int velocity, long ticks) => Voice?.NoteOn(channel, pitch, velocity, ticks);

        public void NoteOff(int channel, int pitch, long ticks) => Voice?.NoteOff(channel, pitch, ticks);

        public void Bend(int channel, double semitones) => Voice?.Bend(channel, semitones);

        public void Control(int channel, int controller, int value) => Voice?.Control(channel, controller, value);

        public void Pressure(int channel, int pitch, int value) => Voice?.Pressure(channel, pitch, value);

        public void AllNotesOff() => Voice?.AllNotesOff();
    }
}
