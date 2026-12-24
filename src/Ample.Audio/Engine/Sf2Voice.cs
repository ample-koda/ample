using Ample.Audio.Instruments;
using Ample.Audio.Midi;

namespace Ample.Audio.Engine;

internal static partial class SampledInstruments
{
    /// <summary>What one voice of a SoundFont player gives at one frame: the sound, the level reference of <c>level auto</c>, the two sends (left and right).</summary>
    internal struct Sf2Frame
    {
        public long Left;
        public long Right;
        public long ReferenceLeft;
        public long ReferenceRight;
        public long SendLeft;
        public long SendRight;
        public long ChorusLeft;
        public long ChorusRight;

        /// <summary>False for a frame that lies outside the take (nothing is added there).</summary>
        public bool Heard;
    }

    /// <summary>One note of a SoundFont player as the renderer plans it (the zone, the note's own values, where it starts and how long it is held).</summary>
    internal sealed record Sf2Note(
        Sf2PlayableRegion Region, int Pitch, int Velocity, int Start, int Duration, MidiControlLane? Lane, int Pan, int Cut, int Fine, int Rel,
        IReadOnlyList<(int Start, int End, int Pitch)>? SlidePath, int ChokeAt = int.MaxValue);

    /// <summary>
    /// The plan of a SoundFont take (W19): the font, the notes in the renderer's order, and how the take is finished (level auto, the limiter). Build renders it,
    /// the streaming twin plays it; both through <see cref="Sf2Voice"/>.
    /// </summary>
    internal sealed record Sf2Plan(
        Sf2Bank Bank, IReadOnlyList<Sf2PlayableRegion> Regions, Dictionary<int, int[]> Samples, Dictionary<(int Sample, int Alpha), int[]> Smoothed,
        IReadOnlyList<Sf2Note> Notes, int Length, bool Stereo, int GainQ15, bool SoftLimit, bool LevelAuto, int Rate, List<string> Warnings,
        SampleMath Math)
    {
        /// <summary>The cents of the cutoffs that are kept; from 13500 on the filter is open.</summary>
        public const int CutoffCents = 13500;

        /// <summary>
        /// Gets the filter's g of every cutoff in cents that a voice asked for (0: not yet; negative: open). A cutoff that moves is worked out every 16 frames, and the exact
        /// power and tangent are slow. Voices on more threads may work out the same one twice: they write the same number.
        /// </summary>
        public double[] Cutoffs { get; } = new double[CutoffCents];
    }

    /// <summary>
    /// One voice of a SoundFont zone, a frame at a time (W19): the sample read at the note's pitch (anti-aliased when it reads faster than the output), the SF2
    /// envelopes and LFOs, the controllers of its channel, the low pass, the gains and the pan. Build adds every voice into its take (<see cref="Gm"/>), the
    /// streaming twin adds the voices that sound at a frame: the sums are of longs, so the order does not matter and both give the same integers.
    /// </summary>
    internal sealed partial class Sf2Voice
    {
        // fixed when the voice is made (a live voice is armed again for each note: Sf2Voice.Live.cs)
        private Sf2PlayableRegion region;
        private Sf2Sample header;
        private int tailFade;   // the frames over which a sample that ends without a loop fades (2 ms)
        private int[] read;
        private readonly SampleMath math;   // the block's maths for the filter (#2515)
        private readonly int extraBits, length, outputRate, notePan, noteCut, noteFine;
        private int gainQ15;   // a live voice takes the gain of the block of now at each note
        private readonly int start, heldFor, noteRel;
        private int sampleStart, sampleEnd, loopStart, loopEnd, chokeAt, basePitch, baseVelocity;
        private readonly MidiControlLane? lane;
        private readonly IReadOnlyList<(int Start, int End, int Pitch)>? slidePath;
        private readonly bool stereo;
        private readonly double[] cutoffs;   // of the plan
        private readonly Sf2Controllers channel = new();

        // the state while it sounds (set again by Reset)
        private int pitch, velocity, duration, frames, chokeFade, release, antiClickAttack, eventIndex, velocityQ15, referenceQ15, zoneGainQ15;
        private int volume, expression, bend, appliedBend, appliedGlide, modulation, brightness, appliedVibrato, vibrato, softCb, softCents;
        private int lfoCents, appliedLfoCents, lfoVolumeQ15, filterCentsNow, panController;
        private bool modelled, loopUntilRelease, lfoPitch, liveChanged, filterOn, done;
        private long stepQ16, phaseQ16, lowpass;
        private double svfK, svfGain, svfA1, svfA2, svfA3, ic1, ic2;
        private Sf2NoteSettings note;
        private IntegerEnvelope envelope;
        private Sf2ModEnvelope modEnvelope;
        private Sf2Lfo modLfo, vibLfo;
        private Sf2VolEnvelope? volEnvelope;
        private CbGains envGains;   // the last gains of the envelope (a fall in centibels moves only every few frames)
        private Sf2Controllers? live;
        private MidiPerformanceEvent[] controls = [];

