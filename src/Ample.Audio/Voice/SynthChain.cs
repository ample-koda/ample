using System.Buffers;
using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

public static partial class SynthEngine
{
    /// <summary>
    /// One chain of a synth 2.0 voice (the stretches of one voice that share an envelope start) as a run that goes on (plan instrument-depth ID15): the matrix, the
    /// envelopes, the LFOs, the oscillators, the operators, the DC blocker, the filters, the shaper and the amplifier keep their state between calls, so any split
    /// of the chain into calls adds the samples of one call over the whole chain, bit for bit. The build renders a chain in one call. The control values (matrix
    /// lanes, pitch, amplifier level) are worked out <see cref="Oscillators.RunAhead"/> frames ahead of the frames given, for the read-ahead of the high quality.
    /// </summary>
    private sealed partial class ChainVoice : IDisposable
    {
        private readonly Prepared p;
        private readonly SynthPatch patch;
        private readonly List<int> chain;
        private readonly EnvelopeSpec amp;
        private readonly long from, length, lastEnd, declick, envStart;
        private readonly double startLevel;
        private readonly int rate, capacity;
        private readonly (int, int, int, int) counts;
        private readonly List<double[]> rented = [];
        private readonly int[] segAt;
        private readonly double[] randoms;   // the random source of the note of each segment of the chain

        // the control pass
        private readonly double[] values = new double[ModSources.All.Count];
        private readonly EnvDef?[] envs;
        private readonly Modulators.PreparedLfo?[] lfos;
        private readonly double[] depth = new double[8];
        private readonly ModMatrix matrix;
        private readonly (int Index, int Number)[] ccUsed;
        private readonly Dictionary<string, double[]> offsets = [];
        private readonly double[][] laneOf;
        private readonly double[] pitchOf, ampLevel;
        private readonly int[] depthAt = new int[8];
        private readonly ModDestination?[] depthDest = new ModDestination?[8];
        private int at, randomOf = -1, filled = -1;
        private double random;
        private long ctrlBase, ctrlMade;   // frames of the chain: the windows start at ctrlBase, the control values are made up to ctrlMade

        // the sound
        private readonly OscillatorLanes lanes;
        private readonly List<(double[] Target, double[] Source, ModDestination Dest, double Base, Turn? Turned)> laneFills = [];
        private readonly Oscillators.Run osc;
        private readonly FmOperators.Run? fm;
        private readonly double[]? ampPitch;
        private readonly ModDestination ampPitchDest;
        private readonly Func<long, double> pitch;
        private readonly Func<long, FmFrame> fmAt;
        private readonly double[] oscLeft, oscRight, secondLeft, secondRight;
        private readonly double[]? directLeft, directRight;
        private readonly double pole;
        private readonly double[] dcX = new double[4], dcY = new double[4];
        private readonly int fc;
        private readonly FilterBank? bankL, bankR;
        private readonly double[] cutoffs, resonances;
        private readonly (double[]? Cut, double[]? Res, double[]? Drive, double[]? Gain, double[]? Vowel)[] moved;
        private readonly (ModDestination? Cut, ModDestination? Res, ModDestination? Drive, ModDestination? Gain, ModDestination? Vowel)[] movedDest;
        private readonly double[]? shapeDrive, shapeBias, shapeMix, mixLane, levelLane, panLane;
        private readonly bool shapeMoves, shapeAfter;
        private readonly Waveshaper? shapeL, shapeR;
        private readonly ModDestination shapeDriveDest, shapeBiasDest, shapeMixDest;
        private readonly ModDestination? mixDest, levelDest, panDest;
        private readonly double gain;
        private readonly (double[]? Cut, double[]? Res)[] filterCurves;
        private readonly Filters.CutoffBefore[] cutBefore;
        private double levelDbBefore = double.NaN, levelBefore = 1;
        private int noteSeg = -1;
        private double cutScale = 1, noteGain = 1, noteGl = 1, noteGr = 1;
        private long pos;   // the next frame of the chain to give
        private long liveGate = -1;   // a live note: the frame its key was let go (the segments of a live chain are held)

