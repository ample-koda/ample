using System.Diagnostics;
using Ample.Audio.Live;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// A live sound as a voice of the output: the instrument, and the chain it is heard through (its effects up to the master, or the instrument alone). The chain is the
/// live graph of a song (<see cref="FuseChainVoice"/>) at the rate of the song, with the resampler to the device at its end. A new chain comes in while notes sound: the
/// old one rings out without them. While nothing sounds and nothing rings, nothing is worked out. The output keeps small buffers for these voices
/// (<see cref="AudioMix.OnlyLive"/>).
/// <para>
/// A chain with a block that is measured on the song (a normalize) can have quite another level than the one before it. It waits beside the others (<c>later</c>) until no
/// note sounds; under a note that goes on for seconds it fades in.
/// </para>
/// </summary>
internal sealed class LiveVoice : IAudioVoice, ILiveInstrument, IDisposable
{
    private const double LongestTail = 10;   // the seconds a sound that was replaced may ring out
    private const double Still = 1;   // the seconds of silence after which the chain rests
    private const float Silent = 1e-6f;   // -120 dB
    private const int Most = 8192;
    private const int FarthestTap = 16384;   // frames: more than the look-ahead a branch reads at its start, well inside the ring of the hub
    private const double CutSeconds = 0.015, OpenSeconds = 0.002, MostWait = 3, FadeSeconds = 0.5;   // silence at once, without a click; a new note comes in at once

    private readonly LiveEngine engine;
    private readonly LiveHub hub;
    private readonly int deviceRate;
    private readonly float[] scratch = new float[Most * 2], tail = new float[Most * 2];
    private Chain chain;
    private Chain? next;   // a chain that waits for the audio thread
    private Chain? later;   // one with a measured block, after one without: it waits for a rest
    private Chain? fading;   // the one before, with the instrument, until the new one is there
    private Ample.Audio.Streaming.IFloatStreamingEffect? stand;   // the ceiling of the instrument alone
    private int faded;   // the frames of that fade, below 0 while both wait
    private long waited;   // the frames `later` waited under a note
    private CancellationTokenSource wayStop = new();
    private Chain? ringing;   // the one before, without the instrument
    private readonly KeysGain volume;
    private long quiet;
    private long left;
    private volatile bool leaves;
    private int held;   // the keys that are down on it
    private volatile bool idle;   // the last buffer was not worked out
    private volatile bool ended;
    private volatile bool cut;   // silence was asked for: nothing is heard until the next note
    private float gate = 1;
    private int wayAsked;   // the number of the chain that was asked for last; 0: nothing comes after the instrument
    private int wayHeard;
    private int wayLost;
    private int wayKept;
    private int wayGiven;
    private LiveUse? newest;   // of the chain that was given last
    private Ample.Audio.Streaming.NormalizeGuard guard = new();

    /// <summary>Initializes a new instance of the <see cref="LiveVoice"/> class: the instrument alone.</summary>
    /// <param name="engine">The instrument.</param>
    /// <param name="deviceRate">The rate of the output.</param>
    /// <param name="channels">The channels of the output.</param>
    /// <param name="name">The name in the mix.</param>
    /// <param name="withSends">Whether the song reads the sends of a SoundFont.</param>
    /// <param name="level">The volume it plays at; null for the keys volume.</param>
    public LiveVoice(LiveEngine engine, int deviceRate, int channels, string name, bool withSends = false, StudioLevel? level = null)
    {
        this.engine = engine;
        this.deviceRate = deviceRate;
        Name = name;
        Channels = Math.Max(1, channels);
        volume = new KeysGain(deviceRate, level);
        hub = new LiveHub(engine, withSends);
        LiveUse alone = new();
        FuseChainVoice first = new FuseChainVoice(new LiveTap(hub, null, () => alone.Ended, 0, alone), []);
        first.SetOutputRate(deviceRate);
        chain = new Chain(first, alone, deviceRate / (double)hub.Rate);
    }