        /// <summary>Makes the voice of a planned note (reads its sample into the plan's caches).</summary>
        /// <param name="plan">The take's plan.</param>
        /// <param name="n">The note.</param>
        /// <param name="length">The frames of the take (a live note: as long as it is held).</param>
        public Sf2Voice(Sf2Plan plan, Sf2Note n, int length)
        {
            region = n.Region;
            basePitch = n.Pitch;
            baseVelocity = n.Velocity;
            start = n.Start;
            heldFor = n.Duration;
            lane = n.Lane;
            notePan = n.Pan;
            noteCut = n.Cut;
            noteFine = n.Fine;
            noteRel = n.Rel;
            slidePath = n.SlidePath;
            chokeAt = n.ChokeAt;
            this.length = length;
            gainQ15 = plan.GainQ15;
            outputRate = plan.Rate;
            math = plan.Math;
            stereo = plan.Stereo;
            cutoffs = plan.Cutoffs;

            Sf2Bank bank = plan.Bank;
            header = bank.Samples[region.Sample];
            int[]? source;
            lock (plan.Samples)   // the voices of a build are made on more threads
            {
                if (!plan.Samples.TryGetValue(region.Sample, out source)) plan.Samples[region.Sample] = source = bank.ReadSampleFrames(region.Sample);
            }

            extraBits = bank.ExtraBits;
            Place();
            read = Low(plan, source, StepOf(null), make: true);
            Reset();
        }

        // where the sample of the zone starts, ends and loops in the frames that were read
        private void Place()
        {
            tailFade = Math.Max(1, checked((int)(header.Rate / 500)));
            sampleStart = region.Start - checked((int)header.Start);
            sampleEnd = region.End - checked((int)header.Start);
            loopStart = region.LoopStart - checked((int)header.Start);
            loopEnd = region.LoopEnd - checked((int)header.Start);
        }

        // how fast the note reads its sample (Q16); a zone with a fixed key (generator 46) or velocity (47) plays every note at that key or velocity (SF2 8.1.2)
        private long StepOf(Sf2NoteScratch? room)
        {
            int p = basePitch, v = baseVelocity;
            if (region.Generators is { } fixedGens)
            {
                if (fixedGens[46] is >= 0 and <= 127) p = fixedGens[46];
                if (fixedGens[47] is >= 1 and <= 127) v = fixedGens[47];
            }

            Sf2NoteSettings settings = Sf2Program.Note(region, p, v, null, room);
            long ratioQ16 = InstrumentMath.CentsToRatioQ16((long)(p - region.Root) * settings.ScaleTuning + settings.TuneCents);
            return Math.Max(1, ratioQ16 * header.Rate / outputRate);
        }

        private int[] Low(Sf2Plan plan, int[] source, long step, bool make)
        {
            // A note that reads its sample faster than one source sample per output sample (played more than a semitone above its root, or a sample of a higher rate than
            // the output) folds the highs of the sample back below the output's Nyquist: aliasing, heard as hiss and grit. Such a note reads a copy of the sample that is
            // low-passed first, just below the new Nyquist (four one-pole stages, -3 dB together at 0.9 of it), cached per sample and cutoff.
            // (A live voice on the audio thread makes nothing: what was not made before reads the sample as it is.)
            if (step <= 69468) return source;
            int rate = checked((int)header.Rate);
            int cutoffHz = (int)Math.Max(20, (long)rate * 65536 * 9 / (20L * step));
            long alpha = AudioEffects.CutoffCoefficient((int)Math.Min(rate / 2 - 1, (long)cutoffHz * 230 / 100), rate);
            // the audio thread takes no lock: the plan of a live instrument is its own, and nothing is written in it after Warm
            if (!make) return plan.Smoothed.TryGetValue((region.Sample, (int)alpha), out int[]? known) ? known : source;
            lock (plan.Smoothed)   // the voices of a build are made on more threads
            {
                return plan.Smoothed.TryGetValue((region.Sample, (int)alpha), out int[]? low) ? low : MakeLow(plan, source, alpha);
            }
        }

        private int[] MakeLow(Sf2Plan plan, int[] source, long alpha)
        {
            int[] low = plan.Bank.Smoothed(region.Sample, (int)alpha, () => AntiAlias(source, alpha, extraBits));
            plan.Smoothed[(region.Sample, (int)alpha)] = low;
            return low;
        }