        /// <summary>Gets the frames given so far.</summary>
        public long Played => pos;

        /// <summary>Gets or sets the bend of a live note in semitones, added to the pitch of the frames worked out from now on (0 for the chains of a take).</summary>
        public double Bend { get; set; }

        /// <summary>Lets go of a live note at the first frame whose control values are not made yet, so the frames made ahead stay as they were.</summary>
        /// <returns>The frame of the chain the gate closes at.</returns>
        public long Release()
        {
            if (liveGate < 0) liveGate = from + ctrlMade;
            return liveGate - from;
        }

        /// <summary>Gets the frame of the take from which a new note made the last note fade, or <see cref="long.MaxValue"/>.</summary>
        public long FadeAt { get; init; } = long.MaxValue;

        /// <summary>Gets the frames that fade takes.</summary>
        public long FadeFrames { get; init; }

        /// <summary>Initializes a new instance of the <see cref="ChainVoice"/> class.</summary>
        /// <param name="p">The prepared take.</param>
        /// <param name="chain">The segments of the chain.</param>
        /// <param name="amp">The amplifier envelope of the chain.</param>
        /// <param name="from">The frame of the take the chain starts at.</param>
        /// <param name="length">The frames of the chain, or <see cref="long.MaxValue"/> when not known.</param>
        /// <param name="lastEnd">The end of its last segment.</param>
        /// <param name="declick">The frames of the fade at that end, or 0.</param>
        /// <param name="maxFrames">The most frames one call gives.</param>
        /// <param name="follows">Whether it is a live note, which takes other values while it sounds (<see cref="Follow"/>).</param>
        public ChainVoice(Prepared p, List<int> chain, EnvelopeSpec amp, long from, long length, long lastEnd, long declick, int maxFrames, bool follows = false)
        {
            this.p = p;
            this.chain = chain;
            this.amp = amp;
            this.from = from;
            this.length = length;
            this.lastEnd = lastEnd;
            this.declick = declick;
            patch = p.Patch;
            rate = p.Rate;
            capacity = Math.Max(1, maxFrames) + Oscillators.RunAhead;
            counts = (patch.Oscillators.Count, patch.Filters.Count, 8, 8);
            envStart = p.Times[chain[0]].EnvelopeStart;
            startLevel = p.Times[chain[0]].StartLevel;
            VoiceSegment head = p.Segments[chain[0]];
            segAt = ArrayPool<int>.Shared.Rent(capacity);
            randoms = [.. chain.Select(si => ModSources.Random(p.Seed, p.NoteIndexOf[si]))];

            // what cannot change inside a note is read once, from the matrix at the first frame of the note: the times of the routed envelopes, the rate of an LFO
            envs = [.. Enumerable.Range(0, 8).Select(k => k < patch.Envelopes.Count ? patch.Envelopes[k] : null)];
            LfoSpec?[] lfoSpecs = [.. Enumerable.Range(0, 8).Select(k => k < patch.Lfos.Count ? patch.Lfos[k] : null)];
            Array.Fill(depth, 1);
            ModMatrix start = new(patch.Mods, rate);
            ccUsed = CcUsed(patch.Mods);
            FillCc(values, ccUsed, p.Cc, from);
            FillNote(values, patch, head, p.Notes[p.NoteIndexOf[chain[0]]], ModSources.Random(p.Seed, p.NoteIndexOf[chain[0]]));
            for (int k = 0; k < 8; k++)
            {
                values[EnvSource[k]] = Modulators.Output(RawEnv(envs[k], 0, long.MaxValue, rate, head), envs[k]?.Bipolar ?? false, envs[k]?.Invert ?? false);
                values[LfoSource[k]] = lfoSpecs[k] is { } l0 ? Modulators.Lfo(l0, 0, p.SongStart + from, rate, p.Bpm, p.BeatsPerBar) : 0;
            }

            start.Evaluate(values);
            for (int k = 0; k < 8; k++)
            {
                if (envs[k]?.Adsr is { } e)
                {
                    double T(string name, double current) => Offset(start, $"env{k + 1}.{name}") is double o
                        ? ModDestinations.Apply(ModDestinations.Find($"env{k + 1}.{name}", counts)!, current, o) : current;
                    envs[k] = envs[k]! with
                    {
                        Adsr = e with
                        {
                            Delay = T("delay", e.Delay),
                            Attack = T("attack", e.Attack),
                            Hold = T("hold", e.Hold),
                            Decay = T("decay", e.Decay),
                            Sustain = T("sustain", e.Sustain),
                            Release = T("release", e.Release)
                        }
                    };
                }

                if (lfoSpecs[k] is { } l)
                {
                    if (l.Sync.Length == 0 && Offset(start, $"lfo{k + 1}.rate") is double ro)
                        l = l with { RateHz = ModDestinations.Apply(ModDestinations.Find($"lfo{k + 1}.rate", counts)!, l.RateHz, ro) };
                    if (Offset(start, $"lfo{k + 1}.width") is double wo) l = l with { Width = ModDestinations.Apply(ModDestinations.Find($"lfo{k + 1}.width", counts)!, l.Width, wo) };
                    lfoSpecs[k] = l;
                }
            }

            lfos = [.. lfoSpecs.Select(l => l is null ? null : new Modulators.PreparedLfo(l, rate, p.Bpm, p.BeatsPerBar))];

            // the main pass: the matrix at every frame of the chain
            matrix = new(patch.Mods, rate);
            foreach (string d in matrix.Destinations) offsets[d] = Rent(capacity);
            laneOf = [.. matrix.Destinations.Select(d => offsets[d])];
            pitchOf = Rent(capacity);
            ampLevel = Rent(capacity);
            // where the matrix keeps the depth of each LFO (-1: no slot moves it), and its destination, found once for the chain
            for (int k = 0; k < 8; k++)
            {
                depthAt[k] = -1;
                for (int d = 0; d < matrix.Destinations.Count; d++)
                {
                    if (matrix.Destinations[d] != DepthPath[k]) continue;
                    depthAt[k] = d;
                    depthDest[k] = ModDestinations.Find(DepthPath[k], counts)!;
                    break;
                }
            }

            // the oscillators, with the lanes the matrix moves
            if (follows) turns = new Turns(patch, () => Rent(capacity));
            lanes = new(patch.Oscillators.Count);
            for (int o = 0; o < patch.Oscillators.Count; o++) MakeLanes(o);
            ampPitch = offsets.GetValueOrDefault("amp.pitch");
            ampPitchDest = ModDestinations.Find("amp.pitch", counts)!;
            oscLeft = Rent(capacity);
            oscRight = Rent(capacity);
            secondLeft = Rent(capacity);
            secondRight = Rent(capacity);
            int[] groups = [.. patch.OscillatorFilter.Select(g => g == 2 ? 1 : 0)];
            ulong seed = p.Seed ^ ((ulong)(head.Start + 1) * 0x9E3779B97F4A7C15UL);
            pitch = PitchAt;
            osc = new Oscillators.Run(patch.Oscillators, length, rate, seed, p.SongStart + from, p.Tables, p.Samples, groups, maxFrames);
            if (patch.Fm is { } spec)
            {
                if (spec.Operators.Any(o => o.Filter == "off"))
                {
                    directLeft = Rent(capacity);
                    directRight = Rent(capacity);
                }

                fm = new FmOperators.Run(spec, length, rate, seed, p.SongStart + from, p.Tables, p.OperatorSamples, offsets, maxFrames, true, directLeft is not null);
            }

            fmAt = FmAt;
            pole = patch.DcBlockHz > 0 ? EngineMath.Exp(-2 * Math.PI * patch.DcBlockHz / rate) : 0;

            // the filters, then the amplifier
            fc = patch.Filters.Count;
            bankL = fc == 0 ? null : new FilterBank([.. patch.Filters.Select(f => f.Spec)], patch.FilterRouting, patch.FilterMix, rate);
            bankR = fc == 0 ? null : new FilterBank([.. patch.Filters.Select(f => f.Spec)], patch.FilterRouting, patch.FilterMix, rate);
            cutoffs = new double[Math.Max(1, fc)];
            cutBefore = [.. Enumerable.Range(0, fc).Select(_ => new Filters.CutoffBefore())];
            resonances = new double[Math.Max(1, fc)];
            moved = new (double[]?, double[]?, double[]?, double[]?, double[]?)[fc];
            for (int k = 0; k < fc; k++) moved[k] = (offsets.GetValueOrDefault($"filter{k + 1}.cutoff"),
                offsets.GetValueOrDefault($"filter{k + 1}.resonance"), offsets.GetValueOrDefault($"filter{k + 1}.drive"),
                offsets.GetValueOrDefault($"filter{k + 1}.gain"), offsets.GetValueOrDefault($"filter{k + 1}.vowel"));
            // the shaper, and its drive, bias and mix as the matrix moves them (a shaper written at mix 0 runs when a slot opens it)
            shapeDrive = offsets.GetValueOrDefault("shaper.drive");
            shapeBias = offsets.GetValueOrDefault("shaper.bias");
            shapeMix = offsets.GetValueOrDefault("shaper.mix");
            shapeMoves = shapeDrive is not null || shapeBias is not null || shapeMix is not null;
            shapeL = patch.Shaper is { } sp && (sp.Active || shapeMix is not null) ? new Waveshaper(sp) : null;
            shapeR = shapeL is null ? null : new Waveshaper(patch.Shaper!);
            shapeAfter = patch.Shaper?.After ?? false;
            shapeDriveDest = ModDestinations.Find("shaper.drive", counts, 0, 0, true)!;
            shapeBiasDest = ModDestinations.Find("shaper.bias", counts, 0, 0, true)!;
            shapeMixDest = ModDestinations.Find("shaper.mix", counts, 0, 0, true)!;
            mixLane = offsets.GetValueOrDefault("filters.mix");
            levelLane = offsets.GetValueOrDefault("amp.level");
            panLane = offsets.GetValueOrDefault("amp.pan");
            gain = GainOf(patch);
            // the destinations the loop below moves, found once for the chain (a lookup builds strings)
            movedDest = new (ModDestination?, ModDestination?, ModDestination?, ModDestination?, ModDestination?)[fc];
            for (int k = 0; k < fc; k++)
            {
                movedDest[k] = (moved[k].Cut is null ? null : ModDestinations.Find($"filter{k + 1}.cutoff", counts)!,
                    moved[k].Res is null ? null : ModDestinations.Find($"filter{k + 1}.resonance", counts)!,
                    moved[k].Drive is null ? null : ModDestinations.Find($"filter{k + 1}.drive", counts)!,
                    moved[k].Gain is null ? null : ModDestinations.Find($"filter{k + 1}.gain", counts)!,
                    moved[k].Vowel is null ? null : ModDestinations.Find($"filter{k + 1}.vowel", counts)!);
            }

            mixDest = mixLane is null ? null : ModDestinations.Find("filters.mix", counts)!;
            levelDest = levelLane is null ? null : ModDestinations.Find("amp.level", counts)!;
            panDest = panLane is null ? null : ModDestinations.Find("amp.pan", counts)!;
            filterCurves = [.. Enumerable.Range(0, fc).Select(k => p.FilterCurves is { } all && k < all.Count ? all[k] : default)];
        }

