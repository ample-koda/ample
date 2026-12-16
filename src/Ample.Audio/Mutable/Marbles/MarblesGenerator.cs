// Ported to C# for AMPLE from Mutable Instruments' eurorack (https://github.com/pichenettes/eurorack, commit f4cfa769):
// marbles/random/t_generator.h, t_generator.cc, output_channel.cc, x_y_generator.cc, marbles/ramp/slave_ramp.h and the deja vu of marbles.cc.
// A modification; not endorsed by the author.
//
// Copyright 2015 Emilie Gillet.
//
// Author: Emilie Gillet (emilie.o.gillet@gmail.com)
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//
// See http://creativecommons.org/licenses/MIT/ for more information.

using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Mutable.Marbles;

/// <summary>The models of the t section (TGeneratorModel), in the order of the module.</summary>
internal enum MarblesModel
{
    /// <summary>COMPLEMENTARY_BERNOULLI: a coin toss per clock, t1 or t3 (the bias leans to one).</summary>
    Coin,

    /// <summary>CLUSTERS: random divisions and multiplications of the clock (bursts).</summary>
    Clusters,

    /// <summary>DRUMS: patterns of 8 steps, chosen at random (the bias picks how busy).</summary>
    Drums,

    /// <summary>INDEPENDENT_BERNOULLI: a coin toss per channel.</summary>
    Independent,

    /// <summary>DIVIDER: fixed divisions and multiplications picked by the bias.</summary>
    Divider,

    /// <summary>THREE_STATES: t1, t3 or nothing.</summary>
    ThreeStates,

    /// <summary>MARKOV: a model that remembers the last 16 steps.</summary>
    Markov,
}

/// <summary>The output range of the x section (VoltageRange): narrow 0 to 2 V, positive 0 to 5 V, full -5 to 5 V (1 V is an octave).</summary>
internal enum MarblesRange
{
    /// <summary>0 to +2 octaves.</summary>
    Narrow,

    /// <summary>0 to +5 octaves.</summary>
    Positive,

    /// <summary>-5 to +5 octaves.</summary>
    Full,
}

/// <summary>The knobs of one run, as the module reads them (0 to 1, deja vu after the dead band of marbles.cc).</summary>
internal sealed record MarblesSettings(
    MarblesModel Model, float TBias, float Jitter, float TDejaVu, float XDejaVu, int Length, float Spread, float XBias, float Steps,
    MarblesScale Scale, MarblesRange Range);

/// <summary>
/// One pulse of a t channel with the value its x channel takes there. Channel 0 is t1/X1, 1 is t2/X2 (the clock), 2 is t3/X3. Position is in clock
/// steps from the start of the run (step 0), Step and Fraction the same place as the step it falls in and the part of that step; Spacing is the
/// nominal time to the channel's next pulse, in steps. Voltage is the raw value of X, Quantized the value after the quantizer, Pitch the one the
/// note takes (Quantized, or Voltage when steps is below the middle).
/// </summary>
internal readonly record struct MarblesEvent(
    int Channel, double Position, int Step, double Fraction, double Spacing, float Voltage, float Quantized, float Pitch);

/// <summary>
/// The random section of Marbles on a step clock. The t section is TGenerator of marbles/random/t_generator.cc, decision for decision (the models,
/// the deja vu of its RandomSequence, the divider and drum patterns, the jitter multiplier), with its sample-level ramps replaced by the song's grid:
/// a channel of the coin, drum, three-state and Markov models fires one step after the step that decided it (the ramp of the module completes first,
/// as on the hardware), a cluster or divider pattern fires at once at its ratio. The x section is OutputChannel of output_channel.cc with its own
/// RandomSequence per channel (clock source t1/t2/t3, control mode identical). The module starts with a reset one step before step 0.
/// Each section draws from its own generator (the hardware shares one stream that its random hardware fills; AMPLE is seeded).
/// </summary>
internal static class MarblesGenerator
{
    /// <summary>The most events a run gives.</summary>
    public const int MaxEvents = 20000;

    private const int NumDividerPatterns = 17;
    private const int MarkovHistorySize = 16;
    private const int DrumPatternSize = 8;

