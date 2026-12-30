using System.Buffers;
using Ample.Audio.Engine;
using Ample.Audio.Random;

namespace Ample.Audio.Voice;

public static partial class FmOperators
{
    /// <summary>
    /// The operators of one voice as a run that goes on (the live twin, plan instrument-depth ID15): <see cref="Next"/> adds the next frames, with the phases, the
    /// feedback, the noise and, at quality high, the fast samples the decimation filter still needs kept between calls, so any split of the voice into calls gives
    /// the samples of one call, bit for bit. <see cref="AddInto"/> is one call. The voice and the lanes are read up to <see cref="Oscillators.RunAhead"/> frames
    /// after the last frame asked for (lane index = frame - lane base).
    /// </summary>
    internal sealed class Run : IDisposable
    {
        private const int Factor = 4;
        private readonly FmSpec fm;
        private readonly long length;
        private readonly Core core;
        private readonly bool fast, second, direct;
        private readonly double[][] fastOut = [];   // at quality high: the fast samples of left, right, left2, right2, direct left, direct right
        private readonly long total;   // the fast frames of the whole voice at quality high
        private long fastBase, fastMade, next;

        /// <summary>Initializes a new instance of the <see cref="Run"/> class.</summary>
        /// <param name="fm">The operators.</param>
        /// <param name="length">The frames of the voice, or <see cref="long.MaxValue"/> when not known.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="seed">The seed of the voice.</param>
        /// <param name="startFrame">The frame of the song the voice starts at.</param>
        /// <param name="tables">Wavetables by name, or null.</param>
        /// <param name="samples">Recordings of sample operators, or null.</param>
        /// <param name="moves">The lanes of the matrix by destination (windows read at frame - lane base), or null.</param>
        /// <param name="maxFrames">The most frames one call adds.</param>
        /// <param name="second">Whether a second filter group is given.</param>
        /// <param name="direct">Whether the outputs past the filters are given.</param>
        public Run(
            FmSpec fm, long length, int sampleRate, ulong seed, long startFrame, IReadOnlyDictionary<string, Wavetable>? tables,
            IReadOnlyDictionary<int, SampleRecording>? samples, IReadOnlyDictionary<string, double[]>? moves, int maxFrames, bool second, bool direct)
        {
            ArgumentNullException.ThrowIfNull(fm);
            this.fm = fm;
            this.length = length;
            this.second = second;
            this.direct = direct;
            fast = fm.Operators.Any(o => o.Quality == "high");
            core = fast
                ? new Core(fm, sampleRate * Factor, Factor, tables, samples, seed, startFrame * Factor, moves, length)
                : new Core(fm, sampleRate, 1, tables, samples, seed, startFrame, moves, length);
            if (fast)
            {
                total = length == long.MaxValue ? long.MaxValue : Factor * (length + Oscillators.DecimationLookahead);
                int capacity = (Factor * (maxFrames + Oscillators.RunAhead)) + Oscillators.DecimationFilter.Length + 8;
                fastOut = new double[6][];
                for (int c = 0; c < 6; c++)
                {
                    fastOut[c] = ArrayPool<double>.Shared.Rent(capacity);
                    Array.Clear(fastOut[c], 0, capacity);
                }
            }
        }

