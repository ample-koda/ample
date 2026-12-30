using System.Buffers;
using Ample.Audio.Engine;
using Ample.Audio.Random;

namespace Ample.Audio.Voice;

public static partial class Oscillators
{
    /// <summary>
    /// The most frames a <see cref="Run"/> reads ahead of the frames it gives: the pitch and the lanes at a frame up to this many frames after the last frame asked for
    /// must be ready (the high quality runs <see cref="DecimationPad"/> frames ahead of what it writes, and an oscillator a later one syncs to keeps pace with it).
    /// </summary>
    internal const int RunAhead = DecimationPad + 1;

    /// <summary>
    /// The oscillators of one note as a run that can go on (the live twin, plan instrument-depth ID15): <see cref="Next"/> gives the next frames, with the state of
    /// every phase, noise, sample place and decimation filter kept between calls, so any split of the note into calls gives the samples of one call over the whole
    /// note, bit for bit. <see cref="RenderInto"/> is one call over every frame. The pitch and the lanes are read at frames of the note (lane index = frame -
    /// <see cref="OscillatorLanes.Base"/>), up to <see cref="RunAhead"/> frames after the last frame asked for.
    /// </summary>
    internal sealed class Run : IDisposable
    {
        private readonly IReadOnlyList<OscillatorSpec> oscillators;
        private readonly long length;
        private readonly int sampleRate, capacity;
        private readonly int[]? groups;
        private readonly IReadOnlyDictionary<int, SampleRecording>? samples;
        private readonly Osc[] oscs;
        private long outFrom;   // the frame index 0 of the windows stands for
        private bool started;

        /// <summary>Initializes a new instance of the <see cref="Run"/> class.</summary>
        /// <param name="oscillators">The oscillators.</param>
        /// <param name="length">The frames of the note (the pitch and the lanes are read at most at the last one), or <see cref="long.MaxValue"/> when not known.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="seed">The seed of the note.</param>
        /// <param name="startFrame">The frame of the song the note starts at.</param>
        /// <param name="tables">Wavetables by name, or null.</param>
        /// <param name="samples">Samples by oscillator index, or null.</param>
        /// <param name="groups">The filter group of each oscillator, or null.</param>
        /// <param name="maxFrames">The most frames one <see cref="Next"/> gives.</param>
        public Run(
            IReadOnlyList<OscillatorSpec> oscillators, long length, int sampleRate, ulong seed, long startFrame, IReadOnlyDictionary<string, Wavetable>? tables,
            IReadOnlyDictionary<int, SampleRecording>? samples, int[]? groups, int maxFrames)
        {
            ArgumentNullException.ThrowIfNull(oscillators);
            long work = NoteWork(oscillators);
            if (work > Ample.Language.VoiceLimits.MaxProduct)
            {
                throw new ArgumentException($"One note asks for {work} oscillator voices (unison and oversampling counted), more than {Ample.Language.VoiceLimits.MaxProduct}.", nameof(oscillators));
            }

            this.oscillators = oscillators;
            this.length = length;
            this.sampleRate = sampleRate;
            this.groups = groups;
            this.samples = samples;
            capacity = Math.Max(1, maxFrames) + RunAhead;
            oscs = new Osc[oscillators.Count];
            for (int i = 0; i < oscillators.Count; i++)
            {
                OscillatorSpec o = oscillators[i];
                if (o.SyncTo >= i || o.RingWith >= i || o.AmWith >= i) throw new ArgumentException($"Oscillator {i + 1} can only use an earlier oscillator for sync, ring or AM.", nameof(oscillators));
                oscs[i] = new Osc(o, i, seed, startFrame, tables, capacity);
            }
        }