    // divider_patterns, fixed_divider_patterns (each: p1, q1, p2, q2, length) and drum_patterns of t_generator.cc
    private static readonly int[][] DividerPatterns =
    [
        [1, 1, 1, 1, 1], [1, 1, 2, 1, 1], [1, 2, 1, 1, 2], [1, 1, 4, 1, 1], [1, 2, 2, 1, 2], [1, 1, 3, 2, 2], [1, 4, 4, 1, 4], [1, 4, 2, 1, 4],
        [1, 2, 3, 2, 2], [1, 1, 8, 1, 1], [1, 1, 3, 1, 1], [1, 3, 1, 1, 3], [1, 1, 5, 4, 4], [1, 2, 5, 4, 4], [1, 1, 6, 1, 1], [1, 3, 2, 1, 3],
        [1, 1, 16, 1, 1],
    ];

    private static readonly int[][] FixedDividerPatterns =
    [
        [8, 1, 1, 8, 8], [6, 1, 1, 6, 6], [4, 1, 1, 4, 4], [3, 1, 1, 3, 3], [2, 1, 1, 2, 2], [3, 2, 2, 3, 6], [4, 3, 3, 4, 12], [5, 4, 4, 5, 20],
        [1, 1, 1, 1, 1], [4, 5, 5, 4, 20], [3, 4, 4, 3, 12], [2, 2, 3, 2, 6], [1, 2, 2, 1, 2], [1, 3, 3, 1, 3], [1, 4, 4, 1, 4], [1, 6, 6, 1, 6],
        [1, 8, 8, 1, 8],
    ];

    private static readonly byte[][] DrumPatterns =
    [
        [1, 0, 0, 0, 2, 0, 0, 0], [0, 0, 1, 0, 2, 0, 0, 0], [1, 0, 1, 0, 2, 0, 0, 0], [0, 0, 1, 0, 2, 0, 0, 2], [1, 0, 1, 0, 2, 0, 1, 0],
        [0, 2, 1, 0, 2, 0, 0, 2], [1, 0, 0, 0, 2, 0, 1, 0], [0, 2, 1, 0, 2, 0, 1, 2], [1, 0, 0, 1, 2, 0, 0, 0], [0, 2, 1, 1, 2, 0, 1, 2],
        [1, 0, 0, 1, 2, 0, 1, 0], [0, 2, 1, 1, 2, 2, 1, 2], [1, 0, 0, 1, 2, 0, 1, 2], [0, 2, 0, 1, 2, 0, 1, 2], [1, 0, 1, 1, 2, 0, 1, 2],
        [2, 0, 1, 2, 0, 1, 2, 0], [1, 2, 1, 1, 2, 0, 1, 2], [2, 0, 1, 2, 0, 1, 2, 2],
    ];

    /// <summary>The deja vu of the knob (0 to 1) as marbles.cc hands it on: a dead band around the middle that locks the loop (0.5).</summary>
    public static float DejaVuOfKnob(float knob)
    {
        if (knob < 0.47f)
        {
            return knob * 1.06382978723f;
        }

        return knob > 0.53f ? 0.5f + ((knob - 0.53f) * 1.06382978723f) : 0.5f;
    }

