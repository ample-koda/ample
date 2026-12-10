// mda Piano, ported to C# for AMPLE from mdaPiano.cpp of mda-vst2 (https://github.com/elk-audio/mda-vst2, plugins/).
// MIT License. Copyright (c) 2008 Paul Kellett, Copyright (c) 2019 Elk Audio OS. The full licence text is in MdaPiano.cs and LICENSES/.

using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The mda Piano as a stepper: one frame at a time, the arithmetic of the original's processReplacing in single-precision float. Build runs it over the
/// whole take (<see cref="MdaPianoRenderer.Render"/>) and the Pulse twin runs the very same object a buffer at a time, so the two give the same samples.
/// The values the original computes in update() are recomputed by <see cref="Retune"/>; sounding voices keep what their note-on gave them, as in the
/// original when a knob turns. <see cref="Live"/> strikes or releases a note at the next frame, as a MIDI event of the original.
/// </summary>
internal sealed class MdaPianoEngine
{
    private struct Voice
    {
        public int Delta, Frac, Pos, End, Loop, Note;
        public float Env, Dec, F0, F1, Ff, OutL, OutR;
    }

    private const float Volume = 0.2f, Muff = 160.0f;

    private readonly short[] waves = MdaPianoRenderer.WaveData;
    private readonly (long At, int Note, int Velocity)[] events;
    private readonly Voice[] voice = new Voice[MdaPianoRenderer.VoiceCount];
    private readonly float[] comb = new float[256];
    private readonly float iFs;
    private readonly int cmax;
    private MdaPianoRenderer.Knobs k;
    private int size, poly, cpos, active, e;
    private float sizevel, muffvel, velsens, fine, random, stretch, cdep, trim, width;