        /// <summary>Gets the frame of the take the voice starts at.</summary>
        public int Start => start;

        /// <summary>Gets how many frames the voice gives in all (its note, its release and the end of the take, as <see cref="Reset"/> worked it out).</summary>
        public int Frames => frames;

        /// <summary>Gets how many frames the voice has given.</summary>
        public int Frame { get; private set; }

        /// <summary>Gets the pitch the note was struck with (for a live note off).</summary>
        public int Pitch => basePitch;

        /// <summary>Gets a value indicating whether the voice has ended (nothing more to add).</summary>
        public bool Done => done;

        /// <summary>Puts the voice back to before its first frame (a loop of the streaming twin); reads nothing new and makes nothing new but the note settings.</summary>
        public void Reset()
        {
            Frame = 0;
            done = false;
            pitch = basePitch;
            velocity = baseVelocity;
            duration = heldFor;
            if (region.Generators is { } fixedGens)
            {
                if (fixedGens[46] is >= 0 and <= 127) pitch = fixedGens[46];
                if (fixedGens[47] is >= 1 and <= 127) velocity = fixedGens[47];
            }

            // the settings of this note: the zone's generators with the modulators of its key and velocity (SF2 9.5); a zone made by hand keeps its own fields
            note = Sf2Program.Note(region, pitch, velocity, null, scratch);
            modelled = region.Generators is not null;
            // scale tuning (generator 56): cents per key away from the root; 0 plays every key at the root's pitch
            long ratioQ16 = InstrumentMath.CentsToRatioQ16((long)(pitch - region.Root) * note.ScaleTuning + note.TuneCents);
            stepQ16 = Math.Max(1, ratioQ16 * header.Rate / outputRate);
            int attack = modelled ? Sf2Program.Frames(note.VolAttackTc, (uint)outputRate) : checked((int)((long)region.Attack * outputRate / header.Rate));
            int decay = modelled ? Sf2Program.Frames(note.VolDecayTc, (uint)outputRate) : checked((int)((long)region.Decay * outputRate / header.Rate));
            // PR06: a per-note `rel` (0-5000 ms, -1 = the instrument's own default) replaces the SF2 region's own release time outright
            release = noteRel >= 0
                ? Math.Max(1, checked((int)((long)noteRel * outputRate / 1000)))
                : Math.Max(outputRate / 100, modelled ? Sf2Program.Frames(note.VolReleaseTc, (uint)outputRate) : checked((int)((long)region.Release * outputRate / header.Rate)));
            antiClickAttack = Math.Max(1, outputRate * 4 / 1000);
            envelope = new(attack, decay, modelled ? FixedAudio.GainFromDb(-Math.Clamp(note.VolSustainCb / 10, 0, 96)) : region.SustainQ15, release);
            modEnvelope = new(note.ModEnv, outputRate);
            loopUntilRelease = region.Generators is { } loopGens && loopGens[54] == 3;
            // the two LFOs of the zone: the modulation LFO moves pitch, filter and volume, the vibrato LFO the pitch; the modulation envelope can move the pitch too
            modLfo = new(note.Lfos.ModDelay, note.Lfos.ModFreq, outputRate);
            vibLfo = new(note.Lfos.VibDelay, note.Lfos.VibFreq, outputRate);
            lfoPitch = note.Lfos.ModToPitch != 0 || note.Lfos.VibToPitch != 0 || note.ModEnvToPitchCents != 0;
            lfoCents = 0;
            appliedLfoCents = int.MinValue;
            lfoVolumeQ15 = 32768;
            // a zone from a soundfont gets the SF2 volume envelope (delay, hold, a fall linear in decibels); a zone made by hand keeps the linear one
            volEnvelope = modelled
                ? new Sf2VolEnvelope(note.VolDelayTc, note.VolAttackTc, note.VolHoldTc, note.VolDecayTc, note.VolSustainCb, release, outputRate)
                : null;
            envGains = default;   // of the envelope before
            int noteOff = start + duration;
            eventIndex = lane?.LowerBound(start) ?? 0;
            if (lane is not null)
            {
                int stopIndex = lane.NextStop[eventIndex];
                if (stopIndex < lane.Events.Length && lane.Events[stopIndex].Sample < noteOff) noteOff = Math.Max(start + 1, lane.Events[stopIndex].Sample);
                int offIndex = lane.LowerBound(noteOff);
                if (lane.Before[offIndex].PedalDown)
                {
                    int releaseIndex = lane.NextRelease[offIndex];
                    if (releaseIndex < lane.Events.Length) noteOff = Math.Max(start + 1, lane.Events[releaseIndex].Sample);
                }

                // sostenuto (controller 66): pressed while this note sounds, it holds the note until it is let go (a note that starts while it is down is not held)
                for (int i = eventIndex; i < lane.Events.Length && lane.Events[i].Sample < noteOff; i++)
                {
                    MidiPerformanceEvent press = lane.Events[i];
                    if (press.Kind != SmfEventKind.ControlChange || press.Data1 != 66 || press.Data2 < 64) continue;
                    int up = length;
                    for (int j = i + 1; j < lane.Events.Length; j++)
                    {
                        MidiPerformanceEvent u = lane.Events[j];
                        if (u.Kind == SmfEventKind.ControlChange && (u.Data1 == 66 && u.Data2 < 64 || u.Data1 is 120 or 121 or 123)) { up = u.Sample; break; }
                    }

                    noteOff = Math.Max(noteOff, up);
                    break;
                }
            }

            duration = Math.Max(1, noteOff - start);
            chokeFade = Math.Max(1, outputRate / 200);   // a choked note fades out in 5 ms, so the cut does not click
            frames = Math.Min(Math.Min(length - Math.Max(0, start), checked(duration + release)), chokeAt == int.MaxValue ? int.MaxValue : chokeAt + chokeFade);
            phaseQ16 = (long)sampleStart << 16;
            velocityQ15 = GainOfAttenuation(note.AttenuationCb);
            referenceQ15 = velocityQ15;   // velocity and the zone without the controllers: the level reference of level auto
            zoneGainQ15 = modelled ? 32768 : region.GainQ15;   // a modelled zone has its own attenuation in the note already
            MidiControlLane.State initial = lane is null ? new MidiControlLane.State(127, 127, 8192, false) : lane.Before[eventIndex];
            // PR06: a per-note `fine` (-100..100 cents) sets the resting pitch bend before the note starts (the renderer's bend range is a
            // fixed +-200 cents, see bendCents below); an actual PitchBend event still overrides it below, unchanged.
            volume = initial.Volume;
            expression = initial.Expression;
            bend = noteFine != 0 && (initial.Bend - 8192) * 200 / 8192 == noteFine
                ? initial.Bend
                : noteFine != 0 ? Math.Clamp(8192 + noteFine * 8192 / 200, 0, 16383) : initial.Bend;
            appliedBend = int.MinValue;
            appliedGlide = int.MinValue;
            controls = lane?.Events ?? [];
            // controller 1 (modulation wheel) is vibrato up to 50 cents at 5 Hz; controller 74 (brightness, 64 = untouched) closes a one-pole low-pass below 64.
            // PR06: a per-note `cut` (0-100, 100 = open) sets the resting brightness before the note starts; an actual CC74 event still overrides it below, unchanged.
            modulation = 0;
            brightness = noteCut != 100 ? (int)Math.Clamp(64 + ((long)(noteCut - 100) * 64 / 100), 0, 64) : 64;
            appliedVibrato = int.MinValue;
            vibrato = 0;
            for (int c = 0; c < eventIndex && c < controls.Length; c++)
            {
                if (controls[c].Kind != SmfEventKind.ControlChange) continue;
                if (controls[c].Data1 == 1) modulation = controls[c].Data2;
                else if (controls[c].Data1 == 74) brightness = controls[c].Data2;
            }

            // A zone from a soundfont reads the controllers of its channel through its modulators (SF2 8.4 and its own): volume and expression lower the attenuation on
            // a concave curve, the modulation wheel deepens the vibrato LFO, the reverb and chorus controllers set the sends, and a soundfont's own controller modulators
            // (a modulation wheel that opens the filter, a breath controller) move the note while it sounds. The settings are read again when a controller changes.
            // the controllers of the channel as they stand when the note starts: the pitch-wheel range (RPN 0) for every zone, and for a zone from a soundfont everything its
            // modulators read (pressure, NRPN offsets); a zone made by hand does not read them otherwise
            channel.Clear();
            if (notePan != 0) channel.Cc[10] = (int)Math.Clamp(64 + ((long)notePan * 63 / 100), 1, 127);   // a per-note pan is the resting pan, as below
            for (int c = 0; c < eventIndex && c < controls.Length; c++) Feed(channel, controls[c].Kind, controls[c].Data1, controls[c].Data2, pitch);
            if (liveFrom is not null) StartFrom(liveFrom);   // a live voice: the controllers of its channel as they stand now
            // the soft pedal (controller 67) down when the note starts: 4 dB softer and, for a soundfont zone, an octave darker (MIDI leaves the amount to the instrument)
            int softValue = channel.Cc[67];
            for (int c = eventIndex; c < controls.Length && controls[c].Sample <= start; c++)
            {
                if (controls[c].Kind == SmfEventKind.ControlChange && controls[c].Data1 == 67) softValue = controls[c].Data2;   // pressed at the note's own start counts
            }

            softCb = softValue >= 64 ? 40 : 0;
            softCents = softCb > 0 ? 1200 : 0;
            velocityQ15 = GainOfAttenuation(note.AttenuationCb + softCb);
            channel.Cc[7] = volume;
            channel.Cc[11] = expression;
            channel.PitchWheel = bend;
            live = modelled ? channel : null;
            liveChanged = false;
            if (live is not null)
            {
                note = Sf2Program.Note(region, pitch, velocity, live, scratch);
                velocityQ15 = GainOfAttenuation(note.AttenuationCb + softCb);
                lfoPitch = note.Lfos.ModToPitch != 0 || note.Lfos.VibToPitch != 0 || note.ModEnvToPitchCents != 0;
            }

            lowpass = 0;
            // the low pass of the zone (initialFilterFc, generator 8, absolute cents), moved by the modulation envelope (generator 11, cents at its peak), with its
            // resonance (initialFilterQ, generator 9: the peak above the level below the cutoff, in centibels; 0 is no peak, a Butterworth). A two-pole state-variable
            // filter, 12 dB an octave as SF2 asks; as in FluidSynth a resonant filter is turned down by 1 / sqrt(Q), so the peak does not jump out. Open from 13500 cents.
            svfK = 1;
            svfGain = 1;
            svfA1 = 0;
            svfA2 = 0;
            svfA3 = 0;
            ic1 = 0;
            ic2 = 0;
            filterOn = false;
            filterCentsNow = int.MinValue;
            {
                double q = math.Pow(10, ((note.FilterQCb / 10.0) - 3.01) / 20);
                svfK = 1 / q;
                svfGain = q > 1 ? 1 / Math.Sqrt(q) : 1;
            }

            // pan: the pan generator of the zone plus controller 10 (64 is the middle). PR06: a per-note `pan` (-100..100) sets the resting pan
            // before the note starts; an actual CC10 event still overrides it below, unchanged.
            panController = notePan != 0 ? (int)Math.Clamp(64 + ((long)notePan * 63 / 100), 1, 127) : 64;
            for (int c = 0; c < eventIndex && c < controls.Length; c++)
            {
                if (controls[c].Kind == SmfEventKind.ControlChange && controls[c].Data1 == 10) panController = controls[c].Data2;
            }
        }

