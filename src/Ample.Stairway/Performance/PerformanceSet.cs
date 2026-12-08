using Ample.Audio.Streaming;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Performance;

/// <summary>
/// A Performance set as it plays (plan/native-studio-performance.md 3): one voice on the output whose input is the sum of the lanes, every lane a
/// <see cref="SwapInput"/> (the per-branch hand-over of Pulse), and the engine's starts and stops as hand-overs on frames of the set. A lap of a loop clip
/// is a hand-over too (the clip's other branch, moved to its start off the audio thread). The same for every mode: only <see cref="ClipBranches"/> knows it.
/// Called on the UI thread; the audio thread only pulls.
/// </summary>
public sealed class PerformanceSet : IClipPlayer, IDisposable
{
    private readonly Dictionary<string, Lane> lanes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ClipSound> sounds = new(StringComparer.Ordinal);   // by lane and clip
    private readonly Dictionary<string, string> why = new(StringComparer.Ordinal);   // the clips that cannot play, and why
    private readonly List<ClipSound> retiring = [];
    private readonly ClipBranches? branches;   // null in a test that hands the set its sounds (Use)
    private readonly PerformanceLayout layout;
    private readonly string songPath;
    private readonly string text;
    private readonly int rate;
    private readonly int channels;
    private readonly FuseChainVoice voice;
    private readonly PerformanceMix mix;
    private QuantizedStart? heard;
    private DeckOutput? output;   // PF15/PF16: what the output pulls: the deck's cue, up-fader, trim and meter around the voice
    private bool ownGrid;
    private long probeLine;   // a frame of the mix clock and its take frame on the grid the set started on (H4: a new grid gives another one)
    private long probeFrame;
    private bool disposed;
    private bool detached;   // a deck B set: it is on the output from a line of the mix clock and does not follow the song transport
    private int outRate;

    /// <summary>Initializes a new instance of the <see cref="PerformanceSet"/> class (nothing plays until <see cref="StartAsync"/>).</summary>
    /// <param name="layout">The set.</param>
    /// <param name="branches">What makes the clips' sound (the mode).</param>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The song's text the clips are made from.</param>
    /// <param name="workers">The pool that renders the lanes ahead, or null (a test pulls them itself).</param>
    public PerformanceSet(PerformanceLayout layout, ClipBranches branches, string songPath, string text, FuseWorkers? workers)
        : this(layout, Timing(branches, text), workers, branches)
    {
        this.songPath = songPath ?? throw new ArgumentNullException(nameof(songPath));
        this.text = text ?? throw new ArgumentNullException(nameof(text));
        branches.Landed += OnLanded;
    }

    /// <summary>A set whose sounds are handed to it (<see cref="Use"/>): the tests, without a project.</summary>
    /// <param name="layout">The set.</param>
    /// <param name="timing">The song's clock (its rate, the frames of a bar, the beats of a bar).</param>
    /// <param name="workers">The pool, or null.</param>
    /// <param name="branches">What makes the sounds, or null.</param>
    internal PerformanceSet(PerformanceLayout layout, StreamTiming timing, FuseWorkers? workers, ClipBranches? branches = null)
    {
        this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
        ArgumentNullException.ThrowIfNull(timing);
        this.branches = branches;
        songPath = string.Empty;
        text = string.Empty;
        if (layout.Lanes.Count == 0) throw new ArgumentException("A set has at least one lane.", nameof(layout));
        rate = timing.SongRate;
        channels = 2;
        Grid = new LaunchGrid(timing.SamplesPerBar, timing.BeatsPerBar);
        List<FuseChainVoice> laneVoices = [];
        foreach (PerformanceLane l in layout.Lanes)
        {
            SwapInput swap = new(Silent());
            LaneGain gain = new();
            FuseChainVoice laneVoice = new(swap, [("lane " + l.Name, gain, new BlockMeter())]);
            lanes[l.Name] = new Lane(l.Name, l.Mode, swap, gain);
            laneVoices.Add(laneVoice);
        }

        mix = new PerformanceMix(laneVoices, workers);
        Jog = new JogScratch(rate, channels);   // PF12: the jog wheel of the deck scratches the sound that plays
        Mixer = new DeckMixer(rate, channels);   // the channel strip of the deck: 3-band EQ with kills and one filter knob
        Lock = new KeyLock(rate, channels);   // PF18/Z135: keeps the key when the deck plays at another speed (ratio 1: a short delay only)
        // a DJ channel: the platter first, then the key lock, then the EQ and filter (review: the mixer before the jog filtered what was scratched)
        voice = new FuseChainVoice(mix, [("jog", Jog, new BlockMeter()), ("keylock", Lock, new BlockMeter()), ("mixer", Mixer, new BlockMeter())]);
        Engine = new PerformanceEngine(Grid, Horizon, Heard, this);
        foreach (PerformanceLane l in layout.Lanes) Engine.AddLane(l.Name, l.Mode);
    }

