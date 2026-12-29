namespace Ample.Serendipity.Playback;

/// <summary>
/// The mix of the voices that play (the audio thread's half of <see cref="StudioAudioOutput"/>), without a device so it can be tested. The list of voices is an
/// array that is replaced as a whole when a voice comes or goes (on the UI thread), so the audio thread reads it without a lock. A voice that says it has
/// ended is skipped from then on and taken out at the next change of the list. The sum is held under full scale (the safety stage) and its peak is kept.
/// </summary>
public sealed class AudioMix
{
    private readonly object gate = new();
    private Entry[] entries = [];
    private float peak;
    private float peakLeft;
    private float peakRight;
    private long frames;
    private readonly MidiLive.SongSpeed song;

    /// <summary>Initializes a new instance of the <see cref="AudioMix"/> class.</summary>
    /// <param name="sampleRate">The rate of the output.</param>
    /// <param name="channels">The channels of the output.</param>
    /// <param name="startFrame">The frame of the audio clock it starts at (the output carries its clock over a close and an open, so a start frame that was
    /// computed on the clock before still means the same moment).</param>
    /// <param name="song">The speed and the start of the song; null for the one of the Studio.</param>
    public AudioMix(int sampleRate, int channels, long startFrame = 0, MidiLive.SongSpeed? song = null)
    {
        this.song = song ?? MidiLive.SongSpeed.Shared;
        SampleRate = Math.Max(8000, sampleRate);
        Channels = Math.Clamp(channels, 1, 8);
        frames = Math.Max(0, startFrame);
    }

    /// <summary>Gets the rate of the output.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the channels of the output.</summary>
    public int Channels { get; }

    /// <summary>Gets or sets the listening volume (0 to <see cref="ListeningVolume.Most"/>) applied to the whole mix.</summary>
    public float Volume { get; set; } = 1f;

    /// <summary>Gets the number of voices in the mix (also those that ended and are not taken out yet).</summary>
    public int Count => Volatile.Read(ref entries).Length;

    /// <summary>Gets a value indicating whether nothing but live sounds is in the mix (true for an empty one).</summary>
    public bool OnlyLive
    {
        get
        {
            foreach (Entry entry in Volatile.Read(ref entries))
            {
                if (!entry.Ended && entry.Voice is not Ample.Serendipity.MidiLive.LiveVoice) return false;
            }

            return true;
        }
    }

    /// <summary>Gets a value indicating whether nothing is heard: no voice, or only live ones that wait for a key (true for an empty one).</summary>
    public bool Resting
    {
        get
        {
            foreach (Entry entry in Volatile.Read(ref entries))
            {
                if (!entry.Ended && entry.Voice is not Ample.Serendipity.MidiLive.LiveVoice { Idle: true }) return false;
            }

            return true;
        }
    }

    /// <summary>Gets how many frames were mixed: the audio clock.</summary>
    public long FramesMixed => Interlocked.Read(ref frames);

    /// <summary>Gets the peak (0..1) of the last buffer.</summary>
    public float Peak => Volatile.Read(ref peak);

    /// <summary>Gets the peak (0..1) of the first channel of the last buffer, before the listening volume.</summary>
    public float PeakLeft => Volatile.Read(ref peakLeft);

    /// <summary>Gets the peak (0..1) of the second channel of the last buffer, before the listening volume (the first one for a mono output).</summary>
    public float PeakRight => Volatile.Read(ref peakRight);

    /// <summary>Adds a voice (any thread but the audio thread). A voice that is in the mix already is not added twice.</summary>
    /// <param name="voice">The voice.</param>
    public void Add(IAudioVoice voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (gate)
        {
            Entry[] now = Volatile.Read(ref entries);
            if (now.Any(e => ReferenceEquals(e.Voice, voice) && !e.Ended)) return;
            Volatile.Write(ref entries, [.. now.Where(e => !e.Ended && !ReferenceEquals(e.Voice, voice)), new Entry(voice, StageFor(voice))]);
        }
    }

    // only the song has a speed and a start of its own; made here, off the audio thread
    private MidiLive.SongStage? StageFor(IAudioVoice voice) => voice is MidiLive.ISongVoice { IsSong: true } ? new MidiLive.SongStage(SampleRate, Channels) : null;

    /// <summary>Takes a voice out (any thread but the audio thread).</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>True when it was in the mix.</returns>
    public bool Remove(IAudioVoice voice)
    {
        lock (gate)
        {
            Entry[] now = Volatile.Read(ref entries);
            bool found = now.Any(e => ReferenceEquals(e.Voice, voice));
            Volatile.Write(ref entries, [.. now.Where(e => !e.Ended && !ReferenceEquals(e.Voice, voice))]);
            return found;
        }
    }