    /// <summary>
    /// Runs the module for <paramref name="steps"/> clock steps and gives the pulses of the channels asked for (in time order per channel, channel by
    /// channel), at most <see cref="MaxEvents"/>. The seeds start the generators of the t section and of X1, X2 and X3. <paramref name="durations"/>
    /// gets the length of every step from the reset step on, when given.
    /// </summary>
    public static List<MarblesEvent> Run(
        MarblesSettings s, uint seedT, uint seedX1, uint seedX2, uint seedX3, int steps, bool[] channels, List<float>? durations = null)
    {
        List<(int Channel, int Tick, double Offset, double Spacing)> pulses = [];
        durations ??= [];
        durations.Clear();
        TSection t = new(s, new MarblesRandomStream(seedT));
        t.Reset(pulses);
        durations.Add(1.0f);
        double start = 0.0;
        for (int tick = 0; start < steps || tick < t.PatternEnd; tick++)
        {
            float duration = t.Step(tick, pulses);
            durations.Add(duration);
            start += duration;
            if (tick > steps + 64 && start >= steps)
            {
                break;   // a jitter that slows the clock to its extreme cannot keep the run going for ever
            }
        }

        // the start of every step (step -1 is the reset step), from the durations the jitter gave
        double[] starts = new double[durations.Count + 1];
        starts[0] = -1.0;
        for (int i = 0; i < durations.Count; i++)
        {
            starts[i + 1] = starts[i] + durations[i];
        }

        uint[] seeds = [seedX1, seedX2, seedX3];
        List<MarblesEvent> events = [];
        for (int channel = 0; channel < 3; channel++)
        {
            if (!channels[channel])
            {
                continue;
            }

            XChannel x = new(s, new MarblesRandomStream(seeds[channel]));
            foreach ((int c, int tick, double offset, double spacing) in pulses)
            {
                if (c != channel)
                {
                    continue;
                }

                int whole = (int)Math.Floor(offset);
                int at = tick + whole + 1;     // index into starts (step -1 is index 0)
                if (at + 1 >= starts.Length)
                {
                    break;
                }

                double position = starts[at] + ((offset - whole) * (starts[at + 1] - starts[at]));
                if (tick == -1 && offset == 0.0)
                {
                    continue;   // a pulse on the very first sample: the ramp of the x channel has not moved yet, so X takes no value
                }

                (float voltage, float quantized) = x.Next();
                if (position < 0.0)
                {
                    continue;
                }

                if (position >= steps || events.Count >= MaxEvents)
                {
                    break;
                }

                float pitch = s.Steps >= 0.5f ? quantized : voltage;
                events.Add(new MarblesEvent(channel, position, tick + whole, offset - whole, spacing, voltage, quantized, pitch));
            }
        }

        return events;
    }

    /// <summary>TGenerator at the step level.</summary>
    private sealed class TSection
    {
        private readonly MarblesSettings s;
        private readonly MarblesSequence sequence;
        private readonly HysteresisQuantizer2 biasQuantizer = new();
        private readonly int[] streakCounter = new int[MarkovHistorySize];
        private readonly int[] markovHistory = new int[MarkovHistorySize];
        private readonly bool[] mustComplete = new bool[2];
        private readonly float[] vector = new float[6];
        private int markovHistoryPtr;
        private int drumPatternStep;
        private int drumPatternIndex;
        private int dividerPatternLength;
        private float jitterMultiplier = 1.0f;
        private float phaseDifference;

        public TSection(MarblesSettings settings, MarblesRandomStream stream)
        {
            s = settings;
            sequence = new MarblesSequence(stream);
            biasQuantizer.Init(NumDividerPatterns, 0.1f, false);
            sequence.SetDejaVu(s.TDejaVu);
            sequence.SetLength(s.Length);
        }

        /// <summary>Gets the first step after the last pattern that was started (the run must reach it to place every pulse of the pattern).</summary>
        public int PatternEnd { get; private set; }

        // vector: pulse_width[0], pulse_width[1], u[0], u[1], p, jitter
        private float U0 => vector[2];

        private float U1 => vector[3];

        /// <summary>The reset of TGenerator::Process (step -1).</summary>
        public void Reset(List<(int, int, double, double)> pulses)
        {
            sequence.Reset();
            dividerPatternLength = 0;
            drumPatternStep = DrumPatternSize;
            if (s.Model != MarblesModel.Divider)
            {
                sequence.NextVector(vector);
                Configure(-1, pulses);
            }
        }

        /// <summary>The clock passes step <paramref name="tick"/>: a new random vector, the jitter of this step, the pulses. Returns the step's length.</summary>
        public float Step(int tick, List<(int, int, double, double)> pulses)
        {
            sequence.NextVector(vector);
            float jitterAmount = s.Jitter * s.Jitter * s.Jitter * s.Jitter * 36.0f;
            float x = MarblesDistributions.FastBetaDistributionSample(vector[5]);
            float multiplier = Units.SemitonesToRatio(((x * 2.0f) - 1.0f) * jitterAmount);
            multiplier *= phaseDifference > 0.0f ? 1.0f + phaseDifference : 1.0f / (1.0f - phaseDifference);
            jitterMultiplier = multiplier;
            Configure(tick, pulses);

            // the master ramp runs at the clock times the multiplier, so the step lasts 1 / multiplier; the drift it leaves is caught up later
            float duration = 1.0f / jitterMultiplier;
            phaseDifference += duration - 1.0f;
            return duration;
        }