        /// <summary>Adds the next <paramref name="frames"/> frames of the chain to the outputs at <paramref name="offset"/>.</summary>
        /// <param name="frames">How many frames, at most the maxFrames of the voice.</param>
        /// <param name="left">The left output.</param>
        /// <param name="right">The right output.</param>
        /// <param name="offset">Where in the outputs the first frame goes.</param>
        public void Next(int frames, double[] left, double[] right, int offset)
        {
            if (frames + Oscillators.RunAhead > capacity) throw new ArgumentException("More frames than the voice was made for.", nameof(frames));
            long outEnd = pos + frames;
            Control(Math.Min(outEnd + Oscillators.RunAhead, length));
            int made = (int)(ctrlMade - ctrlBase);
            foreach ((double[] target, double[] source, ModDestination d, double baseValue, Turn? turned) in laneFills)
            {
                if (turned is { On: true })
                {
                    for (int i = 0; i < made; i++) target[i] = ModDestinations.Apply(d, turned.Lane[i], source[i]);
                    continue;
                }

                for (int i = 0; i < made; i++) target[i] = ModDestinations.Apply(d, baseValue, source[i]);
            }

            lanes.Base = ctrlBase;
            osc.Next(pos, frames, pitch, lanes, oscLeft, oscRight, secondLeft, secondRight);
            if (fm is not null)
            {
                if (directLeft is not null && directRight is not null)
                {
                    Array.Clear(directLeft, 0, frames);
                    Array.Clear(directRight, 0, frames);
                }

                fm.Next(pos, frames, fmAt, ctrlBase, oscLeft, oscRight, secondLeft, secondRight, directLeft, directRight);
            }

            if (patch.DcBlockHz > 0)
            {
                // a one-pole DC blocker: y = x - x1 + R y1, R = e^(-2 pi f / rate), its state from rest at the start of the chain
                Block(oscLeft, 0, frames);
                Block(oscRight, 1, frames);
                Block(secondLeft, 2, frames);
                Block(secondRight, 3, frames);
            }

            Output(frames, left, right, offset);
            pos = outEnd;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            osc.Dispose();
            fm?.Dispose();
            foreach (double[] buffer in rented) ArrayPool<double>.Shared.Return(buffer);
            ArrayPool<int>.Shared.Return(segAt);
        }