    /// <summary>Gets the SoundFont it plays, or null for another sound.</summary>
    public LiveSoundFont? Font => engine as LiveSoundFont;

    /// <summary>Gets the kit it plays, or null for another sound.</summary>
    public LiveKit? Kit => engine as LiveKit ?? (engine as LivePads)?.Kit;

    /// <summary>Plays the same block with other values: a kit from the next hit on, an instrument whose notes can go on in the new values (not on the audio thread).</summary>
    /// <param name="next">The sound as it is made from the block now.</param>
    /// <returns>False when that is another kind of sound: this one plays on as it was.</returns>
    public bool Become(LiveEngine next) => (engine, next) switch
    {
        (LiveKit now, LiveKit made) => now.Become(made),
        (LivePads now, LivePads made) => now.Become(made),
        (LiveTwin now, LiveTwin made) => now.Become(made),
        (LiveTakes now, LiveTakes made) => now.Become(made),
        _ => false,
    };

    /// <summary>Whether <see cref="Become"/> can take a sound. For an instrument that can take a while the first time, so it is asked once before a lock is taken.</summary>
    /// <param name="next">The sound as it is made from the block now.</param>
    /// <returns>True when it can.</returns>
    public bool CanBecome(LiveEngine next) => (engine, next) switch
    {
        (LiveTwin now, LiveTwin made) => now.CanBecome(made),
        (LiveTakes now, LiveTakes made) => now.CanBecome(made),
        (LiveKit, LiveKit) or (LivePads, LivePads) => true,
        _ => false,
    };

    /// <inheritdoc/>
    public string Name { get; }

    /// <summary>Gets the channels of the output it was made for.</summary>
    public int Channels { get; }

    /// <summary>Gets the rate of the output it was made for.</summary>
    public int DeviceRate => deviceRate;

    /// <summary>Gets the sound the chains read.</summary>
    public LiveHub Hub => hub;

    /// <summary>Gets a value indicating whether it rang out after <see cref="Leave"/>.</summary>
    public bool Ended => ended;

    /// <summary>Gets a value indicating whether nothing sounds, nothing rings and no key waits: it stays in the mix, but a pause of the program is not heard (any thread).</summary>
    public bool Idle => idle;

    /// <summary>Gets the notes that sound.</summary>
    public int Sounding => engine.Sounding;

    /// <summary>Gets the delay in milliseconds after the instrument's own frame: the look-ahead of its effects and of the resampler, and what a plugin renders ahead.</summary>
    public double DelayMs => (Volatile.Read(ref chain).Voice.TreeLatencyFrames + engine.DelayFrames) * 1000.0 / hub.Rate;

    /// <summary>Gets a value indicating whether the keys are heard in the song now.</summary>
    public bool InSong => engine.InSong;

    /// <summary>Gets the chain that is heard, for a value that moves with the song.</summary>
    public FuseChainVoice Heard => (Volatile.Read(ref next) ?? Volatile.Read(ref chain)).Voice;

    /// <summary>
    /// Gets how far it is: a new voice is heard alone, without the effects, the gains and the mixer of the song. It is ready when the audio thread plays the chain that
    /// was asked for last (<see cref="AskWay"/>), not one before it.
    /// </summary>
    public LiveStage Stage
    {
        get
        {
            if (!engine.IsReady) return engine.HasFailed ? LiveStage.Failed : LiveStage.Preparing;
            int asked = Volatile.Read(ref wayAsked);
            return Volatile.Read(ref wayHeard) == asked ? LiveStage.Ready : Volatile.Read(ref wayLost) == asked ? LiveStage.NoEffects
                : Volatile.Read(ref wayKept) == asked ? LiveStage.Ready : LiveStage.Playable;
        }
    }

    /// <summary>Another chain is going to be made.</summary>
    /// <returns>Its number.</returns>
    public int AskWay()
    {
        StopWay(new CancellationTokenSource());
        return Interlocked.Increment(ref wayAsked);
    }