        /// <summary>
        /// The next frame of the voice. A sustain-looped sample keeps looping (its own designed, smooth loop seam) straight through the release: the frames are
        /// capped at duration + release and the envelope reaches exactly 0 by the end of it, so a bell or a pad never rings on (an earlier version left the loop at the
        /// note-off frame and clicked, 2026-10-15).
        /// </summary>
        /// <param name="f">What the voice adds at this frame (only when <see cref="Sf2Frame.Heard"/>).</param>
        /// <returns>False when the voice has ended (nothing was given).</returns>
        public bool Next(ref Sf2Frame f) => Next(ref f, lean: false);

        /// <summary>Steps the voice one frame, as <see cref="Next(ref Sf2Frame)"/>; <paramref name="lean"/> gives only the sound (<c>Left</c>, <c>Right</c>):
        /// the reference and the sends stay 0, for a reader that adds the sound alone (the live twin), which saves their sums on every frame.</summary>
        /// <param name="f">What the voice adds at this frame (only when <see cref="Sf2Frame.Heard"/>).</param>
        /// <param name="lean">Only the sound.</param>
        /// <returns>False when the voice has ended (nothing was given).</returns>
        public bool Next(ref Sf2Frame f, bool lean)
        {
            if (done || Frame >= frames)
            {
                done = true;
                return false;
            }

            int frame = Frame;
            int target = start + frame;
            if (target < 0 || target >= length)
            {
                Frame++;
                f.Heard = false;
                return true;
            }

            while (eventIndex < controls.Length && controls[eventIndex].Sample <= target)
            {
                MidiPerformanceEvent ev = controls[eventIndex++];
                Hear(ev.Kind, ev.Data1, ev.Data2);
            }

            // sample mode 3 (generator 54): loop while the key is held, then play on through the end of the sample
            bool looping = region.Loop && !(loopUntilRelease && frame >= duration);
            int sourceIndex = (int)(phaseQ16 >> 16);
            if (looping && sourceIndex >= loopEnd) { sourceIndex = loopStart; phaseQ16 = (long)sourceIndex << 16; }
            if (sourceIndex < sampleStart || sourceIndex >= sampleEnd)
            {
                done = true;
                return false;
            }

            int next = sourceIndex + 1;
            if (looping && next >= loopEnd) next = loopStart;
            else if (next >= sampleEnd) next = sampleEnd - 1;
            int fraction = (int)(phaseQ16 & 0xFFFF);
            long interpolated = ((long)read[sourceIndex] * (65536 - fraction) + (long)read[next] * fraction) >> 16;
            int env = volEnvelope is { } sf2Envelope ? sf2Envelope.Gain(frame, duration, ref envGains) : envelope.Gain(frame, duration);
            if (env == 0 && frame >= duration && volEnvelope is not null)
            {
                // the release only falls: from here on every sample is 0 (the last 6 dB of its 96 are under one step)
                done = true;
                return false;
            }

            if (frame < antiClickAttack) env = (int)((long)env * frame / antiClickAttack);
            if (frame >= chokeAt) env = (int)((long)env * Math.Max(0, chokeAt + chokeFade - frame) / chokeFade);
            if (!looping && sampleEnd - sourceIndex < tailFade) env = (int)((long)env * (sampleEnd - sourceIndex) / tailFade);
            if (brightness < 64)
            {
                long alpha = 2048 + ((long)brightness * brightness * (32768 - 2048) / (63 * 63));
                lowpass += (interpolated - lowpass) * alpha >> 15;
                interpolated = lowpass;
            }

            if ((frame & 15) == 0) Modulate(frame);
            if (filterOn)
            {
                double v3 = interpolated - ic2;
                double v1 = (svfA1 * ic1) + (svfA2 * v3);
                double v2 = ic2 + (svfA2 * ic1) + (svfA3 * v3);
                ic1 = (2 * v1) - ic1;
                ic2 = (2 * v2) - ic2;
                interpolated = (long)Math.Round(v2 * svfGain);
            }
            else
            {
                ic1 = 0;
                ic2 = interpolated;   // open: the filter follows the sound, so closing it again does not click
            }

            long sample = interpolated * velocityQ15 >> 15;
            sample >>= extraBits;   // 24-bit samples: back to the 16-bit scale after the filters had the low bits
            sample = sample * zoneGainQ15 >> 15;
            sample = sample * gainQ15 >> 15;
            sample = sample * env >> 15;
            if (lfoVolumeQ15 != 32768) sample = sample * lfoVolumeQ15 >> 15;
            int controllerGainQ15 = live is not null ? 32768 : volume * expression * 32768 / (127 * 127);   // a soundfont zone has volume and expression in its attenuation
            long voiced = sample * controllerGainQ15 / 32768;
            if (lean)
            {
                f.Heard = true;
                if (!stereo)
                {
                    f.Left = voiced;
                    f.Right = 0;
                }
                else
                {
                    int leanPosition = Math.Clamp(
                        (note.PanPermille * PanTable.Range / 500) + (live is not null ? 0 : (panController - 64) * PanTable.Range / 63), -PanTable.Range, PanTable.Range);
                    f.Left = voiced * PanTable.LeftGain(leanPosition) >> 15;
                    f.Right = voiced * PanTable.RightGain(leanPosition) >> 15;
                }

                f.ReferenceLeft = f.ReferenceRight = f.SendLeft = f.SendRight = f.ChorusLeft = f.ChorusRight = 0;
                Advance(frame, target);
                return true;
            }

            long referenceSample = sample;
            bool apart = referenceQ15 != velocityQ15 || controllerGainQ15 != 32768;
            if (apart)
            {
                referenceSample = (interpolated * referenceQ15 >> 15) >> extraBits;
                referenceSample = referenceSample * zoneGainQ15 >> 15;
                referenceSample = referenceSample * gainQ15 >> 15;
                referenceSample = referenceSample * env >> 15;
                if (lfoVolumeQ15 != 32768) referenceSample = referenceSample * lfoVolumeQ15 >> 15;
            }

            int reverbSend = note.ReverbPermille, chorusSend = note.ChorusPermille;
            f.Heard = true;
            if (!stereo)
            {
                f.Left = voiced;
                f.ReferenceLeft = referenceSample;
                f.SendLeft = reverbSend > 0 ? voiced * reverbSend / 1000 : 0;
                f.ChorusLeft = chorusSend > 0 ? voiced * chorusSend / 1000 : 0;
                f.Right = f.ReferenceRight = f.SendRight = f.ChorusRight = 0;
            }
            else
            {
                // a soundfont zone has controller 10 in its pan through its modulator; a zone made by hand adds it here
                int position = Math.Clamp(
                    (note.PanPermille * PanTable.Range / 500) + (live is not null ? 0 : (panController - 64) * PanTable.Range / 63), -PanTable.Range, PanTable.Range);
                long left = voiced * PanTable.LeftGain(position) >> 15, rightSide = voiced * PanTable.RightGain(position) >> 15;
                f.Left = left;
                f.Right = rightSide;
                f.ReferenceLeft = apart ? referenceSample * PanTable.LeftGain(position) >> 15 : left;
                f.ReferenceRight = apart ? referenceSample * PanTable.RightGain(position) >> 15 : rightSide;
                f.SendLeft = reverbSend > 0 ? left * reverbSend / 1000 : 0;
                f.SendRight = reverbSend > 0 ? rightSide * reverbSend / 1000 : 0;
                f.ChorusLeft = chorusSend > 0 ? left * chorusSend / 1000 : 0;
                f.ChorusRight = chorusSend > 0 ? rightSide * chorusSend / 1000 : 0;
            }

            Advance(frame, target);
            return true;
        }