    /// <summary>Puts one voice in the place of another in one step (any thread but the audio thread): no buffer hears both or neither.</summary>
    /// <param name="old">The voice that leaves.</param>
    /// <param name="voice">The voice that comes in.</param>
    /// <returns>False when the old voice was not in the mix (nothing is changed).</returns>
    public bool Replace(IAudioVoice old, IAudioVoice voice)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(voice);
        lock (gate)
        {
            Entry[] now = Volatile.Read(ref entries);
            if (now.FirstOrDefault(e => ReferenceEquals(e.Voice, old) && !e.Ended) is not { } leaves) return false;
            MidiLive.SongStage? stage = StageFor(voice) is { } made ? leaves.Stage ?? made : null;   // the same song goes on: with what its stage holds
            Volatile.Write(ref entries, [.. now.Where(e => !e.Ended && !ReferenceEquals(e.Voice, old) && !ReferenceEquals(e.Voice, voice)), new Entry(voice, stage)]);
            return true;
        }
    }

    /// <summary>Gets whether a voice is in the mix and has not ended.</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>True when it plays.</returns>
    public bool Contains(IAudioVoice voice) => Volatile.Read(ref entries).Any(e => ReferenceEquals(e.Voice, voice) && !e.Ended);

    /// <summary>Mixes the next frames (the audio thread): clears the buffer, adds every voice, applies the volume and holds the sum under full scale.</summary>
    /// <param name="interleaved">The output buffer (frames times <see cref="Channels"/>).</param>
    /// <param name="count">How many frames.</param>
    public void Render(Span<float> interleaved, int count)
    {
        Span<float> buffer = interleaved[..(count * Channels)];
        buffer.Clear();
        Entry[] now = Volatile.Read(ref entries);
        long clock = Interlocked.Read(ref frames);
        bool songs = false;
        foreach (Entry entry in now) songs |= entry.Stage is not null && !entry.Ended;
        song.Begin(clock, count, SampleRate, MidiLive.SongStretch.LeadOf(SampleRate), songs);
        foreach (Entry entry in now)
        {
            if (entry.Ended) continue;
            try
            {
                if (entry.Stage is { } stage)
                {
                    if (!stage.Render(entry.Voice, buffer, clock, song)) entry.Ended = true;
                    continue;
                }

                if (entry.Voice is IClockedVoice clocked) clocked.BufferStartsAt(clock);   // W14: the clock of this buffer
                if (!entry.Voice.Render(buffer, count)) entry.Ended = true;
            }
#pragma warning disable CA1031 // Z70: any failure of one voice (a null twin was one) silences that voice; the others and the output play on
            catch (Exception)
#pragma warning restore CA1031
            {
                entry.Ended = true;   // a voice that fails is silenced; the others play on
            }
        }

        song.End();
        float volume = ListeningVolume.Held(Volume), max = 0f, left = 0f, right = 0f;
        int second = Channels > 1 ? 1 : 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            float raw = Math.Abs(buffer[i]);
            if (!float.IsNaN(raw))
            {
                int channel = i % Channels;
                if (channel == 0 && raw > left) left = raw;
                if (channel == second && raw > right) right = raw;
            }

            float v = buffer[i] * volume;
            if (float.IsNaN(v)) v = 0f;
            v = Safety(v);
            buffer[i] = v;
            float a = Math.Abs(v);
            if (a > max) max = a;
        }

        Volatile.Write(ref peak, max);
        Volatile.Write(ref peakLeft, Math.Min(1f, left));
        Volatile.Write(ref peakRight, Math.Min(1f, right));
        Interlocked.Add(ref frames, count);
    }

    /// <summary>The safety stage: linear up to 0.9, then a soft knee that never passes full scale (a hot sum is held, never clipped hard).</summary>
    /// <param name="x">A sample.</param>
    /// <returns>The sample held under 1.</returns>
    public static float Safety(float x)
    {
        float a = Math.Abs(x);
        if (a <= 0.9f) return x;
        float over = a - 0.9f;
        float held = 0.9f + (0.1f * over / (over + 0.1f));
        return x < 0 ? -held : held;
    }

    private sealed class Entry(IAudioVoice voice, MidiLive.SongStage? stage)
    {
        public IAudioVoice Voice { get; } = voice;

        public MidiLive.SongStage? Stage { get; } = stage;

        public bool Ended { get; set; }
    }
}