        private double[] Rent(int n)
        {
            double[] buffer = ArrayPool<double>.Shared.Rent(Math.Max(1, n));
            Array.Clear(buffer, 0, n);
            rented.Add(buffer);
            return buffer;
        }

        // the gate of a segment from the envelope start: the segment's, or the frame a live key was let go
        private long GateRel(VoiceSegment s)
        {
            long gate = liveGate >= 0 ? liveGate : s.GateOff;
            return gate == long.MaxValue ? long.MaxValue : gate - envStart;
        }

        private double PitchAt(long f)
        {
            int w = (int)(f - ctrlBase);
            return pitchOf[w] + (ampPitch is null ? 0 : ModDestinations.Apply(ampPitchDest, 0, ampPitch[w]));
        }

        private FmFrame FmAt(long i)
        {
            VoiceSegment s = p.Segments[segAt[(int)(i - ctrlBase)]];
            long gate = GateRel(s);
            return new FmFrame(PitchAt(i), from + i - envStart, gate, s.Velocity, s.Note);
        }

        private void Block(double[] channel, int c, int frames)
        {
            double x1 = dcX[c], y1 = dcY[c];
            for (int i = 0; i < frames; i++)
            {
                double y = channel[i] - x1 + (pole * y1);
                x1 = channel[i];
                channel[i] = y1 = y;
            }

            dcX[c] = x1;
            dcY[c] = y1;
        }