        /// <summary>Gives the frames from <paramref name="from"/> on (the frame after the last call, 0 at the first), added to nothing: the outputs are overwritten.</summary>
        /// <param name="from">The first frame of the note to give.</param>
        /// <param name="frames">How many frames, at most the maxFrames of the run.</param>
        /// <param name="pitch">The pitch at a frame of the note.</param>
        /// <param name="lanes">The lanes, or null.</param>
        /// <param name="left">The left output from index 0.</param>
        /// <param name="right">The right output.</param>
        /// <param name="left2">The left output of group 1, or null.</param>
        /// <param name="right2">The right output of group 1, or null.</param>
        public void Next(long from, int frames, Func<long, double> pitch, OscillatorLanes? lanes, double[] left, double[] right, double[]? left2, double[]? right2)
        {
            if (frames + RunAhead > capacity) throw new ArgumentException("More frames than the run was made for.", nameof(frames));
            if (started && from != outFrom) throw new ArgumentException("A run goes on from the frame after the last call.", nameof(from));
            if (!started)
            {
                for (int i = 0; i < oscs.Length; i++) oscs[i].Start(pitch, sampleRate);
                started = true;
            }

            Array.Clear(left, 0, frames);
            Array.Clear(right, 0, frames);
            if (left2 is not null && right2 is not null)
            {
                Array.Clear(left2, 0, frames);
                Array.Clear(right2, 0, frames);
            }

            long outEnd = from + frames;
            for (int i = 0; i < oscs.Length; i++)
            {
                OscillatorSpec o = oscillators[i];
                Osc s = oscs[i];
                s.Generate(this, i, outEnd, pitch, lanes);
                double level = EngineMath.Exp10(o.LevelDb / 20) * (o.Invert ? -1 : 1);
                bool second = groups is not null && left2 is not null && right2 is not null && groups[i] == 1;
                double[]? laneLevel = lanes?.LevelDb[i], laneRing = lanes?.Ring[i], laneAm = lanes?.Am[i];
                long lb = lanes?.Base ?? 0;
                for (int f = 0; f < frames; f++)
                {
                    long t = from + f;
                    int li = (int)(t - lb);
                    double gain = laneLevel is null ? level : EngineMath.Exp10(laneLevel[li] / 20) * (o.Invert ? -1 : 1);
                    if (o.RingWith >= 0) gain *= RingMod.Gain(oscs[o.RingWith].Centre[f], Math.Clamp(laneRing?[li] ?? o.RingMix, 0, 100) / 100);
                    if (o.AmWith >= 0 && o.AmMode == "bipolar")
                        gain *= 1 + (Math.Clamp(laneAm?[li] ?? o.AmDepth, 0, 100) / 100 * oscs[o.AmWith].Centre[f] * (oscillators[o.AmWith].Invert ? -1 : 1));
                    else if (o.AmWith >= 0) gain *= RingMod.Gain((oscs[o.AmWith].Centre[f] + 1) / 2, Math.Clamp(laneAm?[li] ?? o.AmDepth, 0, 100) / 100);
                    if (o.Mute) continue;
                    if (second)
                    {
                        left2![f] += s.L[f] * gain;
                        right2![f] += s.R[f] * gain;
                    }
                    else
                    {
                        left[f] += s.L[f] * gain;
                        right[f] += s.R[f] * gain;
                    }
                }
            }

            // the windows move on: what was made ahead of the frames given (an oscillator without oversampling runs as far ahead as one with) is kept
            for (int i = 0; i < oscs.Length; i++) oscs[i].Shift(frames);
            outFrom = outEnd;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            foreach (Osc s in oscs) s.Dispose();
        }

        // one oscillator: its unison voices and the windows of its output (L, R, the centre voice) and of the places its centre voice wraps
        private sealed class Osc : IDisposable
        {
            public readonly double[] L, R, Centre;
            public readonly bool[] Wrap;
            private readonly OscillatorSpec o;
            private readonly UnisonSpec u;
            private readonly Wavetable? table;
            private readonly Voice[] voices;
            private readonly int pad, factor;
            private readonly bool bandLimit, nectar, split;
            private readonly double norm, rightRatio;
            private readonly long startFrame;
            private long outMade;   // output frames up to here are cleared and summed by every voice
            private long wrapFrom;   // the frame Wrap[0] stands for
            private long outBase;   // the frame L[0] stands for

            public Osc(OscillatorSpec o, int i, ulong seed, long startFrame, IReadOnlyDictionary<string, Wavetable>? tables, int capacity)
            {
                this.o = o;
                this.startFrame = startFrame;
                u = o.Unison ?? new UnisonSpec();
                double[] offsets = UnisonOffsets(u.Voices, u.Curve);
                factor = o.Quality == "high" ? 4 : 1;
                bandLimit = o.Quality != "draft";
                table = o.Wave == "wavetable" ? (tables is not null && tables.TryGetValue(o.Table, out Wavetable? t) ? t : Wavetable.Named(o.Table)) : null;
                norm = 1 / Math.Sqrt(offsets.Length);
                split = o.RightDiffers;
                rightRatio = o.RightDetune == 0 ? 1 : EngineMath.Exp2(o.RightDetune / 1200);
                nectar = o.Quality == "nectar" && o.Wave is "saw" or "square" or "triangle";
                pad = factor > 1 ? DecimationPad : 0;
                L = ArrayPool<double>.Shared.Rent(capacity);
                R = ArrayPool<double>.Shared.Rent(capacity);
                Centre = ArrayPool<double>.Shared.Rent(capacity);
                Wrap = ArrayPool<bool>.Shared.Rent(capacity);
                Array.Clear(L, 0, capacity);
                Array.Clear(R, 0, capacity);
                Array.Clear(Centre, 0, capacity);
                Array.Clear(Wrap, 0, capacity);
                voices = new Voice[offsets.Length];
                for (int v = 0; v < offsets.Length; v++) voices[v] = new Voice(offsets[v], v, offsets.Length, i, seed, this);
            }