        /// <summary>Adds frames <paramref name="from"/> to <paramref name="from"/> + <paramref name="frames"/> of the voice to the outputs (from index 0).</summary>
        /// <param name="from">The first frame, the frame after the last call (0 at the first).</param>
        /// <param name="frames">How many frames.</param>
        /// <param name="at">The voice at a frame.</param>
        /// <param name="laneBase">The frame index 0 of the lanes stands for.</param>
        /// <param name="left">Filter 1, left.</param>
        /// <param name="right">Filter 1, right.</param>
        /// <param name="left2">Filter 2, left, or null.</param>
        /// <param name="right2">Filter 2, right, or null.</param>
        /// <param name="directLeft">Past the filters, left, or null.</param>
        /// <param name="directRight">Past the filters, right, or null.</param>
        public void Next(
            long from, int frames, Func<long, FmFrame> at, long laneBase, double[] left, double[] right, double[]? left2, double[]? right2, double[]? directLeft,
            double[]? directRight)
        {
            if (from != next) throw new ArgumentException("A run goes on from the frame after the last call.", nameof(from));
            core.LaneBase = laneBase;
            if (!fast)
            {
                for (int f = 0; f < frames; f++)
                {
                    long i = from + f;
                    core.Step(i, at(i), out double first, out double secondOut, out double directOut, second, direct);
                    left[f] += first;
                    right[f] += first;
                    if (left2 is not null) left2[f] += secondOut;
                    if (right2 is not null) right2[f] += secondOut;
                    if (directLeft is not null) directLeft[f] += directOut;
                    if (directRight is not null) directRight[f] += directOut;
                }

                next = from + frames;
                return;
            }

            // quality high: the whole stack at four times the rate; a frame k is the decimation filter over the fast samples around 4 k
            double[] h = Oscillators.DecimationFilter;
            int middle = (h.Length - 1) / 2;
            long outEnd = from + frames;
            long target = Math.Min((Factor * outEnd) + middle, total);   // the last frame reads up to 4 k + middle - 1
            for (long j = fastMade; j < target; j++)
            {
                long i = Math.Min(j / Factor, length - 1);
                FmFrame v = at(i);
                v = v with { EnvelopeFrame = (v.EnvelopeFrame * Factor) + (j - (Factor * i)), GateOff = v.GateOff == long.MaxValue ? long.MaxValue : v.GateOff * Factor };
                core.Step(j, v, out double first, out double secondOut, out double directOut, second, direct);
                int w = (int)(j - fastBase);
                fastOut[0][w] = first;
                fastOut[1][w] = first;
                fastOut[2][w] = secondOut;
                fastOut[3][w] = secondOut;
                fastOut[4][w] = directOut;
                fastOut[5][w] = directOut;
            }

            fastMade = Math.Max(fastMade, target);
            Down(left, fastOut[0], from, frames, h, middle);
            Down(right, fastOut[1], from, frames, h, middle);
            if (left2 is not null) Down(left2, fastOut[2], from, frames, h, middle);
            if (right2 is not null) Down(right2, fastOut[3], from, frames, h, middle);
            if (directLeft is not null) Down(directLeft, fastOut[4], from, frames, h, middle);
            if (directRight is not null) Down(directRight, fastOut[5], from, frames, h, middle);

            // keep the fast samples the next frames still read (from 4 k - middle on)
            long keepFrom = Math.Max(fastBase, (Factor * outEnd) - middle);
            int drop = (int)(keepFrom - fastBase), keep = (int)(fastMade - keepFrom);
            if (drop > 0 && keep > 0)
            {
                foreach (double[] c in fastOut) Array.Copy(c, drop, c, 0, keep);
            }

            fastBase = keepFrom;
            next = outEnd;
        }