    /// <summary>Gets what ends the making of the chain that was asked for last: another one that is asked, or the end of this sound.</summary>
    public CancellationToken WayStop => Volatile.Read(ref wayStop).Token;

    /// <summary>Ends the making of the chain that was asked for last; what is heard stays.</summary>
    public void EndWay() => StopWay(new CancellationTokenSource());

    // not disposed: a build that started on it may still read its token
    // fire-and-forget-ok: a build that ends says so itself; beside this thread, which can hold the gate
    private void StopWay(CancellationTokenSource next) => _ = Interlocked.Exchange(ref wayStop, next).CancelAsync();

    /// <summary>Whether no other chain was asked for after one.</summary>
    /// <param name="way">Its number.</param>
    /// <returns>True for the last one.</returns>
    public bool IsLastWay(int way) => Volatile.Read(ref wayAsked) == way;

    /// <summary>A chain could not be made; the one before it stays.</summary>
    /// <param name="way">Its number.</param>
    public void LoseWay(int way) => Volatile.Write(ref wayLost, way);

    /// <summary>The chain that is heard stays until the one that was asked for is measured: the keys have their effects meanwhile.</summary>
    /// <param name="way">Its number.</param>
    public void KeepWay(int way) => Volatile.Write(ref wayKept, way);

    /// <summary>Hears the instrument through another chain from the next buffer on (off the audio thread).</summary>
    /// <param name="tree">The chain, made with the taps of <paramref name="use"/>.</param>
    /// <param name="use">What tells the taps that the chain is not used any more.</param>
    /// <param name="way">Its number (<see cref="AskWay"/>).</param>
    /// <param name="measured">Whether a block that is measured on the song is in it.</param>
    /// <param name="waits">Whether it waits for a rest.</param>
    public void Through(FuseChainVoice tree, LiveUse use, int way, bool measured = false, bool waits = false)
    {
        Volatile.Write(ref newest, use);
        Volatile.Write(ref wayGiven, way);
        tree.SetOutputRate(deviceRate);
        Chain made = new(tree, use, deviceRate / (double)hub.Rate, way) { Measured = measured };
        Volatile.Write(ref later, waits ? made : null);   // one that waited is older than this one
        if (!waits) Volatile.Write(ref next, made);
    }

    /// <summary>
    /// The instrument alone gives nothing louder than a level: until its first chain is heard, which can wait for a build, and when that one cannot be made. The song has a
    /// normalize after it, which can take it far down. Before the voice is in the output.
    /// </summary>
    /// <param name="most">The level, 1 for full scale.</param>
    public void HoldAlone(double most) => stand = Ample.Audio.Streaming.StreamingEffects.NormalizeStandIn(most, 2);

    // the sound of a chain, or of the instrument alone under its ceiling (the audio thread)
    private void Render(Chain of, Span<float> stereo, int frames, bool rings = false)
    {
        if (rings) of.Voice.Render(stereo, frames);
        else of.Render(stereo, frames);
        if (of.Way == 0) stand?.ProcessFloat(stereo, frames, -1);
    }

    /// <summary>Gets the guard of the chains that are measured on the instrument as it is now.</summary>
    public Ample.Audio.Streaming.NormalizeGuard Guard => Volatile.Read(ref guard);

    /// <summary>The instrument changes and the chain stays: its normalizes give nothing louder than what they were measured on, until one is there that is measured again.</summary>
    /// <returns>The guard that is held now.</returns>
    public Ample.Audio.Streaming.NormalizeGuard HoldLevel()
    {
        Ample.Audio.Streaming.NormalizeGuard before = Interlocked.Exchange(ref guard, new Ample.Audio.Streaming.NormalizeGuard());
        before.Hold();
        return before;
    }