    private static StreamTiming Timing(ClipBranches branches, string text)
    {
        ArgumentNullException.ThrowIfNull(branches);
        ArgumentNullException.ThrowIfNull(text);
        return FusePlan.TimingOf(branches.Parsed(text), 1);   // PF22: the parse the clips share, not one more
    }

    /// <summary>Hands the set the sound of a clip (a test; the Studio makes it with <see cref="PrepareAsync"/>).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="sound">Its sound.</param>
    internal void Use(string lane, string clip, ClipSound sound)
    {
        sounds[Key(lane, clip)] = sound ?? throw new ArgumentNullException(nameof(sound));
        Refresh(lanes[lane]);
    }

    /// <summary>A take a Pulse clip waited for landed (a pool thread): whoever attached through <see cref="AttachRemake"/> makes the waiting clips again.</summary>
    /// <param name="block">The block whose take landed.</param>
    internal void OnLanded(string block) => Remade?.Invoke(block);

    /// <summary>How many times the waiting clips were asked to be made again (a test counts it).</summary>
    internal int RemakeRequests { get; private set; }

    /// <summary>
    /// Makes the clips that wait for a take again whenever one lands (Pulse). EVERY set needs it, also the cued song of a deck: without it a clip that was made before its take landed
    /// stays silent for good (the second song of a DJ change made no sound for that reason).
    /// </summary>
    /// <param name="post">Runs an action on the thread the clips are made on (the window's dispatcher).</param>
    public void AttachRemake(Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(post);
        Remade += landed => post(() => { _ = RemakeWaitingAsync(); });
    }

    /// <summary>Raised on a pool thread when a take a Pulse clip waited for landed (the block).</summary>
    public event Action<string>? Remade;

    /// <summary>Gets the launch model.</summary>
    public PerformanceEngine Engine { get; }

    /// <summary>Gets the channel strip of the deck (EQ with kills, filter knob), live.</summary>
    public DeckMixer Mixer { get; }

    /// <summary>
    /// Gets or sets how many frames into each clip every clip of this set starts (the cue of the deck): a cued song starts from the bar its music is full,
    /// not from its bar 1. It applies to the clips that
    /// come in after it is set, so it is set before the set starts.
    /// </summary>
    public long StartSkipFrames { get; set; }

    private Task? preSeek;

    /// <summary>Gets the work that puts the clips the transition will launch at the cue (done when it has finished; a transition waits for it).</summary>
    public Task Seeked => preSeek ?? Task.CompletedTask;