        // one event of the channel while the note sounds (a take reads them from its lane, a live voice gets them from the keyboard)
        private void Hear(SmfEventKind kind, int data1, int data2)
        {
            if (kind == SmfEventKind.PitchBend) bend = data1 | data2 << 7;
            else if (kind != SmfEventKind.ControlChange) { }
            else if (data1 == 7) volume = data2;
            else if (data1 == 11) expression = data2;
            else if (data1 == 1) modulation = data2;
            else if (data1 == 74) brightness = data2;
            else if (data1 == 10) panController = data2;
            else if (data1 == 121) { volume = 127; expression = 127; bend = 8192; modulation = 0; brightness = 64; }
            Feed(channel, kind, data1, data2, pitch);
            if (live is not null) liveChanged = true;
        }

        // the end of a step: the vibrato of the modulation wheel, the pitch when it moved, the phase on, the age on
        private void Advance(int frame, int target)
        {
            if (live is null && modulation > 0 && frame % 32 == 0)   // a zone made by hand: the modulation wheel is a vibrato of up to 50 cents at 5 Hz
            {
                int p = (int)((long)frame * 5 * 1024 / outputRate % 1024);
                int triangle = p < 512 ? p - 256 : 768 - p;   // -256..256
                vibrato = modulation * 50 / 127 * triangle / 256;
            }
            else if (modulation == 0 || live is not null)
            {
                vibrato = 0;
            }

            int glideCents = slidePath is null ? 0 : NoteGlide.Cents(pitch, target, slidePath);
            if (bend != appliedBend || vibrato != appliedVibrato || glideCents != appliedGlide || lfoCents != appliedLfoCents)
            {
                // the pitch wheel: a soundfont zone has it in its tuning through its modulator (with the range of RPN 0), a zone made by hand bends here by that range
                int bendCents = (live is not null ? 0 : (bend - 8192) * channel.BendRangeCents / 8192) + vibrato + glideCents + lfoCents;
                appliedVibrato = vibrato;
                appliedLfoCents = lfoCents;
                long bentRatioQ16 = InstrumentMath.CentsToRatioQ16((long)(pitch - region.Root) * note.ScaleTuning + note.TuneCents + bendCents);
                stepQ16 = Math.Max(1, bentRatioQ16 * header.Rate / outputRate);
                appliedBend = bend;
                appliedGlide = glideCents;
            }

            phaseQ16 += liveRatioQ16 == 65536 ? stepQ16 : stepQ16 * liveRatioQ16 >> 16;   // 65536 in every take: only a live wheel moves it
            Frame++;
        }