        // the control values from ctrlMade to target, after the windows moved to the next frame to give
        private void Control(long target)
        {
            int shift = (int)(pos - ctrlBase), keep = (int)(ctrlMade - pos);
            if (shift > 0 && keep > 0)
            {
                foreach (double[] lane in laneOf) Array.Copy(lane, shift, lane, 0, keep);
                Array.Copy(pitchOf, shift, pitchOf, 0, keep);
                Array.Copy(ampLevel, shift, ampLevel, 0, keep);
                Array.Copy(segAt, shift, segAt, 0, keep);
                turns?.Shift(shift, keep);
            }

            ctrlBase = pos;
            for (long c = ctrlMade; c < target; c++)
            {
                int i = (int)(c - ctrlBase);
                long f = from + c;
                while (at + 1 < chain.Count && p.Segments[chain[at + 1]].Start <= f) at++;
                int si = chain[at], ni = p.NoteIndexOf[si];
                VoiceSegment seg = p.Segments[si];
                SynthNoteIn note = p.Notes[ni];
                segAt[i] = si;
                if (si != filled)
                {
                    if (ni != randomOf)
                    {
                        random = randoms[at];   // one value per note, worked out when the voice was made: it builds a BigInteger (garbage on the audio thread)
                        randomOf = ni;
                    }

                    FillNote(values, patch, seg, note, random);
                    filled = si;
                }

                double curveCents = 0;
                if (note.Curves is { } curves)
                {
                    // a curve inside the note replaces the value of the mark from the note start on (positions are beats from there); it is written every
                    // frame of the segment, so the value FillNote put there at the segment start is never read
                    double micro = (f - note.Start) * 1_000_000.0 * p.Bpm / (60.0 * rate);
                    if (curves.X is { } cx) values[SrcX] = NoteCurve.At(cx, micro) / 100.0;
                    if (curves.Y is { } cy) values[SrcY] = NoteCurve.At(cy, micro) / 100.0;
                    if (curves.Pressure is { } cp) values[SrcPressure] = NoteCurve.At(cp, micro) / 100.0;
                    if (curves.Timbre is { } ct) values[SrcTimbre] = (NoteCurve.At(ct, micro) - 50) / 50.0;
                    if (curves.Pitch is { } cpi) curveCents = NoteCurve.At(cpi, micro);
                }

                long gateRel = GateRel(seg);
                for (int k = 0; k < 8; k++)
                {
                    values[EnvSource[k]] = Modulators.Output(RawEnv(envs[k], f - envStart, gateRel, rate, seg), envs[k]?.Bipolar ?? false, envs[k]?.Invert ?? false);
                    values[LfoSource[k]] = lfos[k] is { } pl ? pl.Value(f - from, p.SongStart + f) * depth[k] : 0;
                }

                values[SrcAge] = ModSources.Age((f - from) / (double)rate);
                values[SrcFollow] = p.Follow[(int)Math.Min(f, p.Follow.Length - 1)];
                FillCc(values, ccUsed, p.Cc, f);
                matrix.Evaluate(values);
                for (int d = 0; d < laneOf.Length; d++) laneOf[d][i] = matrix.Offsets[d];
                for (int k = 0; k < 8; k++) depth[k] = depthAt[k] >= 0 ? ModDestinations.Apply(depthDest[k]!, 1, matrix.Offsets[depthAt[k]]) : 1;
                ampLevel[i] = Envelope.Level(amp, f - envStart, gateRel, rate, seg.Velocity, seg.Note, startLevel);
                if (declick > 0 && f >= lastEnd) ampLevel[i] *= 1 - ((f - lastEnd + 1) / (double)(declick + 1));
                if (f >= FadeAt) ampLevel[i] *= 1 - ((f - FadeAt + 1) / (double)(FadeFrames + 1));
                double slide = note.Slide is null ? 0 : NoteGlide.Cents(note.Pitch, checked((int)f), note.Slide) / 100.0;
                double key = VoiceAllocator.PitchAt(seg, f, p.Settings);
                if (patch.Tuning is { } tuning) key += tuning.CentsAt(key) / 100.0;
                pitchOf[i] = key + (note.Fine / 100.0) + slide + (curveCents / 100.0) + Bend;
            }

            turns?.Make((int)(ctrlMade - ctrlBase), (int)(target - ctrlBase));
            ctrlMade = Math.Max(ctrlMade, target);
        }