        private void Down(double[] target, double[] source, long from, int frames, double[] h, int middle)
        {
            for (int f = 0; f < frames; f++)
            {
                long k = from + f;
                double sum = 0;
                for (int n = 0; n < h.Length; n++)
                {
                    long j = (Factor * k) - middle + n;
                    if (j >= 0 && j < total) sum += h[n] * source[(int)(j - fastBase)];
                }

                target[f] += sum;
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            foreach (double[] c in fastOut) ArrayPool<double>.Shared.Return(c);
        }

        // the operators at one rate: phases, the last two samples of each (feedback, later operators), noise and sample places
        private sealed class Core
        {
            private readonly FmSpec fm;
            private readonly int n, sampleRate, oversample;
            private readonly long startFrame, laneEnd;
            private readonly FmLink?[] matrix;
            private readonly int[][] into;   // the operators that move each one, in their order
            private readonly double[]?[] linkLane, levelLane, outputLane, ratioLane, feedbackLane, detuneLane;
            private readonly double[] phase, now, last, before, hz, position;
            private readonly StableRng[] random;
            private readonly Oscillators.NoiseState[] noise;
            private readonly Wavetable?[] table;
            private readonly IReadOnlyDictionary<int, SampleRecording>? samples;

            public Core(
                FmSpec fm, int sampleRate, int oversample, IReadOnlyDictionary<string, Wavetable>? tables, IReadOnlyDictionary<int, SampleRecording>? samples, ulong seed,
                long startFrame, IReadOnlyDictionary<string, double[]>? moves, long laneEnd)
            {
                this.fm = fm;
                this.sampleRate = sampleRate;
                this.oversample = oversample;
                this.startFrame = startFrame;
                this.laneEnd = laneEnd;
                this.samples = samples;
                n = fm.Operators.Count;
                if (n > MaxOperators) throw new ArgumentException($"At most {MaxOperators} operators.", nameof(fm));
                matrix = new FmLink?[n * n];   // from * n + to
                linkLane = new double[]?[n * n];
                foreach (FmLink link in fm.Links)
                {
                    matrix[(link.From * n) + link.To] = link;
                    if (link.Number > 0) linkLane[(link.From * n) + link.To] = Lane(moves, link.Type is "ring" or "amplitude" ? $"link{link.Number}.depth" : $"link{link.Number}.index");
                }

                into = [.. Enumerable.Range(0, n).Select(o => Enumerable.Range(0, n).Where(from => from != o && matrix[(from * n) + o] is not null).ToArray())];
                levelLane = new double[]?[n];
                outputLane = new double[]?[n];
                ratioLane = new double[]?[n];
                feedbackLane = new double[]?[n];
                detuneLane = new double[]?[n];
                for (int o = 0; o < n; o++)
                {
                    levelLane[o] = Lane(moves, $"op{o + 1}.level");
                    outputLane[o] = Lane(moves, $"op{o + 1}.output");
                    ratioLane[o] = Lane(moves, $"op{o + 1}.ratio");
                    feedbackLane[o] = Lane(moves, $"op{o + 1}.feedback");
                    detuneLane[o] = Lane(moves, $"op{o + 1}.detune");
                }

                phase = new double[n];
                now = new double[n];
                last = new double[n];
                before = new double[n];
                hz = new double[n];
                position = new double[n];
                random = new StableRng[n];
                noise = new Oscillators.NoiseState[n];
                table = new Wavetable?[n];
                for (int o = 0; o < n; o++)
                {
                    FmOperator op = fm.Operators[o];
                    random[o] = new StableRng(seed ^ ((ulong)(o + 1) * 0xD6E8FEB86659FD93UL));
                    phase[o] = op.PhaseMode == "random" ? Oscillators.Unit(random[o]) : op.Phase / 360;
                    if (op.Wave == "wavetable" && op.Drawn is { } drawn) table[o] = Wavetable.FromSamples(drawn);
                    else if (op.Wave == "wavetable") table[o] = tables is not null && tables.TryGetValue(op.Table, out Wavetable? t) ? t : Wavetable.Named(op.Table);
                }
            }

            private double pitchBefore = double.NaN, keyBefore;

            public long LaneBase { get; set; }

            // an option as the matrix moves it at this frame (the lane has one value per frame of the voice), or as written
            private double Moved(double[]? lane, string option, double written, long frame, string kind = "op")
            {
                if (lane is null) return written;
                return ModDestinations.Apply(Destination(kind, option), written, lane[(int)(Math.Min(frame / oversample, laneEnd - 1) - LaneBase)]);
            }

            public void Step(long i, FmFrame v, out double first, out double second, out double direct, bool hasSecond, bool hasDirect)
            {
                if (v.Pitch != pitchBefore) (pitchBefore, keyBefore) = (v.Pitch, 440 * EngineMath.Exp2((v.Pitch - 69) / 12.0));   // a held key keeps its pitch
                double key = keyBefore;
                first = 0;
                second = 0;
                direct = 0;
                for (int o = 0; o < n; o++)
                {
                    double ratio = Moved(ratioLane[o], "ratio", fm.Operators[o].Ratio, i);
                    hz[o] = fm.Operators[o].FixedHz > 0 ? fm.Operators[o].FixedHz : key * ratio;
                    if (detuneLane[o] is not null) hz[o] *= EngineMath.Exp2(Moved(detuneLane[o], "detune", 0, i) / 1200);
                }

                if (i == 0)
                {
                    for (int o = 0; o < n; o++)
                    {
                        if (fm.Operators[o].PhaseMode != "free") continue;
                        phase[o] += startFrame * hz[o] / sampleRate;
                        phase[o] -= Math.Floor(phase[o]);
                    }
                }

                for (int o = n - 1; o >= 0; o--)
                {
                    FmOperator op = fm.Operators[o];
                    double modulation = Moved(feedbackLane[o], "feedback", op.Feedback, i) * (last[o] + before[o]) / 2, deviation = 0, gain = 1;
                    foreach (int from in into[o])
                    {
                        FmLink link = matrix[(from * n) + o]!;
                        double m = from > o ? now[from] : last[from];
                        switch (link.Type)
                        {
                            case "frequency":
                                deviation += Moved(linkLane[(from * n) + o], "index", link.Amount, i, "link") * hz[from] * m;
                                break;
                            case "ring":
                                gain *= RingMod.Gain(m, Moved(linkLane[(from * n) + o], "depth", link.Amount, i, "link"));
                                break;
                            case "amplitude":
                                gain *= RingMod.Gain((m + 1) / 2, Moved(linkLane[(from * n) + o], "depth", link.Amount, i, "link"));
                                break;
                            default:
                                modulation += Moved(linkLane[(from * n) + o], "index", link.Amount, i, "link") * m;
                                break;
                        }
                    }

                    double envelope = Envelope.Level(op.Env, v.EnvelopeFrame, v.GateOff, sampleRate, v.Velocity, v.Note);
                    double wave;
                    if (op.Wave == "sine")
                    {
                        wave = EngineMath.Sin((2 * Math.PI * phase[o]) + modulation);
                    }
                    else if (op.Wave is "white" or "pink" or "brown")
                    {
                        wave = noise[o].Next(op.Wave, random[o]);
                    }
                    else if (op.Wave == "sample")
                    {
                        double rootHz = 440 * EngineMath.Exp2((op.RootNote - 69) / 12.0);
                        SampleRecording? file = samples is not null && samples.TryGetValue(o, out SampleRecording? d) ? d : null;
                        double speed = file?.Speed(sampleRate / oversample) ?? 1;   // a recording at another rate than the song plays at its own speed (#1839)
                        wave = Oscillators.SampleAt(file?.Frames, position[o] + (modulation / (2 * Math.PI) * sampleRate / oversample / rootHz * speed));
                        position[o] += (hz[o] + deviation) / rootHz / oversample * speed;
                    }
                    else
                    {
                        double read = phase[o] + (modulation / (2 * Math.PI));
                        double dt = Math.Min(0.5, Math.Abs(hz[o] + deviation) / sampleRate);
                        wave = Oscillators.Shape(op.Wave, read - Math.Floor(read), dt, table[o], op.Quality != "draft", op.PulseWidth, op.TablePosition);
                    }

                    now[o] = wave * envelope * Moved(levelLane[o], "level", op.Level, i) * gain * KeyGain(op, v.Note);
                    double average = op.Centred && op.Wave == "pulse"
                        ? Oscillators.PulseOffset(op.PulseWidth) * envelope * Moved(levelLane[o], "level", op.Level, i) * gain * KeyGain(op, v.Note)
                        : 0;
                    double heard = Moved(outputLane[o], "output", op.Output, i) * (now[o] - average);
                    if (op.Filter == "off" && hasDirect) direct += heard;
                    else if (op.Filter == "2" && hasSecond) second += heard;
                    else first += heard;
                    phase[o] += (hz[o] + deviation) / sampleRate;
                    phase[o] -= Math.Floor(phase[o]);
                }

                for (int o = 0; o < n; o++)
                {
                    before[o] = last[o];
                    last[o] = now[o];
                }
            }
        }
    }
}