    /// <summary>The instrument did not change after all. Before a chain is asked for: it would have the guard that goes.</summary>
    /// <param name="before">What <see cref="HoldLevel"/> gave.</param>
    public void LetLevelGo(Ample.Audio.Streaming.NormalizeGuard before)
    {
        ArgumentNullException.ThrowIfNull(before);
        before.Turn(Guard.Turned);
        before.Release();
        Volatile.Write(ref guard, before);
    }

    /// <summary>Gets a value indicating whether a block that is measured on the song is in the chain that is heard, or in the one that comes in now.</summary>
    public bool HearsMeasured => (Volatile.Read(ref next) ?? Volatile.Read(ref chain)).Measured;

    /// <summary>Whether a chain is still on its way: it was given, no other one after it, and the audio thread has not taken it.</summary>
    /// <param name="use">The use it was given with.</param>
    /// <returns>True while it is.</returns>
    public bool Waits(LiveUse use) => ReferenceEquals(Volatile.Read(ref newest), use) && !Hears(use);

    /// <summary>Whether a chain is the one that is heard.</summary>
    /// <param name="use">The use it was given with.</param>
    /// <returns>True when it is.</returns>
    public bool Hears(LiveUse use) => ReferenceEquals(Volatile.Read(ref chain).Use, use);

    /// <summary>Gets a value indicating whether a chain of the song was heard.</summary>
    public bool HeardWay => Volatile.Read(ref wayHeard) > 0;

    /// <summary>Whether a chain of a way was given: what fails after that leaves this one.</summary>
    /// <param name="way">Its number.</param>
    /// <returns>True when it was.</returns>
    public bool WasGiven(int way) => Volatile.Read(ref wayGiven) == way;

    /// <summary>Gets or sets the device it was added to (<see cref="StudioAudioOutput.Current"/>).</summary>
    internal object? On { get; set; }

    /// <summary>Gets how many keys are down on it (any thread).</summary>
    public int Held => Volatile.Read(ref held);

    /// <summary>A key went down on it: it stays until that key is up.</summary>
    public void Hold() => Interlocked.Increment(ref held);

    /// <summary>A key it held is up.</summary>
    public void LetKeyGo() => Interlocked.Decrement(ref held);

    /// <summary>It leaves the mix when its last key is up and its last note has rung out.</summary>
    public void Leave()
    {
        leaves = true;
        EndWay();
    }

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        if (ended) return false;
        for (int done = 0; done < frames;)
        {
            int count = Math.Min(Most, frames - done);
            Play(interleaved.Slice(done * Channels, count * Channels), count);
            done += count;
        }