            // the start phases (a free phase runs on the song clock, from the pitch at the first frame)
            public void Start(Func<long, double> pitch, int sampleRate)
            {
                foreach (Voice v in voices) v.Start(this, pitch, sampleRate);
            }

            public void Generate(Run run, int index, long outEnd, Func<long, double> pitch, OscillatorLanes? lanes)
            {
                // every oscillator runs to the same place ahead, so one that a later oscillator syncs to has its wraps ready
                long target = Math.Min(outEnd + DecimationPad, run.length == long.MaxValue ? long.MaxValue : run.length + pad);
                long madeTo = Math.Max(outMade, Math.Min(target - pad, run.length == long.MaxValue ? long.MaxValue : run.length));
                for (long t = outMade; t < madeTo; t++)
                {
                    int w = (int)(t - outBase);
                    L[w] = 0;
                    R[w] = 0;
                    Centre[w] = 0;
                }

                for (long g = Math.Max(wrapFrom, voices[0].G); g < target; g++) Wrap[(int)(g - wrapFrom)] = false;
                foreach (Voice v in voices) v.Generate(run, this, index, target, pitch, lanes);
                outMade = madeTo;
            }

            public void Shift(int frames)
            {
                int keep = (int)Math.Max(0, outMade - (outBase + frames));
                if (keep > 0)
                {
                    Array.Copy(L, frames, L, 0, keep);
                    Array.Copy(R, frames, R, 0, keep);
                    Array.Copy(Centre, frames, Centre, 0, keep);
                }

                outBase += frames;
                long wrapEnd = voices[0].G;
                int wrapKeep = (int)Math.Max(0, wrapEnd - (wrapFrom + frames));
                if (wrapKeep > 0) Array.Copy(Wrap, frames, Wrap, 0, wrapKeep);
                wrapFrom += frames;
            }

            public void Dispose()
            {
                ArrayPool<double>.Shared.Return(L);
                ArrayPool<double>.Shared.Return(R);
                ArrayPool<double>.Shared.Return(Centre);
                ArrayPool<bool>.Shared.Return(Wrap);
                foreach (Voice v in voices) v.Dispose();
            }

            // one unison voice of the oscillator: its phases, noise, sample place and decimation history
            private sealed class Voice : IDisposable
            {
                private readonly double x, gl, gr, side;
                private readonly int v, voiceCount;
                private readonly StableRng rng;
                private readonly double[]? history, historyR;
                private readonly double offset;
                private readonly ulong rightSeed;
                private double phase, phaseR, samplePos;
                private NoiseState noise;
                private int head;

                public Voice(double x, int v, int voiceCount, int i, ulong seed, Osc osc)
                {
                    OscillatorSpec o = osc.o;
                    UnisonSpec u = osc.u;
                    this.x = x;
                    this.v = v;
                    this.voiceCount = voiceCount;
                    offset = (x * u.Detune / 100) + (x * u.PitchSpread * 12);
                    double place = Math.Clamp((o.Pan / 100) + (x * u.Spread / 100), -1, 1);
                    side = v == voiceCount / 2 || voiceCount == 1 ? 1 : Math.Clamp(u.Blend, 0, 100) / 100;
                    gl = EngineMath.Cos((place + 1) * Math.PI / 4) * Math.Sqrt(2);
                    gr = EngineMath.Sin((place + 1) * Math.PI / 4) * Math.Sqrt(2);
                    rng = new(seed ^ ((ulong)(i + 1) * 0x9E3779B97F4A7C15UL) ^ ((ulong)(v + 1) * 0xC2B2AE3D27D4EB4FUL));
                    if (osc.factor > 1)
                    {
                        history = ArrayPool<double>.Shared.Rent(Decimation.Length);
                        Array.Clear(history, 0, Decimation.Length);
                        if (osc.split)
                        {
                            historyR = ArrayPool<double>.Shared.Rent(Decimation.Length);
                            Array.Clear(historyR, 0, Decimation.Length);
                        }
                    }

                    // the right channel's random phase draws from its own generator, made here as RenderInto made it
                    rightSeed = seed ^ ((ulong)(i + 1) * 0xD6E8FEB86659FD93UL) ^ ((ulong)(v + 1) * 0xA0761D6478BD642FUL);
                }