        private void Configure(int tick, List<(int, int, double, double)> pulses)
        {
            switch (s.Model)
            {
                case MarblesModel.Coin:
                    Schedule(tick, pulses, ComplementaryBernoulli());
                    break;
                case MarblesModel.Independent:
                    Schedule(tick, pulses, IndependentBernoulli());
                    break;
                case MarblesModel.ThreeStates:
                    Schedule(tick, pulses, ThreeStates());
                    break;
                case MarblesModel.Drums:
                    Schedule(tick, pulses, Drums());
                    break;
                case MarblesModel.Markov:
                    Schedule(tick, pulses, Markov());
                    break;
                default:
                    Divide(tick, pulses);
                    break;
            }

            // the clock channel t2 fires at every step of the song
            if (tick >= 0)
            {
                pulses.Add((1, tick, 0.0, 1.0));
            }
        }

        // ScheduleOutputPulses with SlaveRamp::Init(must_complete, ...): a ramp that was told to complete starts again at this step (a pulse); the
        // new bit says whether the ramp of this step completes, so it fires at the next step
        private void Schedule(int tick, List<(int, int, double, double)> pulses, int bitmask)
        {
            for (int i = 0; i < 2; i++)
            {
                if (mustComplete[i])
                {
                    pulses.Add((i == 0 ? 0 : 2, tick, 0.0, 1.0));
                }

                mustComplete[i] = (bitmask & (1 << i)) != 0;
            }
        }

        private int ComplementaryBernoulli()
        {
            int bitmask = 0;
            for (int i = 0; i < 2; ++i)
            {
                if ((U0 > s.TBias) ^ ((i & 1) != 0))
                {
                    bitmask |= 1 << i;
                }
            }

            return bitmask;
        }

        private int IndependentBernoulli()
        {
            int bitmask = 0;
            for (int i = 0; i < 2; ++i)
            {
                if (((i == 0 ? U0 : U1) > s.TBias) ^ ((i & 1) != 0))
                {
                    bitmask |= 1 << i;
                }
            }

            return bitmask;
        }

        private int ThreeStates()
        {
            int bitmask = 0;
            float pNone = 0.75f - MathF.Abs(s.TBias - 0.5f);
            float threshold = pNone + ((1.0f - pNone) * (0.25f + (s.TBias * 0.5f)));
            for (int i = 0; i < 2; ++i)
            {
                float u = U0;
                if (u > pNone && ((u > threshold) ^ ((i & 1) != 0)))
                {
                    bitmask |= 1 << i;
                }
            }

            return bitmask;
        }

        private int Drums()
        {
            ++drumPatternStep;
            if (drumPatternStep >= DrumPatternSize)
            {
                drumPatternStep = 0;
                float u = U0 * 2.0f * MathF.Abs(s.TBias - 0.5f);
                drumPatternIndex = (int)(18.0f * u);
                if (s.TBias <= 0.5f)
                {
                    drumPatternIndex -= drumPatternIndex % 2;
                }
            }

            return DrumPatterns[drumPatternIndex][drumPatternStep];
        }

        private int Markov()
        {
            int bitmask = 0;
            float b = (1.5f * s.TBias) - 0.5f;
            markovHistory[markovHistoryPtr] = 0;
            int p = markovHistoryPtr;
            for (int i = 0; i < 2; ++i)
            {
                int mask = 1 << i;
                bool periodic = (markovHistory[(p + 8) % MarkovHistorySize] & mask) != 0;
                bool simultaneous = (markovHistory[(p + 8) % MarkovHistorySize] & ~mask) != 0;
                bool dense = (markovHistory[(p + 1) % MarkovHistorySize] & mask) != 0;
                bool alternate = (markovHistory[(p + 4) % MarkovHistorySize] & ~mask) != 0;
                float logit = -1.5f;
                logit += streakCounter[i] > 24 ? 10.0f : 0.0f;
                logit += 8.0f * MathF.Abs(b) * (periodic ? b : -b);
                logit -= 2.0f * (simultaneous ? b : -b);
                logit -= 1.0f * (dense ? b : 0.0f);
                logit += 1.0f * (alternate ? b : 0.0f);
                logit = StmDsp.Constrain(logit, -10.0f, 10.0f);
                float probability = MarblesTables.Logit[(int)((logit * 12.8f) + 128.0f)];
                bool state = (i == 0 ? U0 : U1) < probability;
                if (sequence.DejaVu >= vector[4])
                {
                    state = (markovHistory[(p + sequence.Length) % MarkovHistorySize] & mask) != 0;
                }

                if (state)
                {
                    bitmask |= mask;
                    streakCounter[i] = 0;
                }
                else
                {
                    ++streakCounter[i];
                }
            }

            markovHistory[p] |= bitmask;
            markovHistoryPtr = (p + MarkovHistorySize - 1) % MarkovHistorySize;
            return bitmask;
        }

