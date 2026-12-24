namespace Ample.Serendipity.Playback;

/// <summary>
/// The live Delay Llama as an instrument on the one output of the Studio (plan/native-studio-fuse.md 6.1, plan/native-studio-gaps.md S3): notes and settings come
/// from the UI thread through a <see cref="RealtimeQueue{T}"/> and are taken by the audio thread at the start of the next buffer (a frame offset is honoured by
/// starting the note at that frame of the buffer). It renders <see cref="LlamaStream"/> into the mix without allocating. The window that owns it adds it to
/// <see cref="StudioAudioOutput.Shared"/> and removes it when it closes.
/// </summary>
public sealed class LlamaVoice : IRealtimeInstrument
{
    private const int Chunk = 1024;
    private readonly LlamaStream stream;
    private readonly int channels;
    private readonly MidiLive.KeysGain volume;   // the keys play it
    private readonly RealtimeQueue<Command> queue = new(512);
    private readonly float[] left = new float[Chunk], right = new float[Chunk];
    private volatile bool ended;
    private LlamaSettings wanted;   // the settings as the writer last asked for them

    /// <summary>Initializes a new instance of the <see cref="LlamaVoice"/> class.</summary>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="channels">The channels of the output.</param>
    /// <param name="settings">The settings of the block.</param>
    public LlamaVoice(int rate, int channels, LlamaSettings? settings = null)
    {
        stream = new LlamaStream(rate);
        this.channels = Math.Max(1, channels);
        volume = new MidiLive.KeysGain(rate);
        wanted = settings ?? new LlamaSettings();
        stream.Apply(wanted);
    }

    /// <inheritdoc/>
    public string Name => "Delay Llama (live)";

    /// <summary>Gets how many messages were dropped because the queue was full.</summary>
    public long Dropped => queue.Dropped;

    /// <summary>Gives the voice new settings (the whole set, as the song or a knob says now).</summary>
    /// <param name="settings">The settings.</param>
    public void Apply(LlamaSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        wanted = settings;
        queue.TryWrite(new Command(Kind.Settings, 0, 0, 0, settings));
    }

    /// <inheritdoc/>
    public void NoteOn(int pitch, int velocity, int frameOffset) => queue.TryWrite(new Command(Kind.On, pitch, velocity, Math.Max(0, frameOffset), null));

    /// <inheritdoc/>
    public void NoteOff(int pitch, int frameOffset) => queue.TryWrite(new Command(Kind.Off, pitch, 0, Math.Max(0, frameOffset), null));

    /// <inheritdoc/>
    public void SetParameter(string name, double value) => Apply(With(wanted, name, value));   // made here, on the writer thread: the audio thread never allocates

    /// <inheritdoc/>
    public void AllNotesOff() => queue.TryWrite(new Command(Kind.AllOff, 0, 0, 0, null));

    /// <inheritdoc/>
    public void Bend(double semitones) => queue.TryWrite(new Command(Kind.Bend, 0, 0, 0, null, semitones));

    /// <summary>Ends the voice: the next buffer is its last and the output may drop it.</summary>
    public void End() => ended = true;

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        if (ended) return false;
        int done = 0;
        bool pending = queue.TryRead(out Command next);
        while (done < frames)
        {
            // the messages whose frame has come are applied first; the frames up to the next one are rendered
            while (pending && next.Offset <= done)
            {
                Take(next);
                pending = queue.TryRead(out next);
            }

            int until = pending ? Math.Min(frames, Math.Max(done + 1, next.Offset)) : frames;
            int count = Math.Min(Chunk, until - done);
            stream.Render(left.AsSpan(0, count), right.AsSpan(0, count));
            volume.Apply(left.AsSpan(0, count), right.AsSpan(0, count));
            for (int i = 0; i < count; i++)
            {
                int at = (done + i) * channels;
                if (channels == 1)
                {
                    interleaved[at] += (left[i] + right[i]) * 0.5f;
                    continue;
                }

                interleaved[at] += left[i];
                interleaved[at + 1] += right[i];
            }

            done += count;
        }

        while (pending)
        {
            Take(next);   // a message with an offset past this buffer starts at its end
            pending = queue.TryRead(out next);
        }

        return true;
    }

    private void Take(in Command c)
    {
        switch (c.What)
        {
            case Kind.On: stream.NoteOn(c.Pitch, c.Velocity); break;
            case Kind.Off: stream.NoteOff(c.Pitch); break;
            case Kind.AllOff: stream.AllOff(); break;
            case Kind.Settings when c.Settings is not null: stream.Apply(c.Settings); break;
            case Kind.Bend: stream.Bend(c.Bend); break;
            default: break;
        }
    }

    /// <summary>The settings with one parameter changed (its name in the song, the value in the knob's unit: 0..100 for places and percents).</summary>
    /// <param name="s">The settings.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="value">The value.</param>
    /// <returns>The new settings (the same when the name is unknown).</returns>
    public static LlamaSettings With(LlamaSettings s, string? name, double value)
    {
        ArgumentNullException.ThrowIfNull(s);
        double Place(double v) => Math.Clamp(v / 100, 0, 1);
        return name switch
        {
            "vowel" => s with { Vowel = Place(value) },
            "mouth" => s with { Mouth = Place(value) },
            "voice" => s with { Voice = Place(value) },
            "glide" => s with { GlideMs = Math.Clamp(value, 0, 2000) },
            "vibrato" => s with { Vibrato = Place(value) },
            "breath" => s with { Breath = Place(value) },
            "unison" => s with { Unison = (int)Math.Clamp(Math.Round(value), 1, 7) },
            "echo" => s with { Echo = Place(value) },
            "gain" => s with { GainDb = Math.Clamp(value, -48, 12) },
            "leveler" => s with { Leveler = Place(value) },
            _ => s,
        };
    }

    private enum Kind
    {
        On,
        Off,
        AllOff,
        Settings,
        Bend,
    }

    private readonly record struct Command(Kind What, int Pitch, int Velocity, int Offset, LlamaSettings? Settings, double Bend = 0);
}
