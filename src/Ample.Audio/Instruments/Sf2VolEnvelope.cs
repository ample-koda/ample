namespace Ample.Audio.Instruments;

/// <summary>
/// The volume envelope of an SF2 note (generators 33 to 38) in the shape SF2 and FluidSynth give it: silence for the delay, a rise linear in amplitude for the attack,
/// full level for the hold, then a fall that is linear in decibels (the decay time is the time a fall of 96 dB would take) down to the sustain level; when the note is
/// let go it falls from wherever it is at the same rate for the release. A piano's tail dies away the way a real one does instead of in a straight line. Integer only.
/// </summary>
internal readonly struct Sf2VolEnvelope
{
    private const int FullScaleCb = 960;   // 96 dB: the fall a decay or release time stands for
    private readonly int delay, attack, hold, decay, release, sustainCb;

    public Sf2VolEnvelope(int delayTc, int attackTc, int holdTc, int decayTc, int sustainCb, int release, int rate)
    {
        delay = Sf2Program.Frames(delayTc, (uint)rate);
        attack = Math.Max(1, Sf2Program.Frames(attackTc, (uint)rate));
        hold = Sf2Program.Frames(holdTc, (uint)rate);
        decay = Math.Max(1, Sf2Program.Frames(decayTc, (uint)rate));
        this.release = Math.Max(1, release);
        this.sustainCb = Math.Clamp(sustainCb, 0, 1440);
    }

    private Sf2VolEnvelope(int delay, int attack, int hold, int decay, int release, int sustainCb, bool frames)
    {
        _ = frames;
        this.delay = delay; this.attack = attack; this.hold = hold; this.decay = decay; this.release = release; this.sustainCb = sustainCb;
    }

    /// <summary>
    /// The envelope after its settings changed while the note sounds (a controller modulator): the phases that have begun keep their length, the ones still to come take
    /// the new one, and the sustain level follows at once; once the note is let go nothing changes (its release has begun).
    /// </summary>
    public Sf2VolEnvelope Following(Sf2VolEnvelope next, int frame, int noteOff)
    {
        if (frame >= noteOff) return this;
        int newAttack = attack, newHold = hold, newDecay = decay;
        if (frame < delay) { newAttack = next.attack; newHold = next.hold; newDecay = next.decay; }
        else if (frame < delay + attack) { newHold = next.hold; newDecay = next.decay; }
        else if (frame < delay + attack + hold) newDecay = next.decay;
        return new Sf2VolEnvelope(delay, newAttack, newHold, newDecay, release, next.sustainCb, true);
    }

    /// <summary>The gain (Q15) at a frame of a note that is let go at <paramref name="noteOff"/> frames.</summary>
    public int Gain(int frame, int noteOff)
    {
        CbGains memo = default;
        return Gain(frame, noteOff, ref memo);
    }

    /// <summary>The gain (Q15) at a frame, as <see cref="Gain(int, int)"/>, with the last gains of the voice kept in <paramref name="memo"/>: a fall in
    /// centibels moves only every few frames, so most frames take the gain of the frame before (the same numbers, without the table lookup).</summary>
    public int Gain(int frame, int noteOff, ref CbGains memo)
    {
        if (frame < noteOff) return Held(frame, ref memo.Held);
        if (frame < memo.Until && frame >= memo.Since && memo.NoteOff == noteOff) return memo.Level;   // the fall moves only every few hundred frames
        int from = Held(noteOff, ref memo.Held);
        long fallCb = (long)(frame - noteOff) * FullScaleCb / release;
        memo.Level = fallCb >= FullScaleCb ? 0 : (int)((long)from * memo.Fall.Of(fallCb) >> 15);
        memo.Since = frame;
        memo.NoteOff = noteOff;
        // the first frame of the next centibel: (frame - noteOff) x 960 / release is whole numbers, so this is its first multiple, rounded up
        memo.Until = fallCb >= FullScaleCb ? int.MaxValue : (int)Math.Min(int.MaxValue, noteOff + ((((fallCb + 1) * release) + FullScaleCb - 1) / FullScaleCb));
        return memo.Level;
    }

    private int Held(int frame, ref CbGain memo)
    {
        if (frame < delay) return 0;
        frame -= delay;
        if (frame < attack) return (int)((long)frame * 32768 / attack);
        frame -= attack;
        if (frame < hold) return 32768;
        frame -= hold;
        long fallCb = Math.Min(sustainCb, (long)frame * FullScaleCb / decay);
        return memo.Of(fallCb);
    }

    /// <summary>The gain (Q15) of an attenuation in centibels.</summary>
    public static int GainOfCb(long centibels) => centibels >= 1440 ? 0 : (int)(InstrumentMath.CentsToRatioQ16(-(centibels * 199315 / 10000)) >> 1);
}

/// <summary>The last attenuation a voice's envelope turned into a gain, and that gain (<see cref="Sf2VolEnvelope.GainOfCb"/>).</summary>
internal struct CbGain
{
    private long centibels;
    private int gain;
    private bool known;

    /// <summary>The gain (Q15) of an attenuation in centibels: the one before when it is the same.</summary>
    /// <param name="cb">The attenuation.</param>
    /// <returns>The gain.</returns>
    public int Of(long cb)
    {
        if (!known || cb != centibels)
        {
            centibels = cb;
            gain = Sf2VolEnvelope.GainOfCb(cb);
            known = true;
        }

        return gain;
    }
}

/// <summary>The kept gains of one voice: the level while held (also where the release starts) and the fall of the release.</summary>
internal struct CbGains
{
    /// <summary>The gain of the held part.</summary>
    public CbGain Held;

    /// <summary>The gain of the release fall.</summary>
    public CbGain Fall;

    /// <summary>The level of the release over the frames from <see cref="Since"/> to before <see cref="Until"/>, of the note let go at <see cref="NoteOff"/>.</summary>
    public int Level;

    /// <summary>The first frame <see cref="Level"/> is known for.</summary>
    public int Since;

    /// <summary>The frame after the last one; 0 when nothing is kept.</summary>
    public int Until;

    /// <summary>The frame the note was let go at.</summary>
    public int NoteOff;
}