        if (!leaves || Held > 0) return true;
        left += frames;
        ended = (cut && gate == 0) || quiet >= Still * deviceRate / 4 || left > LongestTail * deviceRate;
        return !ended;
    }

    /// <inheritdoc/>
    public void NoteOn(int channel, int pitch, int velocity, long ticks)
    {
        cut = false;
        engine.NoteOn(channel, pitch, velocity, ticks);
    }

    /// <inheritdoc/>
    public void NoteOff(int channel, int pitch, long ticks) => engine.NoteOff(channel, pitch, ticks);

    /// <inheritdoc/>
    public void Bend(int channel, double semitones) => engine.Bend(channel, semitones, Stopwatch.GetTimestamp());

    /// <inheritdoc/>
    public void Control(int channel, int controller, int value) => engine.Control(channel, controller, value, Stopwatch.GetTimestamp());

    /// <inheritdoc/>
    public void Pressure(int channel, int pitch, int value) => engine.Press(channel, pitch, value, Stopwatch.GetTimestamp());

    /// <inheritdoc/>
    public void AllNotesOff() => engine.AllOff(Stopwatch.GetTimestamp());

    /// <inheritdoc/>
    public void AllSoundOff()
    {
        AllNotesOff();
        cut = true;
    }

    /// <summary>Sets what pressure does.</summary>
    /// <param name="mode">What.</param>
    public void UsePressure(LivePressure mode) => engine.Pressure = mode;

    /// <summary>Tells who hears the strokes of a roll (<see cref="LiveEngine.Struck"/>, on the audio thread).</summary>
    /// <param name="struck">Gets the channel, the pitch, the velocity and the moment.</param>
    public void TellStrokes(Action<int, int, int, long> struck) => engine.Struck = struck;

    /// <summary>Sets the time between two strokes of a roll.</summary>
    /// <param name="seconds">The seconds.</param>
    public void RollEvery(double seconds) => engine.RollEvery(seconds);

    /// <inheritdoc/>
    public void Dispose()
    {
        EndWay();
        (engine as IDisposable)?.Dispose();
    }

    // the chain of this buffer
    private void Turn(int frames)
    {
        if (fading is not null) return;   // one at a time
        if (Volatile.Read(ref next) is not null && Interlocked.Exchange(ref next, null) is { } fresh) Join(fresh);
        if (Volatile.Read(ref later) is not { } waiting)
        {
            waited = 0;
            return;
        }

        // a measured chain is heard already: the new one fades in at once, also under a note. The step is small as a rule. It is large when the gain of before was held down
        // (NormalizeGuard), and then the note is moving anyway: somebody turned a knob
        bool under = engine.NoteSounds;
        if (under && !chain.Measured && (waited += frames) < MostWait * deviceRate) return;
        if (!ReferenceEquals(Interlocked.CompareExchange(ref later, null, waiting), waiting)) return;   // another one came: the next buffer looks at it
        waited = 0;
        if (under) FadeTo(waiting);
        else Join(waiting);
    }

    private void Join(Chain fresh)
    {
        chain.Use.Ended = true;   // it gets silence from here on and rings out beside the new one
        ringing = chain;
        fresh.After(chain);
        Take(fresh);
    }

    // both hear the whole instrument for a while, the same frames. The sound of the chains is faded, not what goes into them: half of it into a distortion is not half
    // of its sound. The tail of the old one goes with it
    private void FadeTo(Chain fresh)
    {
        fading = chain;
        fresh.Beside(chain);
        faded = -fresh.Waits;
        Take(fresh);
    }

    private void EndFade()
    {
        if (fading is not { } old) return;
        old.Use.Ended = true;
        fading = null;
    }

    // the new chain is in the buffer; the one before goes as it comes. Squared: a normalize can be 30 dB, and in a straight line most of that is in the first moment
    private void Fade(Chain old, Span<float> stereo, int frames)
    {
        Span<float> t = tail.AsSpan(0, frames * 2);
        t.Clear();
        Render(old, t, frames);
        int all = (int)(FadeSeconds * deviceRate);
        for (int i = 0; i < frames; i++, faded++)
        {
            float line = Math.Clamp(faded / (float)all, 0, 1), part = line * line;
            stereo[i * 2] = (stereo[i * 2] * part) + (t[i * 2] * (1 - part));
            stereo[(i * 2) + 1] = (stereo[(i * 2) + 1] * part) + (t[(i * 2) + 1] * (1 - part));
        }

        if (faded >= all) EndFade();
    }

    private void Take(Chain fresh)
    {
        Volatile.Write(ref chain, fresh);
        Volatile.Write(ref wayHeard, fresh.Way);
        quiet = 0;
    }

    private void Play(Span<float> interleaved, int frames)
    {
        Turn(frames);

        idle = quiet >= Still * deviceRate && !engine.Busy;   // nothing sounds, nothing rings, no key waits
        if (idle)
        {
            EndFade();
            volume.Rest();
            gate = cut ? 0 : 1;
            return;
        }

        engine.Begin(Stopwatch.GetTimestamp(), frames * (double)hub.Rate / deviceRate);
        Span<float> s = scratch.AsSpan(0, frames * 2);
        s.Clear();
        Render(chain, s, frames);
        if (fading is { } before) Fade(before, s, frames);
        if (ringing is { } old)
        {
            Span<float> t = tail.AsSpan(0, frames * 2);
            t.Clear();
            Render(old, t, frames, rings: true);
            for (int i = 0; i < t.Length; i++) s[i] += t[i];
            old.Quiet = Loudest(t) > Silent ? 0 : old.Quiet + frames;
            old.Left += frames;
            if (old.Quiet > Still * deviceRate || old.Left > LongestTail * deviceRate) ringing = null;
        }

        quiet = Loudest(s) > Silent || engine.Busy ? 0 : quiet + frames;
        volume.Apply(s, 2);
        Gate(s);
        for (int i = 0; i < frames; i++)
        {
            if (Channels == 1)
            {
                interleaved[i] += (s[i * 2] + s[(i * 2) + 1]) * 0.5f;
                continue;
            }

            interleaved[i * Channels] += s[i * 2];
            interleaved[(i * Channels) + 1] += s[(i * 2) + 1];
        }
    }

    // the fade of silence at once, and back for the next note
    private void Gate(Span<float> stereo)
    {
        float to = cut ? 0 : 1;
        if (gate == to && to == 1) return;
        float step = (float)(1 / ((cut ? CutSeconds : OpenSeconds) * deviceRate));
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            gate = to > gate ? Math.Min(to, gate + step) : Math.Max(to, gate - step);
            stereo[i] *= gate;
            stereo[i + 1] *= gate;
        }
    }

    private static float Loudest(Span<float> samples)
    {
        float most = 0;
        foreach (float s in samples) most = Math.Max(most, Math.Abs(s));
        return most;
    }

    /// <summary>Tells the taps of one chain whether it is still the one that hears the instrument.</summary>
    internal sealed class LiveUse
    {
        private volatile bool ended;
        private long first = -1;

        /// <summary>Gets or sets how many frames before the newest one its taps begin.</summary>
        public long Behind { get; set; }

        /// <summary>The frame its taps begin at: the first one that reads decides it, so the branches of the chain hear the same moment (the audio thread).</summary>
        /// <param name="made">The frames the instrument has made.</param>
        /// <returns>The frame.</returns>
        public long Begin(long made)
        {
            if (first < 0) first = Math.Max(0, made - Behind);
            return made - first <= FarthestTap ? first : made;   // a branch that is read for the first time much later begins where the sound is
        }

        /// <summary>Gets or sets a value indicating whether another chain hears the instrument now.</summary>
        public bool Ended
        {
            get => ended;
            set => ended = value;
        }
    }

    private sealed class Chain(FuseChainVoice voice, LiveUse use, double ratio, int way = 0)
    {
        public int Way { get; } = way;

        // a block that is measured on the song is in it
        public bool Measured { get; init; }

        public FuseChainVoice Voice { get; } = voice;

        public LiveUse Use { get; } = use;

        // the frames of the output this chain waits for: what the one before has read already and still has to give (the look-ahead of its effects and of the resampler
        // before the output). Both at once was twice the level for a moment, at every change of an effect under a held key
        private int wait;

        // both read here once: they are not for the audio thread. Of the song, and of the output
        private readonly int lag = voice.TreeLatencyFrames;
        private readonly int ahead = (int)Math.Ceiling(voice.TreeLatencyFrames * ratio);

        public void After(Chain before) => wait = before.wait > 0 ? before.wait : before.ahead;

        // the one before reads on: this one begins with the frame that one gives now, not with the one it reads
        public void Beside(Chain before) => (wait, Use.Behind) = before.wait > 0 ? (before.wait, 0) : (0, before.lag);

        public int Waits => wait;

        public void Render(Span<float> stereo, int frames)
        {
            int rest = Math.Min(wait, frames);
            wait -= rest;
            if (rest < frames) Voice.Render(stereo[(rest * 2)..(frames * 2)], frames - rest);
        }

        public long Quiet { get; set; }

        public long Left { get; set; }
    }
}