        // every 16 frames: the settings again after a controller changed, the LFOs and the modulation envelope on pitch, volume and the filter
        private void Modulate(int frame)
        {
            if (liveChanged && live is not null)
            {
                // a controller changed: the settings of the note again, with what they move while it sounds (level, tuning, filter and resonance, LFO depths)
                liveChanged = false;
                Sf2NoteSettings previous = note;
                note = Sf2Program.Note(region, pitch, velocity, live, scratch);
                velocityQ15 = GainOfAttenuation(note.AttenuationCb + softCb);
                // times that a modulator moved: the LFOs keep their phase, the envelopes change only the phases still to come (SF2 leaves this to the player; FluidSynth does the same)
                if (note.Lfos != previous.Lfos)
                {
                    modLfo = modLfo.Retuned(new Sf2Lfo(note.Lfos.ModDelay, note.Lfos.ModFreq, outputRate), frame);
                    vibLfo = vibLfo.Retuned(new Sf2Lfo(note.Lfos.VibDelay, note.Lfos.VibFreq, outputRate), frame);
                }

                if (note.ModEnv != previous.ModEnv) modEnvelope = modEnvelope.Following(new Sf2ModEnvelope(note.ModEnv, outputRate), frame, duration);
                bool timesMoved = (note.VolDelayTc, note.VolAttackTc, note.VolHoldTc, note.VolDecayTc, note.VolSustainCb)
                    != (previous.VolDelayTc, previous.VolAttackTc, previous.VolHoldTc, previous.VolDecayTc, previous.VolSustainCb);
                if (volEnvelope is { } current && timesMoved)
                {
                    Sf2VolEnvelope moved = new(note.VolDelayTc, note.VolAttackTc, note.VolHoldTc, note.VolDecayTc, note.VolSustainCb, release, outputRate);
                    volEnvelope = current.Following(moved, frame, duration);
                    envGains = default;
                }

                lfoPitch = note.Lfos.ModToPitch != 0 || note.Lfos.VibToPitch != 0 || note.ModEnvToPitchCents != 0;
                if (!lfoPitch) lfoCents = 0;
                if (note.Lfos.ModToVolume == 0) lfoVolumeQ15 = 32768;
                double liveQ = math.Pow(10, ((note.FilterQCb / 10.0) - 3.01) / 20);
                svfK = 1 / liveQ;
                svfGain = liveQ > 1 ? 1 / Math.Sqrt(liveQ) : 1;
                filterCentsNow = int.MinValue;
                appliedBend = int.MinValue;
            }

            int modLfoNow = modLfo.At(frame);
            if (lfoPitch)
            {
                lfoCents = (int)(((long)note.Lfos.ModToPitch * modLfoNow + (long)note.Lfos.VibToPitch * vibLfo.At(frame)
                    + (long)note.ModEnvToPitchCents * modEnvelope.Level(frame, duration)) / 32768);
            }

            // as FluidSynth: the attenuation swings by the LFO times -amount (a tremolo)
            if (note.Lfos.ModToVolume != 0) lfoVolumeQ15 = Sf2VolEnvelope.GainOfCb(-(long)note.Lfos.ModToVolume * modLfoNow / 32768);
            int cents = note.FilterCents - (modelled ? softCents : 0) + (int)((long)note.ModEnvToFilterCents * modEnvelope.Level(frame, duration) / 32768)
                + (int)((long)note.Lfos.ModToFilter * modLfoNow / 32768);
            if (cents != filterCentsNow)
            {
                filterCentsNow = cents;
                SetFilter(cents);
            }
        }

