using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>
/// The core of the voice engine (plan instrument-depth ID01): the voices of <see cref="VoiceAllocator"/>, each shaped by the amp envelope, summed. What a voice
/// sounds like comes from the source (the oscillators of ID02, a sample of ID10); the core decides when, at which pitch and how loud. Deterministic: closed-form
/// envelopes and glides; the one state is the oscillator phase of a voice, carried from one stretch to the next in the order of the stretches.
/// </summary>
public static class VoiceEngine
{
    /// <summary>When the envelope of a stretch starts and from which level: a legato stretch (no retrigger) continues the envelope of the stretch before it on the
    /// same voice; a retrigger from the current level starts where the envelope was.</summary>
    /// <param name="segments">The stretches.</param>
    /// <param name="amp">The amp envelope.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>Per stretch: the frame the envelope counts from, the frame its gate closes and the level it starts from.</returns>
    public static IReadOnlyList<(long EnvelopeStart, long GateOff, double StartLevel)> EnvelopeTimes(IReadOnlyList<VoiceSegment> segments, EnvelopeSpec amp, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(amp);
        (long, long, double)[] times = new (long, long, double)[segments.Count];
        Dictionary<int, int> lastOfSlot = [];
        for (int i = 0; i < segments.Count; i++)
        {
            VoiceSegment s = segments[i];
            long start = s.Start;
            double level = 0;
            // a voice that a new note made fade has nothing left to go on from: the next note on it starts from silence
            if (lastOfSlot.TryGetValue(s.Slot, out int prev) && segments[prev].FadeAt == long.MaxValue)
            {
                (long prevStart, long prevGate, double prevLevel) = times[prev];
                VoiceSegment p = segments[prev];
                bool legato = !s.Retrigger || amp.Retrigger == "legato" && p.GateOff >= s.Start;
                double now = Envelope.Level(amp, s.Start - prevStart, prevGate == long.MaxValue ? long.MaxValue : prevGate - prevStart, sampleRate, p.Velocity, p.Note, prevLevel);
                if (legato) start = prevStart;
                if (legato) level = prevLevel;
                else if (amp.Retrigger == "current") level = now;
            }

            times[i] = (start, s.GateOff, level);
            lastOfSlot[s.Slot] = i;
        }

        return times;
    }

    /// <summary>How long the sound of a voice fades out when the next note on the same voice starts its envelope again from zero (a mono retrigger), so the cut is
    /// not a click: 3 ms.</summary>
    public const double DeclickMs = 3;

    /// <summary>
    /// Renders the voices into a mono buffer of doubles (-1..1 per voice before the sum). Every voice keeps its oscillator phase: the phase is the sum of the
    /// frequency over the frames, carried from one stretch to the next on the same voice, so a legato note, a glide and a retrigger go on from where the wave was
    /// (the owner heard clicks at legato notes while every stretch started its phase at 0). Where a stretch starts its envelope again from zero, the stretch
    /// before it fades out over <see cref="DeclickMs"/> instead of stopping at once.
    /// </summary>
    /// <param name="segments">The stretches.</param>
    /// <param name="settings">Voice handling (glide).</param>
    /// <param name="amp">The amp envelope.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="frames">The length.</param>
    /// <param name="source">The sound of a voice: the stretch, its pitch in semitones, the frame since the stretch started and the phase of the voice in cycles
    /// (it grows by the frequency over the sample rate every frame); -1..1.</param>
    /// <returns>The sum.</returns>
    public static double[] Render(IReadOnlyList<VoiceSegment> segments, VoiceSettings settings, EnvelopeSpec amp, int sampleRate, int frames, VoiceSource source)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(source);
        double[] output = new double[Math.Max(0, frames)];
        IReadOnlyList<(long EnvelopeStart, long GateOff, double StartLevel)> times = EnvelopeTimes(segments, amp, sampleRate);
        long release = (long)Math.Ceiling(Math.Max(0, amp.Release) * 4 * sampleRate / 1000.0);   // key scaling can stretch it below middle C
        long declick = Math.Max(1, (long)Math.Round(DeclickMs * sampleRate / 1000.0));
        int[] next = new int[segments.Count];
        Dictionary<int, int> lastOfSlot = [];
        for (int i = segments.Count - 1; i >= 0; i--)
        {
            next[i] = lastOfSlot.TryGetValue(segments[i].Slot, out int n) ? n : -1;
            lastOfSlot[segments[i].Slot] = i;
        }

        Dictionary<int, (long Frame, double Phase)> phaseOfSlot = [];
        for (int i = 0; i < segments.Count; i++)
        {
            VoiceSegment s = segments[i];
            (long envStart, long gate, double startLevel) = times[i];
            int after = next[i];
            bool goesOn = after >= 0 && segments[after].Start == s.End && times[after].EnvelopeStart != segments[after].Start;
            bool fade = (s.Cut && !goesOn) || (after >= 0 && segments[after].Start == s.End && times[after].EnvelopeStart == segments[after].Start && times[after].StartLevel == 0);
            long cut = fade ? s.End + declick : s.End;
            if (s.FadeAt != long.MaxValue) cut = Math.Min(cut, s.FadeAt + settings.FadeFrames);
            long end = Math.Min(cut, gate == long.MaxValue ? long.MaxValue : gate + release);
            long gateRel = gate == long.MaxValue ? long.MaxValue : gate - envStart;
            double phase = phaseOfSlot.TryGetValue(s.Slot, out (long Frame, double Phase) carried) && carried.Frame == s.Start ? carried.Phase : 0;
            for (long f = Math.Max(0, s.Start); f < Math.Min(end, frames); f++)
            {
                double level = Envelope.Level(amp, f - envStart, gateRel, sampleRate, s.Velocity, s.Note, startLevel);
                if (level == 0 && f >= gate) break;
                if (f >= s.End) level *= 1 - ((f - s.End + 1) / (double)(declick + 1));
                if (f >= s.FadeAt) level *= 1 - ((f - s.FadeAt + 1) / (double)(settings.FadeFrames + 1));
                double pitch = VoiceAllocator.PitchAt(s, f, settings);
                output[f] += level * source(s, pitch, f - s.Start, phase);
                phase += 440 * EngineMath.Exp2((pitch - 69) / 12.0) / sampleRate;
                phase -= Math.Floor(phase);
                if (f + 1 == s.End) phaseOfSlot[s.Slot] = (s.End, phase);   // where the next stretch on this voice goes on
            }
        }

        return output;
    }

    /// <summary>A plain sine source (tests and the first stage before the oscillators of ID02): a sine of the phase of the voice, from <see cref="EngineMath"/>.</summary>
    /// <param name="sampleRate">The sample rate (kept for the callers; the phase already holds the frequency).</param>
    /// <returns>The source.</returns>
    public static VoiceSource Sine(int sampleRate) => (_, _, _, phase) => EngineMath.Sin(2 * Math.PI * phase);
}

/// <summary>The sound of one voice at a frame: the stretch, its pitch in semitones, the frame since the stretch started and the phase of the voice in cycles.</summary>
/// <param name="segment">The stretch.</param>
/// <param name="pitch">The pitch in semitones.</param>
/// <param name="frame">The frame since the stretch started.</param>
/// <param name="phase">The phase of the voice in cycles, 0..1.</param>
/// <returns>The sample, -1..1.</returns>
public delegate double VoiceSource(VoiceSegment segment, double pitch, long frame, double phase);