    /// <summary>Initializes a new instance of the <see cref="MdaPianoEngine"/> class.</summary>
    /// <param name="knobs">The knobs.</param>
    /// <param name="notes">The notes of the take: start and held length in samples, pitch, velocity 1-127.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="length">The frames of the take (a note that starts at or after it is not played).</param>
    public MdaPianoEngine(MdaPianoRenderer.Knobs knobs, IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> notes, int rate, long length)
    {
        float fs = rate;
        iFs = 1.0f / fs;
        cmax = fs > 64000.0f ? 0xFF : 0x7F;
        Retune(knobs);

        // events in time order; at the same sample a note-off comes before a note-on
        List<(long At, int Note, int Velocity)> list = [];
        foreach ((long start, long held, int pitch, int velocity) in notes)
        {
            if (start >= length) continue;
            list.Add((Math.Max(0, start), pitch, Math.Clamp(velocity, 1, 127)));
            list.Add((Math.Max(0, start) + Math.Max(1, held), pitch, 0));
        }

        list.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Velocity.CompareTo(b.Velocity));
        events = [.. list];
        for (int v = 0; v < voice.Length; v++) { voice[v].Env = 0.0f; voice[v].Dec = 0.99f; }
    }

    /// <summary>Gets the frame the next call of <see cref="Next"/> makes.</summary>
    public long Position { get; private set; }

    /// <summary>Gets the voices that sound.</summary>
    public int Active => active;

    /// <summary>Starts a fresh engine at <paramref name="frame"/>: the notes before it are left out (only on an engine that has not run).</summary>
    /// <param name="frame">The frame.</param>
    public void StartAt(long frame)
    {
        if (Position != 0) throw new InvalidOperationException("only a fresh engine starts at a place");
        while (e < events.Length && events[e].At < frame) e++;
        Position = frame;
    }

    /// <summary>The values update() of the original computes from the knobs; the voices that sound keep theirs.</summary>
    /// <param name="knobs">The knobs.</param>
    public void Retune(MdaPianoRenderer.Knobs knobs)
    {
        k = knobs;
        size = ToInt((12.0f * k.Hardness) - 6.0f);
        sizevel = 0.12f * k.VelocityHardness;
        muffvel = k.VelocityMuffle * k.VelocityMuffle * 5.0f;
        velsens = 1.0f + k.Sensitivity + k.Sensitivity;
        if (k.Sensitivity < 0.25f) velsens -= 0.75f - (3.0f * k.Sensitivity);
        fine = k.Tune - 0.5f;
        random = 0.077f * k.Detune * k.Detune;
        stretch = 0.000434f * (k.Stretch - 0.5f);
        cdep = k.Width * k.Width;
        trim = 1.50f - (0.79f * cdep);
        width = 0.04f * k.Width;
        if (width > 0.03f) width = 0.03f;
        poly = 8 + ToInt(24.9f * k.Polyphony);
    }

    /// <summary>A note from a keyboard: struck (velocity 1-127) or released (0) before the next frame.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">The velocity, 0 for a release.</param>
    public void Live(int pitch, int velocity) => NoteOn(Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 0, 127));

    /// <summary>One frame: the events of the frame, the voices, the stereo simulator; at the end of each block of the original the silent voices go.</summary>
    /// <returns>The left and right sample.</returns>
    public (float Left, float Right) Next()
    {
        long t = Position;
        while (e < events.Length && events[e].At == t) { NoteOn(events[e].Note, events[e].Velocity); e++; }
        float l = 0.0f, r = 0.0f;
        for (int v = 0; v < active; v++)
        {
            ref Voice V = ref voice[v];
            V.Frac += V.Delta;   // integer-based linear interpolation
            V.Pos += V.Frac >> 16;
            V.Frac &= 0xFFFF;
            if (V.Pos > V.End) V.Pos -= V.Loop;
            int i = waves[V.Pos] + ((V.Frac * (waves[V.Pos + 1] - waves[V.Pos])) >> 16);
            float x = V.Env * i / 32768.0f;
            V.Env *= V.Dec;   // envelope
            V.F0 += V.Ff * (x + V.F1 - V.F0);   // muffle filter
            V.F1 = x;
            l += V.OutL * V.F0;
            r += V.OutR * V.F0;
            if (!(l > -2.0f) || !(l < 2.0f)) l = 0.0f;
            if (!(r > -2.0f) || !(r < 2.0f)) r = 0.0f;
        }

        comb[cpos] = l + r;
        cpos = (cpos + 1) & cmax;
        float s = cdep * comb[cpos];   // stereo simulator
        Position = t + 1;
        if (Position % MdaPianoRenderer.BlockFrames == 0)
        {
            for (int v = 0; v < active; v++)
            {
                if (voice[v].Env < MdaPianoRenderer.SilenceLevel) voice[v] = voice[--active];
            }
        }

        return (l + s, r - s);
    }

    private int ToInt(float x) => k.Nearest ? (int)MathF.Round(x, MidpointRounding.ToEven) : (int)x;

    private void NoteOn(int note, int velocity)
    {
        if (velocity > 0)
        {
            int vl = 0;
            if (active < poly)
            {
                vl = active++;
            }
            else
            {
                float quietest = 99.0f;
                for (int v = 0; v < poly; v++)
                {
                    if (voice[v].Env < quietest) { quietest = voice[v].Env; vl = v; }
                }
            }

            int kk = (note - 60) * (note - 60);
            float l = fine + (random * ((kk % 13) - 6.5f));   // random and fine tune
            if (note > 60) l += stretch * kk;   // stretch
            int s = size;
            if (velocity > 40) s += ToInt(sizevel * (velocity - 40));
            int g = 0;
            while (note > MdaPianoRenderer.Group(g, 1) + s) g++;   // key group
            l += note - MdaPianoRenderer.Group(g, 0);   // pitch
            l = 22050.0f * iFs * (float)DeterministicMath.Exp(0.05776226505 * l);
            ref Voice V = ref voice[vl];
            V.Delta = ToInt(65536.0f * l);
            V.Frac = 0;
            V.Pos = MdaPianoRenderer.Group(g, 2);
            V.End = MdaPianoRenderer.Group(g, 3);
            V.Loop = MdaPianoRenderer.Group(g, 4);
            V.Env = (0.5f + velsens) * (float)DeterministicMath.Exp(velsens * MdaPianoRenderer.Ln(0.0078f * velocity));   // velocity: pow(x, velsens)
            l = 50.0f + (k.Muffle * k.Muffle * Muff) + (muffvel * (velocity - 64));   // muffle
            if (l < 55.0f + (0.25f * note)) l = 55.0f + (0.25f * note);
            if (l > 210.0f) l = 210.0f;
            V.Ff = l * l * iFs;
            V.F0 = V.F1 = 0.0f;
            V.Note = note;   // note -> pan
            int n = Math.Clamp(note, 12, 108);
            l = Volume * trim;
            V.OutR = l + (l * width * (n - 60));
            V.OutL = l + l - V.OutR;
            n = Math.Max(n, 44);   // limit max decay length
            l = 2.0f * k.Decay;
            if (l < 1.0f) l += 0.25f - (0.5f * k.Decay);
            V.Dec = (float)DeterministicMath.Exp(-iFs * DeterministicMath.Exp(-0.6 + (0.033 * n) - l));
        }
        else
        {
            for (int v = 0; v < voice.Length; v++)
            {
                // no release on the highest notes
                if (voice[v].Note == note && note < 94) voice[v].Dec = (float)DeterministicMath.Exp(-iFs * DeterministicMath.Exp(2.0 + (0.017 * note) - (2.0 * k.Release)));
            }
        }
    }
}