        // CLUSTERS and DIVIDER: a pattern of two ratios to the clock that lasts its length in steps; SlaveRamp::Init(length, ratio, ...) fires at
        // the start and every q/p steps after it
        private void Divide(int tick, List<(int, int, double, double)> pulses)
        {
            --dividerPatternLength;
            if (dividerPatternLength > 0)
            {
                return;
            }

            int[] pattern;
            if (s.Model == MarblesModel.Divider)
            {
                pattern = FixedDividerPatterns[biasQuantizer.Process(s.TBias)];
            }
            else
            {
                float strength = MathF.Abs(s.TBias - 0.5f) * 2.0f;
                float u = U0;
                u *= u + (strength * strength * (1.0f - u));
                u *= strength;
                pattern = DividerPatterns[(int)(u * 17.0f)];
                if (s.TBias < 0.5f)
                {
                    pattern = [pattern[2], pattern[3], pattern[0], pattern[1], pattern[4]];
                }
            }

            int length = pattern[4];
            for (int i = 0; i < 2; i++)
            {
                int ratioP = pattern[2 * i], ratioQ = pattern[(2 * i) + 1];
                for (int j = 0; (long)j * ratioQ < (long)length * ratioP; j++)
                {
                    pulses.Add((i == 0 ? 0 : 2, tick, (double)j * ratioQ / ratioP, (double)ratioQ / ratioP));
                }
            }

            dividerPatternLength = length;
            PatternEnd = tick + length;
        }
    }

    /// <summary>OutputChannel of output_channel.cc (no register mode), with its own RandomSequence and the quantizer of the chosen scale.</summary>
    private sealed class XChannel
    {
        private readonly MarblesSequence sequence;
        private readonly MarblesQuantizer quantizer;
        private readonly float spread;
        private readonly float bias;
        private readonly float steps;
        private readonly float scale;
        private readonly float offset;

        public XChannel(MarblesSettings s, MarblesRandomStream stream)
        {
            sequence = new MarblesSequence(stream);
            quantizer = new MarblesQuantizer(s.Scale);

            // XYGenerator::Process with control mode identical (amount 1)
            spread = 0.5f + ((s.Spread - 0.5f) * 1.0f);
            bias = 0.5f + ((s.XBias - 0.5f) * 1.0f);
            steps = 0.5f + ((s.Steps - 0.5f) * 1.0f);
            (scale, offset) = s.Range switch { MarblesRange.Narrow => (2.0f, 0.0f), MarblesRange.Positive => (5.0f, 0.0f), _ => (10.0f, -5.0f) };
            sequence.SetLength(s.Length);
            sequence.SetDejaVu(s.XDejaVu);
            sequence.Reset();
        }

        /// <summary>GenerateNewVoltage and the quantizer: the value X takes at a pulse of its t channel.</summary>
        public (float Voltage, float Quantized) Next()
        {
            float u = sequence.NextValue();
            float degenerateAmount = 1.25f - (spread * 25.0f);
            float bernoulliAmount = (spread * 25.0f) - 23.75f;
            degenerateAmount = StmDsp.Constrain(degenerateAmount, 0.0f, 1.0f);
            bernoulliAmount = StmDsp.Constrain(bernoulliAmount, 0.0f, 1.0f);
            float value = MarblesDistributions.BetaDistributionSample(u, spread, bias);
            float bernoulliValue = u >= (1.0f - bias) ? 0.999999f : 0.0f;
            value += degenerateAmount * (bias - value);
            value += bernoulliAmount * (bernoulliValue - value);
            float voltage = (value * scale) + offset;
            return (voltage, quantizer.Process(voltage, (2.0f * steps) - 1.0f));
        }
    }
}