                // the next generator step (a frame of the note, or of its read-ahead in the high quality)
                public long G { get; private set; }

                public void Start(Osc osc, Func<long, double> pitch, int sampleRate)
                {
                    OscillatorSpec o = osc.o;
                    UnisonSpec u = osc.u;
                    phase = o.Phase / 360;
                    if (o.PhaseMode == "random" || (voiceCount > 1 && u.Phase == "random" && v != voiceCount / 2)) phase = Unit(rng);
                    if (o.PhaseMode == "free") phase += osc.startFrame * Frequency(o, pitch(0), offset) / sampleRate;
                    phase -= Math.Floor(phase);
                    phaseR = phase + (o.RightPhase / 360);
                    if (o.RightRandom > 0)
                    {
                        StableRng rightRng = new(rightSeed);
                        phaseR += Unit(rightRng) * Math.Clamp(o.RightRandom, 0, 100) / 100;
                    }

                    phaseR -= Math.Floor(phaseR);
                }

                public void Generate(Run run, Osc osc, int i, long target, Func<long, double> pitch, OscillatorLanes? lanes)
                {
                    OscillatorSpec o = osc.o;
                    UnisonSpec u = osc.u;
                    int factor = osc.factor, pad = osc.pad, sampleRate = run.sampleRate;
                    long frames = run.length;
                    double[]? laneSemis = lanes?.Pitch[i], laneCents = lanes?.Fine[i], laneDetune = lanes?.Detune[i], lanePitchSpread = lanes?.PitchSpread[i];
                    double[]? lanePan = lanes?.Pan[i], laneSpread = lanes?.Spread[i], laneBlend = lanes?.Blend[i], laneWidth = lanes?.Width[i];
                    double[]? lanePosition = lanes?.Position[i], lanePhase = lanes?.Phase[i];
                    long lb = lanes?.Base ?? 0;
                    bool placeMoves = lanePan is not null || laneSpread is not null;
                    bool split = osc.split, nectar = osc.nectar, centred = o.Centred && o.Wave == "pulse";
                    Wavetable? table = osc.table;
                    double pitchBefore = double.NaN, offsetBefore = 0, hzBefore = 0;   // a held note asks for the same frequency at every frame
                    for (long f = G; f < target; f++)
                    {
                        long at0 = Math.Min(f, frames - 1);
                        int li = (int)(at0 - lb);
                        double frameOffset = laneDetune is null && lanePitchSpread is null
                            ? offset
                            : (x * (laneDetune?[li] ?? u.Detune) / 100) + (x * (lanePitchSpread?[li] ?? u.PitchSpread) * 12);
                        double pitchNow = pitch(at0);
                        if (laneSemis is not null || laneCents is not null)
                        {
                            hzBefore = Frequency(o, laneSemis?[li] ?? o.Semitones, laneCents?[li] ?? o.Cents, pitchNow, frameOffset);
                        }
                        else if (pitchNow != pitchBefore || frameOffset != offsetBefore)
                        {
                            (pitchBefore, offsetBefore, hzBefore) = (pitchNow, frameOffset, Frequency(o, pitchNow, frameOffset));
                        }

                        double hz = hzBefore;
                        double sum = 0, sumR = 0;
                        int points = nectar ? NectarPoints(hz) : 1;
                        double widthNow = laneWidth?[li] ?? o.PulseWidth, positionNow = lanePosition?[li] ?? o.TablePosition;
                        double phaseShift = lanePhase is null ? 0 : (lanePhase[li] - o.Phase) / 360;
                        double dt = hz / sampleRate / factor;
                        for (int k = 0; k < factor; k++)
                        {
                            if (o.SyncTo >= 0 && f < frames && run.oscs[o.SyncTo].WrapAt(f) && k == 0)
                            {
                                phase = 0;
                                phaseR = o.RightPhase / 360;
                            }

                            double s, sR = 0;
                            switch (o.Wave)
                            {
                                case "white" or "pink" or "brown":
                                    s = noise.Next(o.Wave, rng);
                                    break;
                                case "sample":
                                    {
                                        SampleRecording? file = run.samples is not null && run.samples.TryGetValue(i, out SampleRecording? d) ? d : null;
                                        s = SampleAt(file?.Frames, samplePos);
                                        samplePos += hz / (440 * EngineMath.Exp2((o.RootNote - 69) / 12.0) * factor) * (file?.Speed(sampleRate) ?? 1);
                                        break;
                                    }

                                default:
                                    {
                                        double read = phase + phaseShift;
                                        double at = phaseShift == 0 ? phase : read - Math.Floor(read);
                                        s = nectar ? NectarShape(o.Wave, at, dt, points, f == 0 && o.Phase == 0) : Shape(o.Wave, at, dt, table, osc.bandLimit, widthNow, positionNow);
                                        if (split)
                                        {
                                            double readR = phaseR + phaseShift, atR = readR - Math.Floor(readR), dtR = dt * osc.rightRatio;
                                            sR = nectar
                                                ? NectarShape(o.Wave, atR, dtR, points, f == 0 && o.RightPhase == 0 && o.Phase == 0)
                                                : Shape(o.Wave, atR, dtR, table, osc.bandLimit, widthNow, positionNow);
                                        }
                                    }

                                    break;
                            }

                            if (split && o.Wave is "white" or "pink" or "brown" or "sample") sR = s;
                            if (historyR is not null) historyR[head] = sR;
                            else sumR += sR;

                            if (history is not null)
                            {
                                history[head] = s;
                                head = (head + 1) % Decimation.Length;
                            }
                            else
                            {
                                sum += s;
                            }

                            if (split)
                            {
                                phaseR += dt * osc.rightRatio;
                                if (phaseR >= 1) phaseR -= Math.Floor(phaseR);
                            }

                            phase += dt;
                            if (phase >= 1)
                            {
                                phase -= Math.Floor(phase);
                                if (v == voiceCount / 2 && f < frames) osc.Wrap[(int)(f - osc.wrapFrom)] = true;
                            }
                        }

                        long outAt = f - pad;
                        if (outAt < 0) continue;
                        double value = sum, valueR = sumR;
                        if (history is not null)
                        {
                            value = 0;
                            for (int j = 0; j < Decimation.Length; j++) value += Decimation[j] * history[(head + j) % Decimation.Length];
                        }

                        if (historyR is not null)
                        {
                            valueR = 0;
                            for (int j = 0; j < Decimation.Length; j++) valueR += Decimation[j] * historyR[(head + j) % Decimation.Length];
                        }

                        if (!split) valueR = value;
                        int lo = (int)(outAt - lb);
                        double sideNow = laneBlend is not null && !(v == voiceCount / 2 || voiceCount == 1) ? Math.Clamp(laneBlend[lo], 0, 100) / 100 : side;
                        double gainL = gl, gainR = gr;
                        if (placeMoves)
                        {
                            double placeNow = Math.Clamp(((lanePan?[lo] ?? o.Pan) / 100) + (x * (laneSpread?[lo] ?? u.Spread) / 100), -1, 1);
                            gainL = EngineMath.Cos((placeNow + 1) * Math.PI / 4) * Math.Sqrt(2);
                            gainR = EngineMath.Sin((placeNow + 1) * Math.PI / 4) * Math.Sqrt(2);
                        }

                        int w = (int)(outAt - osc.outBase);
                        if (v == voiceCount / 2) osc.Centre[w] += value;
                        if (centred)
                        {
                            double average = PulseOffset(laneWidth?[lo] ?? o.PulseWidth);
                            value -= average;
                            valueR -= average;
                        }

                        osc.L[w] += value * osc.norm * sideNow * gainL;
                        osc.R[w] += valueR * osc.norm * sideNow * gainR;
                    }

                    G = Math.Max(G, target);
                }

                public void Dispose()
                {
                    if (history is not null) ArrayPool<double>.Shared.Return(history);
                    if (historyR is not null) ArrayPool<double>.Shared.Return(historyR);
                }
            }

            public bool WrapAt(long f) => f >= wrapFrom && f - wrapFrom < Wrap.Length && Wrap[(int)(f - wrapFrom)];
        }
    }
}