        private double ShapeOne(Waveshaper w, double x, int i) => !shapeMoves ? w.Process(x) : w.Process(
            x,
            shapeDrive is null ? patch.Shaper!.DriveDb : ModDestinations.Apply(shapeDriveDest, patch.Shaper!.DriveDb, shapeDrive[i]),
            shapeBias is null ? patch.Shaper!.Bias : ModDestinations.Apply(shapeBiasDest, patch.Shaper!.Bias, shapeBias[i]),
            shapeMix is null ? patch.Shaper!.Mix : ModDestinations.Apply(shapeMixDest, patch.Shaper!.Mix, shapeMix[i]));

        // the filters, the shaper and the amplifier over the frames given (window index i is frame pos + i of the chain)
        private void Output(int frames, double[] left, double[] right, int offset)
        {
            double[]? gains = turns is { Gain.On: true } ? turns.Gain.Lane : null;
            for (int i = 0; i < frames; i++)
            {
                long f = from + pos + i;
                VoiceSegment seg = p.Segments[segAt[i]];
                SynthNoteIn note = p.Notes[p.NoteIndexOf[segAt[i]]];
                if (segAt[i] != noteSeg)
                {
                    // what a note sets for the whole segment: its cut, its gain and (without a pan lane) its place
                    noteSeg = segAt[i];
                    cutScale = note.Cut < 100 ? EngineMath.Exp2((Math.Clamp(note.Cut, 0, 100) - 100) / 100.0 * 6) : 1;
                    noteGain = note.GainDb != 0 ? EngineMath.Exp10(note.GainDb / 20) : 1;
                    // the pan of a note is an int: the sum with the (double) lane value made the division a double one, so 0.0 keeps it so
                    double notePan = Math.Clamp((0.0 + note.Pan) / 100, -1, 1);
                    noteGl = notePan == 0 ? 1 : EngineMath.Cos((notePan + 1) * Math.PI / 4) * Math.Sqrt(2);
                    noteGr = notePan == 0 ? 1 : EngineMath.Sin((notePan + 1) * Math.PI / 4) * Math.Sqrt(2);
                }

                double l = oscLeft[i], r = oscRight[i];
                if (shapeL is not null && shapeR is not null && !shapeAfter)
                {
                    l = ShapeOne(shapeL, l, i);
                    r = ShapeOne(shapeR, r, i);
                }

                if (bankL is not null && bankR is not null)
                {
                    long gateRel = GateRel(seg);
                    for (int k = 0; k < fc; k++)
                    {
                        FilterDef def = patch.Filters[k];
                        double envelope = def.Env >= 1 && def.Env <= 8 ? RawEnv(envs[def.Env - 1], f - envStart, gateRel, rate, seg) : 0;
                        (double[]? cutCurve, double[]? resCurve) = filterCurves[k];
                        double written = cutCurve is null ? turns is null ? def.Spec.Cutoff : turns.Cutoff[k].At(i) : cutCurve[f];   // a curve moves the written cutoff (no copy of the spec per frame)
                        double resonance = resCurve is null ? turns is null ? def.Spec.Resonance : turns.Resonance[k].At(i) : resCurve[f];
                        double cut = Filters.CutoffFor(def.Spec, written, seg.Note, seg.Velocity, envelope, rate, ref cutBefore[k]);
                        if (note.Cut < 100) cut *= cutScale;
                        cutoffs[k] = moved[k].Cut is { } c ? ModDestinations.Apply(movedDest[k].Cut!, cut, c[i]) : cut;
                        resonances[k] = moved[k].Res is { } rs ? ModDestinations.Apply(movedDest[k].Res!, resonance, rs[i]) : resonance;
                        if (moved[k].Drive is not null || moved[k].Gain is not null || moved[k].Vowel is not null)
                        {
                            double drive = moved[k].Drive is { } dr ? ModDestinations.Apply(movedDest[k].Drive!, def.Spec.Drive, dr[i]) : def.Spec.Drive;
                            double g = moved[k].Gain is { } ga ? ModDestinations.Apply(movedDest[k].Gain!, def.Spec.GainDb, ga[i]) : def.Spec.GainDb;
                            double vowel = moved[k].Vowel is { } vo ? ModDestinations.Apply(movedDest[k].Vowel!, def.Spec.Vowel, vo[i]) : def.Spec.Vowel;
                            bankL.Set(k, drive, g, vowel);
                            bankR.Set(k, drive, g, vowel);
                        }
                    }

                    if (mixLane is not null)
                    {
                        double m = ModDestinations.Apply(mixDest!, patch.FilterMix, mixLane[i]);
                        bankL.SetMix(m);
                        bankR.SetMix(m);
                    }

                    double outL = bankL.Process(l, secondLeft[i], cutoffs, resonances), outR = bankR.Process(r, secondRight[i], cutoffs, resonances);
                    l = outL;
                    r = outR;
                }
                else
                {
                    l += secondLeft[i];
                    r += secondRight[i];
                }

                if (shapeL is not null && shapeR is not null && shapeAfter)
                {
                    l = ShapeOne(shapeL, l, i);
                    r = ShapeOne(shapeR, r, i);
                }

                if (directLeft is not null && directRight is not null)
                {
                    l += directLeft[i];
                    r += directRight[i];
                }

                double level = ampLevel[i] * (gains is null ? gain : gains[i]);
                if (levelLane is not null)
                {
                    double db = ModDestinations.Apply(levelDest!, 0, levelLane[i]) / 20;
                    if (db != levelDbBefore) (levelDbBefore, levelBefore) = (db, EngineMath.Exp10(db));
                    level *= levelBefore;
                }

                if (note.GainDb != 0) level *= noteGain;
                double gl = noteGl, gr = noteGr;
                if (panLane is not null)
                {
                    double pan = Math.Clamp((ModDestinations.Apply(panDest!, 0, panLane[i]) + note.Pan) / 100, -1, 1);
                    gl = pan == 0 ? 1 : EngineMath.Cos((pan + 1) * Math.PI / 4) * Math.Sqrt(2);
                    gr = pan == 0 ? 1 : EngineMath.Sin((pan + 1) * Math.PI / 4) * Math.Sqrt(2);
                }

                left[offset + i] += l * level * gl;
                right[offset + i] += r * level * gr;
            }
        }

