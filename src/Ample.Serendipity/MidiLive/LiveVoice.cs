using System.Diagnostics;
using Ample.Audio.Live;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// A live sound as a voice of the output: the instrument, and the chain it is heard through (its effects up to the master, or the instrument alone). The chain is the
/// live graph of a song (<see cref="FuseChainVoice"/>) at the rate of the song, with the resampler to the device at its end. A new chain comes in while notes sound: the
/// old one rings out without them. While nothing sounds and nothing rings, nothing is worked out. The output keeps small buffers for these voices
/// (<see cref="AudioMix.OnlyLive"/>).
/// </summary>
internal sealed class LiveVoice : IAudioVoice, ILiveInstrument, IDisposable
{
    private const double LongestTail = 10;   // the seconds a sound that was replaced may ring out
    private const double Still = 1;   // the seconds of silence after which the chain rests
    private const float Silent = 1e-6f;   // -120 dB
    private const int Most = 8192;
    private const double CutSeconds = 0.015, OpenSeconds = 0.002;   // silence at once, without a click; a new note comes in at once

    private readonly LiveEngine engine;
    private readonly LiveHub hub;
    private readonly int deviceRate;
    private readonly float[] scratch = new float[Most * 2], tail = new float[Most * 2];
    private Chain chain;
    private Chain? next;   // a chain that waits for the audio thread
    private Chain? ringing;   // the one before, without the instrument
    private readonly KeysGain volume;
    private long quiet;
    private long left;
    private volatile bool leaves;
    private volatile bool idle;   // the last buffer was not worked out
    private volatile bool ended;
    private volatile bool cut;   // silence was asked for: nothing is heard until the next note
    private float gate = 1;
    private int wayAsked;   // the number of the chain that was asked for last; 0: nothing comes after the instrument
    private int wayHeard;
    private int wayLost;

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
        FuseChainVoice first = new FuseChainVoice(new LiveTap(hub, null, () => alone.Ended, 0), []);
        first.SetOutputRate(deviceRate);
        chain = new Chain(first, alone, deviceRate / (double)hub.Rate);
    }

    /// <summary>Gets the SoundFont it plays, or null for another sound.</summary>
    public LiveSoundFont? Font => engine as LiveSoundFont;

    /// <summary>Gets the kit it plays, or null for another sound.</summary>
    public LiveKit? Kit => engine as LiveKit ?? (engine as LivePads)?.Kit;

    /// <summary>Plays the same drum block with other values from the next hit on (not on the audio thread).</summary>
    /// <param name="next">The sound as it is made from the block now.</param>
    /// <returns>False when that is another kind of sound: this one plays on as it was.</returns>
    public bool Become(LiveEngine next) => (engine, next) switch
    {
        (LiveKit now, LiveKit made) => now.Become(made),
        (LivePads now, LivePads made) => now.Become(made),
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
            return Volatile.Read(ref wayHeard) == asked ? LiveStage.Ready : Volatile.Read(ref wayLost) == asked ? LiveStage.NoEffects : LiveStage.Playable;
        }
    }

    /// <summary>Another chain is going to be made.</summary>
    /// <returns>Its number.</returns>
    public int AskWay() => Interlocked.Increment(ref wayAsked);

    /// <summary>Whether no other chain was asked for after one.</summary>
    /// <param name="way">Its number.</param>
    /// <returns>True for the last one.</returns>
    public bool IsLastWay(int way) => Volatile.Read(ref wayAsked) == way;

    /// <summary>A chain could not be made; the one before it stays.</summary>
    /// <param name="way">Its number.</param>
    public void LoseWay(int way) => Volatile.Write(ref wayLost, way);

    /// <summary>Hears the instrument through another chain from the next buffer on (off the audio thread).</summary>
    /// <param name="tree">The chain, made with the taps of <paramref name="use"/>.</param>
    /// <param name="use">What tells the taps that the chain is not used any more.</param>
    /// <param name="way">Its number (<see cref="AskWay"/>).</param>
    public void Through(FuseChainVoice tree, LiveUse use, int way)
    {
        tree.SetOutputRate(deviceRate);
        Volatile.Write(ref next, new Chain(tree, use, deviceRate / (double)hub.Rate, way));
    }

    /// <summary>It leaves the mix when its last note has rung out.</summary>
    public void Leave() => leaves = true;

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

        if (!leaves) return true;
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
    public void Dispose() => (engine as IDisposable)?.Dispose();

    private void Play(Span<float> interleaved, int frames)
    {
        if (Volatile.Read(ref next) is not null && Interlocked.Exchange(ref next, null) is { } fresh)
        {
            chain.Use.Ended = true;   // it gets silence from here on and rings out beside the new one
            ringing = chain;
            fresh.After(chain);
            Volatile.Write(ref chain, fresh);
            Volatile.Write(ref wayHeard, fresh.Way);
            quiet = 0;
        }

        idle = quiet >= Still * deviceRate && !engine.Busy;   // nothing sounds, nothing rings, no key waits
        if (idle)
        {
            volume.Rest();
            gate = cut ? 0 : 1;
            return;
        }

        engine.Begin(Stopwatch.GetTimestamp(), frames * (double)hub.Rate / deviceRate);
        Span<float> s = scratch.AsSpan(0, frames * 2);
        s.Clear();
        chain.Render(s, frames);
        if (ringing is { } old)
        {
            Span<float> t = tail.AsSpan(0, frames * 2);
            t.Clear();
            old.Voice.Render(t, frames);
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

        public FuseChainVoice Voice { get; } = voice;

        public LiveUse Use { get; } = use;

        // the frames of the output this chain waits for: what the one before has read already and still has to give (the look-ahead of its effects and of the resampler
        // before the output). Both at once was twice the level for a moment, at every change of an effect under a held key
        private int wait;

        // of the output, read here once: it is not for the audio thread
        private readonly int ahead = (int)Math.Ceiling(voice.TreeLatencyFrames * ratio);

        public void After(Chain before) => wait = before.wait > 0 ? before.wait : before.ahead;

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