        private void SetFilter(int cents)
        {
            bool kept = cents is >= 0 and < Sf2Plan.CutoffCents;
            double g = kept ? cutoffs[cents] : 0;
            if (g == 0)
            {
                double hz = 8.176 * math.Pow(2, cents / 1200.0);
                g = cents >= Sf2Plan.CutoffCents || hz >= outputRate * 0.45 ? -1 : math.Tan(Math.PI * hz / outputRate);
                if (kept) cutoffs[cents] = g;
            }

            if (g < 0) { filterOn = false; return; }
            svfA1 = 1 / (1 + (g * (g + svfK)));
            svfA2 = g * svfA1;
            svfA3 = g * svfA2;
            filterOn = true;
        }

        // the attenuation of the note in centibels (the zone and its velocity modulators; the default one is velocity to attenuation, concave, about 40 log10(v/127) dB) as a gain
        private static int GainOfAttenuation(int centibels) => (int)(InstrumentMath.CentsToRatioQ16(-((long)centibels * 199315 / 10000)) >> 1);

        /// <summary>One event of the channel into its controllers: control changes (with RPN, NRPN and reset), the pitch wheel, channel pressure; key pressure only for this key.</summary>
        private static void Feed(Sf2Controllers controllers, SmfEventKind kind, int data1, int data2, int key)
        {
            switch (kind)
            {
                case SmfEventKind.ControlChange: controllers.Control(data1, data2); break;
                case SmfEventKind.PitchBend: controllers.PitchWheel = data1 | data2 << 7; break;
                case SmfEventKind.ChannelPressure: controllers.ChannelPressure = data1; break;
                case SmfEventKind.PolyphonicPressure when data1 == key: controllers.PolyPressure = data2; break;
            }
        }

        /// <summary>Four one-pole low passes in a row over a whole sample (the anti-alias filter of a note read faster than the output rate).</summary>
        private static int[] AntiAlias(int[] source, long alpha, int extraBits)
        {
            int[] y = new int[source.Length];
            int top = short.MaxValue << extraBits, bottom = short.MinValue << extraBits;
            long a = 0, b = 0, c = 0, d = 0;
            for (int i = 0; i < source.Length; i++)
            {
                a += alpha * (source[i] - a) >> 15;
                b += alpha * (a - b) >> 15;
                c += alpha * (b - c) >> 15;
                d += alpha * (c - d) >> 15;
                y[i] = (int)Math.Clamp(d, bottom, top);
            }

            return y;
        }
    }
}