        // the lanes of an oscillator: the matrix's offsets applied to the written values, one array per moved option, filled over the window at every call
        private void MakeLanes(int o)
        {
            OscillatorSpec spec = patch.Oscillators[o];
            UnisonSpec u = spec.Unison ?? new UnisonSpec();
            string s = $"osc{o + 1}.";
            lanes.Pitch[o] = LaneArray(s + "pitch", spec.Semitones);
            lanes.Fine[o] = LaneArray(s + "fine", spec.Cents);
            lanes.LevelDb[o] = LaneArray(s + "level", spec.LevelDb, turns?.Level[o]);
            lanes.Pan[o] = LaneArray(s + "pan", spec.Pan, turns?.Pan[o]);
            lanes.Width[o] = LaneArray(s + "width", spec.PulseWidth);
            lanes.Position[o] = LaneArray(s + "position", spec.TablePosition);
            lanes.Phase[o] = LaneArray(s + "phase", spec.Phase);
            lanes.Ring[o] = LaneArray(s + "ring", spec.RingMix);
            lanes.Am[o] = LaneArray(s + "am", spec.AmDepth);
            lanes.Detune[o] = LaneArray(s + "unison.detune", u.Detune);
            lanes.Spread[o] = LaneArray(s + "unison.spread", u.Spread);
            lanes.Blend[o] = LaneArray(s + "unison.blend", u.Blend);
            lanes.PitchSpread[o] = LaneArray(s + "unison.pitch-spread", u.PitchSpread);
        }

        private double[]? LaneArray(string path, double baseValue, Turn? turned = null)
        {
            if (!offsets.TryGetValue(path, out double[]? source)) return null;
            double[] target = Rent(capacity);
            laneFills.Add((target, source, ModDestinations.Find(path, counts)!, baseValue, turned));
            return target;
        }
    }
}