    /// <summary>
    /// Puts the branches of the clips a transition will launch at the place the cue of the deck starts them
    /// (on the pool): a seek far into a song takes long, and when the clips are launched on the UI thread the
    /// seek must already be done. Only the clips of these entries (the opening scene, the drop), and only for a set that has not started.
    /// </summary>
    /// <param name="entries">The lanes and clips that will be launched.</param>
    /// <returns>The work.</returns>
    public Task PreSeekAsync(IEnumerable<SceneEntry> entries)
    {
        long skip = StartSkipFrames;
        List<FuseChainVoice> voices = [.. entries.Where(e => e.Clip is not null && sounds.ContainsKey(Key(e.Lane, e.Clip))).Select(e => sounds[Key(e.Lane, e.Clip!)].First).Distinct()];
        // one at a time: two seeks of the same live instrument at once (the cue box sets its text and applies it) corrupt it; a failure is not thrown at whoever waits, the launch seeks again
        Task before = preSeek ?? Task.CompletedTask;
        Task started = before.ContinueWith(
            earlier =>
            {
                foreach (FuseChainVoice v in voices)
                {
                    if (disposed) return;
                    try
                    {
                        v.SeekTo(ClipInput.PlacedOf(v) + skip);
                        _ = v.Ready();
                    }
#pragma warning disable CA1031 // a failed pre-seek only means the launch seeks itself
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        RenderTrace.Line("pre-seek failed: " + ex.Message);
                    }
                }
            },
            TaskScheduler.Default);
        preSeek = started;
        return started;
    }

    /// <summary>The first bar a lane sounds on (the first note of its first clip, counted from 1), or null while the notes of the Pulse pass are not there.</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>The bar.</returns>
    public int? FirstNoteBar(string lane)
    {
        if (branches is null || layout.Lanes.FirstOrDefault(l => l.Name == lane)?.Clips.FirstOrDefault(c => c.Block is not null)?.Block is not { } block) return null;
        return branches.FirstNoteBar(text, block, Grid.BeatsPerBar);
    }

    /// <summary>The bar the first note of a block sounds on (through the note blocks that feed it), or null while the notes are not there.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bar.</returns>
    public int? FirstNoteBarOfBlock(string block) => branches?.FirstNoteBar(text, block, Grid.BeatsPerBar);

    /// <summary>The bar a song starts from when it is cued: the first bar where most lanes sound, rounded down to a phrase (<see cref="NoteStarts.CueBar"/>).</summary>
    /// <returns>The bar, 1 until the notes are there.</returns>
    public int CueBar() => NoteStarts.CueBar([.. layout.Lanes.Select(l => FirstNoteBar(l.Name))]);

    /// <summary>Gets the live scratch on the output of the set (the jog wheel of its deck).</summary>
    public JogScratch Jog { get; }

    /// <summary>Gets the quantize points.</summary>
    public LaunchGrid Grid { get; }

    /// <summary>Gets the voice of the set (its chain; the output plays it on a bar line).</summary>
    public FuseChainVoice Voice => voice;

    /// <summary>The sound of a clip as it is made (whether it waits, why it plays from a take), or null when it is not made yet.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>The sound.</returns>
    public ClipSound? SoundOf(string lane, string clip) => sounds.GetValueOrDefault(Key(lane, clip));

    /// <summary>The loudest sample of each side of the master since the last call (the master meter).</summary>
    /// <returns>The left and the right peak.</returns>
    public (int Left, int Right) TakePeaks() => mix.TakePeaks();

    /// <summary>How many times a lane of this set ran out of sound in its ring (a diagnostic: the set plays and a ring was empty).</summary>
    /// <returns>The count over all lanes.</returns>
    public long RingUnderruns() => mix.Rings.Sum(r => r?.Underruns ?? 0);

    /// <summary>One line for the demo log: per lane its gain target, the clip that plays and whether that clip still waits for its take.</summary>
    /// <returns>The text.</returns>
    public string LaneReport()
    {
        int[] peaks = mix.TakeLanePeaks();
        string head = $"(set at {voice.Position}, its line {probeLine}, clock {StudioAudioOutput.Shared.FramesPlayed}, on the output {output is not null}) ";
        return head + string.Join(' ', lanes.Values.Select(l =>
        {
            int at = layout.Lanes.ToList().FindIndex(x => x.Name == l.Name);
            int peak = at >= 0 && at < peaks.Length ? peaks[at] : 0;
            return LaneLine(l, peak);
        }));
    }

    private string LaneLine(Lane l, int peak)
    {
        string clip = Engine.PlayingOn(l.Name)?.Clip ?? "-";
        bool waiting = clip != "-" && Waits(l.Name, clip);
        string detail = string.Empty;
        if (clip != "-" && SoundOf(l.Name, clip) is { } cs)
        {
            FuseChainVoice now = l.Now?.Branch ?? cs.First;
            string where = now.Input is InstrumentInput ii ? $" at {ii.Instrument.Position}/{ii.Instrument.LengthFrames}" : string.Empty;
            detail = $" [{cs.Why}; lap {cs.Length}; {now.Input.GetType().Name}{where}; voice at {now.Position}]";
        }

        string swap = $" swap {l.Swap.Frame}{(l.Swap.Waiting ? $" armed {l.InSlot?.At}" : string.Empty)}{(l.Now is null ? " no-now" : string.Empty)}";
        return $"{l.Name}={(l.Gain.Target / (double)LaneGain.Unity):0.00}/{clip}{(waiting ? "(waits)" : string.Empty)} peak {peak}{swap}{detail}";
    }

    /// <summary>Gets the rate of the set (the song's).</summary>
    public int Rate => rate;

    /// <summary>The frame of the set that is heard now.</summary>
    /// <returns>The frame.</returns>
    public long Heard() => voice.Position;

    /// <summary>The first frame a start can still land on: every lane's ring has rendered up to its swap's frame, one chunk more is the margin.</summary>
    /// <returns>The frame.</returns>
    public long Horizon()
    {
        long most = 0;
        foreach (Lane l in lanes.Values) most = Math.Max(most, l.Swap.Frame);
        return most + FuseBranch.ChunkFrames;
    }

    /// <summary>Why a clip cannot play (its sound could not be made), or null.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>The reason.</returns>
    public string? WhyNot(string lane, string clip) => why.GetValueOrDefault(Key(lane, clip));

    /// <summary>Whether a clip plays a part silent until its take lands (Pulse, RENDER).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip.</param>
    /// <returns>True when it waits.</returns>
    public bool Waits(string lane, string clip) => sounds.TryGetValue(Key(lane, clip), out ClipSound? s) && s.Waits;

    /// <summary>
    /// Makes the sound of every clip, the quickest first (a take before a live branch); a clip is launchable as soon as its sound is there. A clip that cannot be
    /// made says why (<see cref="WhyNot"/>).
    /// </summary>
    /// <param name="progress">Told after every clip (the lane and the clip).</param>
    /// <returns>The work.</returns>
    public async Task PrepareAsync(Action<string, string>? progress = null)
    {
        if (branches is null) return;
        await branches.PrepareAsync(songPath, text).ConfigureAwait(true);
        foreach (PerformanceLane l in layout.Lanes)
        {
            foreach (PerformanceClip c in l.Clips)
            {
                if (disposed) return;
                await MakeAsync(l.Name, c).ConfigureAwait(true);
                progress?.Invoke(l.Name, c.Id);
            }
        }
    }

    /// <summary>Makes the clips that wait for a take again (Pulse: a take landed); each comes in at its next lap or launch.</summary>
    /// <returns>The work.</returns>
    public async Task RemakeWaitingAsync()
    {
        RemakeRequests++;
        foreach (PerformanceLane l in layout.Lanes)
        {
            foreach (PerformanceClip c in l.Clips)
            {
                if (!disposed && Waits(l.Name, c.Id)) await MakeAsync(l.Name, c).ConfigureAwait(true);
            }
        }
    }

    private async Task MakeAsync(string lane, PerformanceClip clip)
    {
        string key = Key(lane, clip.Id);
        if (clip.Block is not { } block)
        {
            why[key] = $"{clip.Label}: a pattern clip plays on the web only for now.";
            return;
        }

        if (branches is null) return;
        (ClipSound? sound, string message) = await branches.MakeAsync(songPath, text, block).ConfigureAwait(true);
        if (disposed)
        {
            sound?.Retire();
            return;
        }

        if (sound is null)
        {
            why[key] = message;
            return;
        }

        why.Remove(key);
        if (sounds.Remove(key, out ClipSound? old)) retiring.Add(old);   // let go of once no lane plays it
        sounds[key] = sound;
        Refresh(lanes[lane]);
    }

    /// <summary>
    /// Puts the set on the output: on the song's next bar line when a song plays on the grid (the clips land on its bar lines), else on its own grid a moment
    /// from now. False when no device could be opened.
    /// </summary>
    /// <returns>Whether it plays.</returns>
    public async Task<bool> StartAsync()
    {
        (int deviceRate, int outChannels) = StudioAudioOutput.Shared.ProbeFormat();
        if (outChannels != channels) return false;
        int device = deviceRate > 0 ? deviceRate : rate;
        outRate = device;
        voice.SetOutputRate(device);
        long line = 0, place = 0;
        bool onSong = StudioTransport.Running;
        for (int tries = 0; tries < 3; tries++)
        {
            long soon = StudioAudioOutput.Shared.FramesPlayed + (device / 5);
            line = onSong ? StudioTransport.NextBarLine(soon) : soon;
            place = onSong ? FuseChainHost.ToChain(StudioTransport.TakeFrameAt(line), rate, device) : 0;
            await Task.Run(() => voice.Prime(place)).ConfigureAwait(true);
            if (StudioAudioOutput.Shared.FramesPlayed < line - (device / 100)) break;
        }

        if (!onSong)
        {
            StudioTransport.Start(line, FuseChainHost.ToDevice(Grid.FramesPerBar, rate, device));   // bar 1 of the set on the mix clock
            ownGrid = true;
        }

        probeLine = line;
        probeFrame = StudioTransport.TakeFrameAt(line);
        return Play(new QuantizedStart(voice, line, channels));
    }

    /// <summary>
    /// Whether the song's transport set a new grid since the set started on it (a Fuse or Pulse play of the song began): the set should restart on it (H4).
    /// A grid that was forgotten (the song stopped) is not a new one: the set plays on.
    /// </summary>
    /// <returns>True when the grid was replaced.</returns>
    public bool GridReplaced() => heard is not null && !detached && StudioTransport.Running && StudioTransport.TakeFrameAt(probeLine) != probeFrame;

    /// <summary>
    /// H4 (owner, 2026-11-26: "Build play should restart a set, maybe"): a song play began, so the set starts again on the new transport. The clips that
    /// were heard come in again from their start on the song's first bar line that can still be had (bar 1 when the song has just started); the other lanes
    /// are silent from there. The tree is not made again: every lane gets the clip on one frame of the set (a hand-over), and the set's voice is put on the
    /// output again at that bar line. Without a grid (Build play has none) the set starts a grid of its own from now.
    /// </summary>
    /// <returns>False when no device could be opened.</returns>
    public async Task<bool> RestartAsync()
    {
        if (GridReplaced()) ownGrid = false;   // a song set the grid: the set follows it from now on
        IReadOnlyList<(string Lane, string Clip)> playing = Engine.PlayingClips();
        Unplug();   // the audio thread stops pulling: the lanes keep their frames
        (int deviceRate, _) = StudioAudioOutput.Shared.ProbeFormat();
        int device = deviceRate > 0 ? deviceRate : rate;
        bool onSong = StudioTransport.Running && !ownGrid;
        long soon = StudioAudioOutput.Shared.FramesPlayed + (device / 2);   // half a second: the rings are filled at the new place first
        long line = onSong ? StudioTransport.NextBarLine(soon) : soon;
        // a bar line of the set ahead of every lane, so each hand-over can still be had; the set's bar lines stay on the song's
        long at = Grid.Next(Horizon() + Grid.FramesPerBar, Quantize.Bar);
        foreach (Lane l in lanes.Values)
        {
            l.Next = null;
            l.NoLap = true;   // no lap of before (the branch it plays is kept in Now, so the other one comes in)
        }

        Engine.Restart(at, playing);
        await Task.Run(() => voice.Prime(at)).ConfigureAwait(true);   // every lane takes the branch that comes in on that very frame
        if (!onSong)
        {
            StudioTransport.Start(line, FuseChainHost.ToDevice(Grid.FramesPerBar, rate, device));
            ownGrid = true;
        }

        probeLine = line;
        probeFrame = StudioTransport.TakeFrameAt(line);
        return Play(new QuantizedStart(voice, line, channels));
    }

    /// <summary>Moves the set on (the UI timer, about 30 times a second): the lanes whose next branch came in, the next laps, the engine, the sounds let go of.</summary>
    /// <returns>The events heard since the last call.</returns>
    public IReadOnlyList<LaneEvent> Tick()
    {
        foreach (Lane l in lanes.Values) Refresh(l);   // Refresh first takes in a slot that came in (CameIn)

        IReadOnlyList<LaneEvent> events = Engine.Tick();
        for (int i = retiring.Count - 1; i >= 0; i--)
        {
            ClipSound old = retiring[i];
            if (lanes.Values.Any(l => Uses(l.Now, old) || Uses(l.InSlot, old))) continue;
            old.Retire();
            retiring.RemoveAt(i);
        }

        return events;
    }

    /// <summary>Gets the rate of the output the set plays on (0 before it started).</summary>
    public int DeviceRate => outRate;

    /// <summary>The names of the lanes of the set.</summary>
    public IReadOnlyList<string> LaneNames => [.. lanes.Keys];

    /// <summary>The frame of the mix clock the set started on (its bar 1), or 0 before it started.</summary>
    public long StartLine => probeLine;

    /// <summary>Sets the gain of one lane (0 to 1), a ramp of the audio thread (the transitions of the song decks set the lanes of both songs one by one).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="gain">The gain.</param>
    public void SetLaneGain(string lane, double gain)
    {
        if (lanes.TryGetValue(lane, out Lane? l)) l.Gain.Set(gain);
    }

    /// <summary>The frame of the mix clock a bar of this set starts on (bar 1 is the line the set started on), for a set that plays at its own speed too.</summary>
    /// <param name="bar">The bar, counted from 1.</param>
    /// <returns>The frame.</returns>
    public long LineOfBar(int bar) => probeLine + ((Math.Max(1, bar) - 1) * DeckClock.BarDeviceFrames(Grid.FramesPerBar, rate, outRate, speed));

    private double speed = 1;

    /// <summary>Gets the key lock of the deck (PF18, Z135).</summary>
    public KeyLock Lock { get; }

    /// <summary>Gets the output of the deck while it is heard (PF15/PF16: cue, up-fader, trim, channel meter), or null.</summary>
    public DeckOutput? Output => output;

    /// <summary>Gets how much faster than its own tempo the set plays now.</summary>
    public double Speed => speed;

    private bool keyLocked;

    /// <summary>Gets or sets whether the deck keeps its key when it plays at another speed (PF18).</summary>
    public bool KeyLocked
    {
        get => keyLocked;
        set
        {
            keyLocked = value;
            Lock.Ratio = value ? 1 / speed : 1;
        }
    }

    /// <summary>
    /// Changes the speed of a deck that plays on its own clock (PF18: the tempo fader, nudge): the resampler plays it faster or slower, nothing is rebuilt, and the key lock
    /// follows. A deck that follows the song transport keeps its speed.
    /// </summary>
    /// <param name="playSpeed">The new speed, 0.5 to 2.</param>
    public void SetSpeed(double playSpeed)
    {
        if (!detached || outRate <= 0 || !double.IsFinite(playSpeed)) return;
        speed = Math.Clamp(playSpeed, 0.5, 2);
        voice.SetOutputRate((int)Math.Round(outRate / speed));
        if (keyLocked) Lock.Ratio = 1 / speed;
    }

    private long songOffset;   // the frame of the song minus the frame of the deck: the cue bar, then every jump moves it

    /// <summary>Gets the frame of its song the deck plays now (the cue bar and the jumps counted in), for the waveform and the hot cues.</summary>
    public long SongFrame => Heard() + songOffset;

    /// <summary>Gets the bar of its song the deck plays now.</summary>
    public int SongBar => (int)(SongFrame / Math.Max(1, Grid.FramesPerBar)) + 1;

    /// <summary>
    /// PF19: jumps a deck that plays to a bar of its song, on its next bar line, without a gap: every lane that plays a clip gets that clip again from the
    /// target, on the branch it does not play now (a clip has two, for its laps). That branch is idle, so it is moved to the target on the pool first (a far
    /// seek is slow); the swap then happens on one frame, as a launch does. A hot cue, a beat jump, a loop and a roll all use it.
    /// </summary>
    /// <param name="songBar">The bar of the song to jump to.</param>
    /// <returns>The frame of the deck the jump lands on, or null when nothing plays.</returns>
    public async Task<long?> JumpAsync(int songBar)
    {
        long target = (Math.Max(1, songBar) - 1L) * Grid.FramesPerBar;
        List<(Lane Lane, string Clip, FuseChainVoice Branch)> jumps = [];
        foreach (Lane l in lanes.Values)
        {
            if (l.Now is not { Clip: { } clip, Branch: { } now } || Sound(l, clip) is not { } sound) continue;
            jumps.Add((l, clip, ReferenceEquals(now, sound.First) ? sound.Second : sound.First));
        }

        if (jumps.Count == 0) return null;
        Task before = preSeek ?? Task.CompletedTask;   // one seek at a time (two at once corrupt a live instrument)
        Task seek = before.ContinueWith(
            _ =>
            {
                foreach ((Lane Lane, string Clip, FuseChainVoice Branch) jump in jumps)
                {
                    if (disposed) return;
                    jump.Branch.SeekTo(ClipInput.PlacedOf(jump.Branch) + target);
                    jump.Branch.Ready();
                }
            },
            TaskScheduler.Default);
        preSeek = seek;
        await seek.ConfigureAwait(true);
        if (disposed) return null;
        long at = Grid.Next(Horizon(), Quantize.Bar);
        StartSkipFrames = target;   // the new slots read the song from the target (and their laps loop from it)
        songOffset = target - at;
        foreach ((Lane Lane, string Clip, FuseChainVoice Branch) jump in jumps)
        {
            jump.Lane.Next = new Planned(jump.Clip, at);
            if (!Refresh(jump.Lane)) jump.Lane.Next = null;   // its frame went by: that lane goes on as it was
        }

        return at;
    }

    // puts the set on the output through its deck output (cue, fader, trim, meter)
    private bool Play(QuantizedStart start)
    {
        heard = start;
        output = new DeckOutput(start, StudioAudioOutput.Shared.Cue, channels);
        if (StudioAudioOutput.Shared.Add(output)) return true;
        heard = null;
        output = null;
        return false;
    }

    private void Unplug()
    {
        if (output is { } o) StudioAudioOutput.Shared.Remove(o);
        output = null;
        heard = null;
    }

    /// <summary>
    /// Puts the set on the output from a frame of the mix clock without following the song transport (deck B of the song decks, PF9 and PF10): it plays <paramref name="playSpeed"/> times as fast as
    /// its own tempo (the voice is told a lower device rate, so the chain keeps its song and the resampler does the speed: no rebuild), and its clock is its own.
    /// </summary>
    /// <param name="line">The frame of the mix clock its bar 1 starts on.</param>
    /// <param name="playSpeed">How much faster than its own tempo it plays (the sync of the deck).</param>
    /// <returns>False when no device could be opened.</returns>
    public async Task<bool> StartOnLineAsync(long line, double playSpeed)
    {
        (int deviceRate, int outChannels) = StudioAudioOutput.Shared.ProbeFormat();
        if (outChannels != channels) return false;
        int device = deviceRate > 0 ? deviceRate : rate;
        outRate = device;
        Unplug();   // a deck that was previewed in the headphones (PF15) starts again on its line
        speed = Math.Clamp(playSpeed, 0.5, 2);
        if (keyLocked) Lock.Ratio = 1 / speed;
        System.Diagnostics.Stopwatch lap = System.Diagnostics.Stopwatch.StartNew();
        voice.SetOutputRate((int)Math.Round(device / speed));   // the chain renders as if the device were slower, so its frames go by that much faster
        long afterRate = lap.ElapsedMilliseconds;
        await Task.Run(() => voice.Prime(0)).ConfigureAwait(true);
        RenderTrace.Line($"B start: output rate {afterRate} ms, prime (awaited) {lap.ElapsedMilliseconds - afterRate} ms");
        detached = true;
        ownGrid = false;
        probeLine = line;
        probeFrame = 0;
        songOffset = StartSkipFrames;   // a cued song starts at its cue bar
        return Play(new QuantizedStart(voice, line, channels));
    }

    /// <summary>Sets the crossfader (0 only deck A, 1 only deck B); a lane on no deck stays at unity.</summary>
    /// <param name="place">The place.</param>
    public void SetCrossfade(double place)
    {
        (double a, double b) = LaneGain.Crossfade(place);
        foreach (Lane l in lanes.Values)
        {
            l.Gain.Set(layout.Decks.TryGetValue(l.Name, out char deck) ? deck == 'A' ? a : b : 1);
        }
    }

    /// <inheritdoc/>
    public bool IsReady(string lane, string clip) => sounds.ContainsKey(Key(lane, clip));

    /// <inheritdoc/>
    public long LengthOf(string lane, string clip) => sounds.TryGetValue(Key(lane, clip), out ClipSound? s) ? s.Length : 0;

    /// <inheritdoc/>
    public bool Start(string lane, string clip, long at)
    {
        if (!lanes.TryGetValue(lane, out Lane? l) || !sounds.ContainsKey(Key(lane, clip)) || at <= l.Swap.Frame) return false;
        l.Next = new Planned(clip, at);
        if (Refresh(l)) return true;
        l.Next = null;
        return false;
    }

    /// <inheritdoc/>
    public bool Stop(string lane, long at)
    {
        if (!lanes.TryGetValue(lane, out Lane? l) || at <= l.Swap.Frame) return false;
        l.Next = new Planned(null, at);
        if (Refresh(l)) return true;
        l.Next = null;
        return false;
    }

    /// <inheritdoc/>
    public void Withdraw(string lane)
    {
        if (!lanes.TryGetValue(lane, out Lane? l)) return;
        l.Next = null;
        Refresh(l);
    }

    // what the slot of a lane should hold: the earlier of the engine's next start or stop and the next lap of the loop clip that plays; false when the
    // engine's event could not be set (its frame went by)
    private bool Refresh(Lane l)
    {
        CameIn(l);
        long frame = l.Swap.Frame;
        Slot? lap = NextLap(l, frame);
        Planned? next = l.Next is { } n && n.At > frame ? n : null;
        bool engineFirst = next is { } p && (lap is null || p.At <= lap.At);
        Slot? want = engineFirst ? Make(l, next!) : lap;
        if (want is null)
        {
            if (l.InSlot is null) return !engineFirst;
            if (l.Swap.TakeBack() is null && CameIn(l)) return !engineFirst;   // nothing to take back: it came in just now, so it plays and is kept
            l.InSlot = null;   // H7: what waited in the slot is taken back and nothing comes in (the clip's branch stays the clip's, it is not retired here)
            return !engineFirst;
        }

        if (l.InSlot is { } held && held.At == want.At && held.Clip == want.Clip && ReferenceEquals(held.Sound, want.Sound)) return true;
        // only now the wrapper is made: Refresh runs on every tick, and a chain's buffers are not small
        Slot made = want with { Wrapper = want.Clip is null ? Silent() : new FuseChainVoice(new ClipInput(want.Branch!, want.At, want.Length, StartSkipFrames), []) };
        if (!l.Swap.ComeIn(made.Wrapper!, made.At)) return !engineFirst;   // a lap that went by leaves the lane silent after it (the log says so)
        l.InSlot = made;
        return true;
    }

    // a slot that came in becomes what the lane plays. The audio thread takes a slot in on its frame; until this runs, the lane still holds it in InSlot.
    // Every Refresh starts here: it used to run after the check, so a slot that came in between them was dropped (InSlot and Now both null), and a sound
    // made again in Pulse was then retired under the clip that played it: the lane, and with every lane the whole deck, froze silent (the DJ check, 5 of 25 runs).
    private static bool CameIn(Lane l)
    {
        if (l.InSlot is not { Wrapper: { } wrapper } slot || !ReferenceEquals(l.Swap.Current, wrapper)) return false;
        l.Now = slot;   // it came in: its lap (or its silence) plays
        l.NoLap = false;
        l.InSlot = null;
        if (l.Next is { } n && n.At == slot.At) l.Next = null;
        return true;
    }

    // the next lap of the loop clip a lane plays: the other branch from its start, on the frame its lap ends; the sound that is made now (a clip made again
    // in Pulse comes in on its next lap)
    private Slot? NextLap(Lane l, long frame)
    {
        if (l.NoLap || l.Mode != LaneMode.Loop || l.Now is not { Clip: { } clip, Sound: { } playing } now || Sound(l, clip) is not { } sound) return null;
        long end = now.At + now.Length;
        if (end <= frame) return null;
        FuseChainVoice branch = ReferenceEquals(now.Branch, sound.First) ? sound.Second : sound.First;
        return new Slot(clip, end, null, branch, sound, LapOf(sound));
    }

    // an engine event: a clip from its start (the branch the lane does not play now), or silence
    private Slot? Make(Lane l, Planned p)
    {
        if (p.Clip is null) return new Slot(null, p.At, null, null, null, 0);
        if (Sound(l, p.Clip) is not { } sound) return null;
        FuseChainVoice branch = ReferenceEquals(l.Now?.Branch, sound.First) ? sound.Second : sound.First;
        long length = l.Mode == LaneMode.Momentary ? long.MaxValue / 8 : LapOf(sound);   // a held pad plays until it is let go
        return new Slot(p.Clip, p.At, null, branch, sound, length);
    }

    // the frames of one lap: the clip's own length less what the cue of the deck skips (at least one bar)
    private long LapOf(ClipSound sound) => Math.Max(Grid.FramesPerBar, sound.Length - StartSkipFrames);

    private ClipSound? Sound(Lane l, string? clip) => clip is not null && sounds.TryGetValue(Key(l.Name, clip), out ClipSound? s) ? s : null;

    private static bool Uses(Slot? slot, ClipSound sound) => slot is not null && ReferenceEquals(slot.Sound, sound);

    private static string Key(string lane, string clip) => lane + "\t" + clip;

    private FuseChainVoice Silent() => new(new SilenceInput(rate, channels), []);

    /// <summary>Leave: the set goes off the output and lets go of every take, the background builds stop.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Unplug();
        voice.RetireAll();
        foreach (ClipSound s in sounds.Values.Concat(retiring)) s.Retire();
        sounds.Clear();
        retiring.Clear();
        branches?.Cancel();
        if (ownGrid) StudioTransport.Stop();
    }

    private sealed class Lane(string name, LaneMode mode, SwapInput swap, LaneGain gain)
    {
        public string Name => name;

        public LaneMode Mode => mode;

        public SwapInput Swap => swap;

        public LaneGain Gain => gain;

        public Slot? Now { get; set; }

        public Slot? InSlot { get; set; }

        public Planned? Next { get; set; }

        public bool NoLap { get; set; }   // a restart: the lap of before does not come in
    }

    private sealed record Planned(string? Clip, long At);

    private sealed record Slot(string? Clip, long At, FuseChainVoice? Wrapper, FuseChainVoice? Branch, ClipSound? Sound, long Length);
}
