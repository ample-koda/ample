using System.Collections.Concurrent;
using Ample.Audio.Stk;
using Ample.Audio.Streaming;

namespace Ample.Audio.Engine;

/// <summary>
/// The physical block sample by sample: the take (<see cref="PhysicalRenderer"/>) and its streaming twin (<see cref="PhysicalStream"/>) play through this one
/// class, so they give the same samples. Each note is noteOn(frequency, velocity / 128) on the voicer; the end of the note is noteOff with the release option as
/// its velocity. At one sample a note-off comes before a note-on. Its whole state is in its fields: what never changes is marked <see cref="NotStateAttribute"/>.
/// </summary>
internal sealed class PhysicalPlayer
{
    private readonly PhysicalRenderer.Knobs knobs;
    private readonly IStkPoly voicer;
    private readonly bool hasFixedFrequency;
    private readonly double fixedFrequency;
    private readonly double velocityScale;
    private readonly double gain;
    private readonly long length;
    [NotState]
    private readonly PhysicalRenderer.Note[] notes;
    [NotState]
    private readonly long[] eventAt;
    // the note of each event: n for its note-on, ~n for its note-off
    [NotState]
    private readonly int[] eventNote;
    [NotState]
    private readonly double[]? pressure;
    [NotState]
    private readonly ConcurrentQueue<(int Pitch, int Velocity)> live = new();
    private readonly long[] tags;
    // the tag of the live note of each pitch, or -1
    private readonly long[] liveTags = new long[128];
    private int nextEvent;

    public PhysicalPlayer(
        PhysicalRenderer.Knobs knobs, Func<string, string> text, IReadOnlyList<PhysicalRenderer.Note> notes, int rate, ulong seed, long length,
        double[]? pressure, double gain)
    {
        this.knobs = knobs;
        PhysicalModel model = PhysicalModels.All[knobs.Model];
        voicer = PhysicalRenderer.VoicerOf(model, text, rate, new StkRandom(PhysicalRenderer.SeedOf(seed)), knobs.Voices);
        double? f = model.Frequency?.Invoke(text);
        hasFixedFrequency = f is not null;
        fixedFrequency = f ?? 0;
        velocityScale = model.VelocityScale?.Invoke(text) ?? 1.0;
        this.gain = gain;
        this.length = length;
        this.notes = [.. notes];
        this.pressure = pressure;
        tags = new long[notes.Count];
        Array.Fill(liveTags, -1);
        List<(long At, bool On, int Note)> events = [];
        for (int n = 0; n < notes.Count; n++)
        {
            long start = Math.Max(0, notes[n].Start);
            if (start >= length) continue;
            events.Add((start, true, n));
            events.Add((Math.Max(start + 1, notes[n].Start + Math.Max(1, notes[n].Held)), false, n));
        }

        events.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.On != b.On ? a.On.CompareTo(b.On) : a.Note.CompareTo(b.Note));
        eventAt = [.. events.Select(e => e.At)];
        eventNote = [.. events.Select(e => e.On ? e.Note : ~e.Note)];
    }

    /// <summary>Gets the sample the next call plays.</summary>
    public long Position { get; private set; }

    /// <summary>Gets the length of the take in samples.</summary>
    public long Length => length;

    /// <summary>
    /// Moves to <paramref name="frame"/> without playing (a jump into the take before a restored state): the notes that start before it are taken as started,
    /// their ends as passed. Only right after a restart; the voices are as the restored state leaves them.
    /// </summary>
    public void MoveTo(long frame)
    {
        while (nextEvent < eventAt.Length && eventAt[nextEvent] < frame) nextEvent++;
        Position = frame;
    }

    /// <summary>Plays the next sample, as a double (the gain applied).</summary>
    public double Next()
    {
        long i = Position++;
        while (nextEvent < eventAt.Length && eventAt[nextEvent] == i)
        {
            int id = eventNote[nextEvent++];
            if (id < 0)
            {
                voicer.NoteOff(tags[~id], knobs.Release * 128);
                continue;
            }

            PhysicalRenderer.Note note = notes[id];
            tags[id] = Start(note.Pitch, note.Velocity);
        }

        if (pressure is not null && i < pressure.Length)
        {
            for (int v = 0; v < voicer.Count; v++)
            {
                if (voicer.IsHeld(v) && voicer.Voice(v) is IStkBreath breath) breath.SetPressure(pressure[i] / 100.0);
            }
        }

        return voicer.Tick() * gain;
    }

    /// <summary>Plays the next sample as the engine's integer (rounded half away from zero, clipped), as the take writes it.</summary>
    public int NextSample() => FixedAudio.Clip((int)Math.Round(Next(), MidpointRounding.AwayFromZero));

    /// <summary>Plays a note now, beside the notes of the take (any thread; taken at the next <see cref="TakeLive"/>).</summary>
    public void LiveNoteOn(int pitch, int velocity) => live.Enqueue((Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127)));

    /// <summary>Lets go of a live note (any thread).</summary>
    public void LiveNoteOff(int pitch) => live.Enqueue((Math.Clamp(pitch, 0, 127), 0));

    /// <summary>Takes the live notes asked for since the last call (the audio thread, before a buffer).</summary>
    public void TakeLive()
    {
        while (live.TryDequeue(out (int Pitch, int Velocity) e))
        {
            if (liveTags[e.Pitch] >= 0)
            {
                voicer.NoteOff(liveTags[e.Pitch], knobs.Release * 128);
                liveTags[e.Pitch] = -1;
            }

            if (e.Velocity > 0) liveTags[e.Pitch] = Start(e.Pitch, e.Velocity);
        }
    }

    private long Start(double pitch, int velocity)
    {
        double v = Math.Clamp(velocity, 1, 127) * velocityScale;
        long tag = hasFixedFrequency ? voicer.NoteOn(pitch, fixedFrequency, v) : voicer.NoteOn(pitch, v);
        if (knobs.Pressure is { } held && voicer.Voice(VoiceOf(tag)) is IStkBreath breath) breath.StartBlowing(held, v / 128.0 * 0.005);
        return tag;
    }

    private int VoiceOf(long tag)
    {
        for (int v = 0; v < voicer.Count; v++)
        {
            if (voicer.Tag(v) == tag) return v;
        }

        return 0;
    }
}
