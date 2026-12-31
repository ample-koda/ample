using System.Buffers.Binary;
using System.Globalization;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>The audio effect blocks (eq, distortion, delay, reverb, compressor, filter). All use integer arithmetic only, so the same input and parameters give the same bytes everywhere.</summary>
public static class AudioEffects
{
    /// <summary>Gets the effect renderers.</summary>
    public static IReadOnlyList<IBlockRenderer> All { get; } = new IBlockRenderer[]
    {
        new VolumeRenderer(),
        new CutRenderer(),
        new ShiftRenderer(),
        new JoinRenderer(),
        new Effect("eq", Eq, null, "5"),
        new Effect("distortion", Distortion, null, "4"),   // 4: oversample 4x (ample 3)
        new Effect("delay", Delay, null, "3"),
        new Effect("reverb", (p, x, rate) => Reverb(p, x, rate, false), (p, rate, l, rt) => (Reverb(p, l, rate, false), Reverb(p, rt, rate, true)), "8"),
        new Effect(
            "compressor",
            (p, x, rate) => Compress(p, rate, null, null, x)[0],
            (p, rate, l, rt) => { int[][] both = Compress(p, rate, null, null, l, rt); return (both[0], both[1]); },
            "9",
            (p, rate, key, thresholds, channels) => Compress(p, rate, key, thresholds, channels)),
        new Effect("filter", Filter, null, "7"),
        new Effect("limiter", (p, x, rate) => Limit(p, rate, null, [x])[0], (p, rate, l, rt) => { int[][] both = Limit(p, rate, null, [l, rt]); return (both[0], both[1]); }, "3",
            keyedProcess: (p, rate, key, _, channels) => Limit(p, rate, key, channels)),
        new Effect("gate", (p, x, rate) => Gate(p, rate, null, [x])[0], (p, rate, l, rt) => { int[][] both = Gate(p, rate, null, [l, rt]); return (both[0], both[1]); }, "4",
            keyedProcess: (p, rate, key, _, channels) => Gate(p, rate, key, channels)),
        new Effect("deesser", (p, x, rate) => DeEss(p, rate, x)[0], (p, rate, l, rt) => { int[][] both = DeEss(p, rate, l, rt); return (both[0], both[1]); }, "5"),
        new Effect("chorus", (p, x, rate) => Chorus(p, x, rate, 0), (p, rate, l, rt) => (Chorus(p, l, rate, 0), Chorus(p, rt, rate, 1)), "4"),
        new Effect("flanger", (p, x, rate) => ModDelay(x, rate, 3,
            Math.Clamp(p("depth", 200), 100, 300), Math.Clamp(p("period", 200000), 10000, 1000000),
            Math.Clamp(p("feedback", 5000), 0, 9000), Math.Clamp(p("mix", 5000), 0, 10000)), null, "2"),
        new Effect("phaser", Phase, null, "2"),
        new Effect("bitcrusher", Crush, null, "2"),   // 2: bits and downsample follow curves
        new Effect("pitch", (p, x, rate) => TimeStretch.PitchShift(x, p("semitones", 0), rate, p("method", TimeStretch.MethodWsola)), null, "2"),
        new Effect("stretch", (p, x, rate) => TimeStretch.Speed(x, p("speed", 10000), rate), null, "2"),
        new Effect("width", (p, x, rate) => x, (p, rate, l, rt) => Width(p, l, rt), "2"),
        new Panner(),
        new Duck(),
        new Scratch(),
    }.Select(renderer => (IBlockRenderer)new AudioRateRenderer(renderer)).ToArray();

    private sealed class Effect(string blockType, Func<Func<string, int, int>, int[], int, int[]> process, Func<Func<string, int, int>, int, int[], int[], (int[] Left, int[] Right)>? stereoProcess = null, string version = "1", Func<Func<string, int, int>, int, int[]?, int[]?, int[][], int[][]>? keyedProcess = null) : IBlockRenderer
    {
        public string BlockType => blockType;

        public string Id => "builtin." + blockType;

        public string Version => version;

        // the filter 2.0 (ID03): the filters of the voice engine on each channel, with the cutoff (hundredths of a hertz) and resonance of every sample
        private static RenderOutput FilterTwo(
            RenderRequest r, StereoBuffer both, int rate, int[] cutoffs, double resonance, bool resonanceAutomated, bool stereo, CancellationToken token,
            float[]? floatLeft = null, float[]? floatRight = null)
        {
            string Text(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
                ? v
                : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            static double Number(string text) =>
                double.TryParse(text.Replace("%", string.Empty, StringComparison.Ordinal).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
            Voice.FilterSpec spec = new(
                Type: Text("type") is { Length: > 0 } type ? type : "lowpass",
                Model: Text("model"),
                Slope: int.TryParse(Text("slope"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int slope) ? slope : 12,
                Resonance: resonance,
                Drive: Math.Clamp(Number(Text("drive")), 0, 100),
                GainDb: Math.Clamp(Decibels.Hundredths(Text("gain"), 0) / 100.0, -24, 24),
                Vowel: Math.Clamp(Number(Text("vowel")), 0, 4));
            int[]? resonances = resonanceAutomated
                ? Automation.CurveCenti(Text("resonance"), r.SamplesPerBar, r.SampleRate, r.FirstBar, both.Left.Length, 0, 100)
                : null;
            // curves step 5: drive, gain and vowel written as curves are set every FilterCurveBlock samples (a vowel morph, a swell of the drive)
            double[]? Curve(string name, double min, double max) => CurveReader.PerSample(Text(name), r.SamplesPerBar, rate, r.FirstBar, both.Left.Length, min, max);
            double[]? driveCurve = Curve("drive", 0, 100), gainCurve = Curve("gain", -24, 24), vowelCurve = Curve("vowel", 0, 4);
            bool curved = driveCurve is not null || gainCurve is not null || vowelCurve is not null;
            short[] Run(short[] channel)
            {
                Voice.Filters filter = new(spec, rate);
                short[] output = new short[channel.Length];
                for (int i = 0; i < channel.Length; i++)
                {
                    if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                    if (curved && i % FilterCurveBlock == 0)
                    {
                        filter.Set(CurveReader.At(driveCurve, i, spec.Drive), CurveReader.At(gainCurve, i, spec.GainDb), CurveReader.At(vowelCurve, i, spec.Vowel));
                    }

                    double y = filter.Process(channel[i] / 32768.0, cutoffs[i] / 100.0, resonances is null ? resonance : resonances[i] / 100.0);
                    output[i] = FixedAudio.Clip((int)Math.Clamp(Math.Round(y * 32768), int.MinValue, int.MaxValue));
                }

                return output;
            }

            // ample 3: the same filter on the float samples, nothing rounded and no clip
            float[] RunFloat(float[] channel)
            {
                Voice.Filters filter = new(spec, rate);
                float[] output = new float[channel.Length];
                for (int i = 0; i < channel.Length; i++)
                {
                    if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                    if (curved && i % FilterCurveBlock == 0)
                    {
                        filter.Set(CurveReader.At(driveCurve, i, spec.Drive), CurveReader.At(gainCurve, i, spec.GainDb), CurveReader.At(vowelCurve, i, spec.Vowel));
                    }

                    output[i] = (float)filter.Process(channel[i], cutoffs[i] / 100.0, resonances is null ? resonance : resonances[i] / 100.0);
                }

                return output;
            }

            if (floatLeft is not null)
            {
                float[] first = RunFloat(floatLeft);
                return new RenderOutput("out", FloatTake.Encode(first, stereo ? RunFloat(floatRight!) : null, rate));
            }

            short[] left = Run(both.Left);
            return stereo
                ? new RenderOutput("out", StereoWav.Encode(new StereoBuffer(left, Run(both.Right)), rate))
                : new RenderOutput("out", Wav.Encode(left, rate, token));
        }

        private static int[] MixCurve(RenderRequest r, string text, int length)   // hundredths of a percent
        {
            static int Held(int value) => Math.Clamp(value, 0, 10000);
            if (Fades.Is(text))
            {
                int[] amounts = Fades.Amount(Fades.Parse(text), r.SampleRate, r.SamplesPerBar, r.FirstBar, length);
                return [.. amounts.Select(a => (int)((long)a * 10000 / 32768))];
            }

            // the sample reader: a point in seconds or in bars with decimals is read as written; a whole bar, lfo, env and a control give the values the
            // whole-bar reader gave (the same points, the same straight lines), so a curve that was read before sounds the same
            return Automation.CurveAt(Automation.ParseSamples(text, r.SamplesPerBar, r.SampleRate, 100), r.FirstBar, r.SamplesPerBar, length, Held);
        }

        private static (double[] Left, double[] Right, int Rate, bool Stereo) InputOf(RenderRequest r, byte[]? input)
        {
            if (input is null)
            {
                int silent = r.BarCount * r.SamplesPerBar;
                return (new double[silent], new double[silent], r.SampleRate, false);
            }

            if (FloatTake.Is(input) && FloatTake.Makes(r.Block.Type, true, r.FloatMode))
            {
                // ample 3: the float take as it is, at the 16-bit scale of the maths (full scale 32768), nothing rounded
                (double[] sl, double[] sr, bool floatStereo, int floatRate) = FloatTake.DecodeScaled(input);
                return (sl, floatStereo ? sr : (double[])sl.Clone(), floatRate, floatStereo);   // two arrays, as before: a processor may write one side
            }

            (StereoBuffer channels, int rate) = ChannelAudio.Decode(input);
            return ([.. channels.Left.Select(v => (double)v)], [.. channels.Right.Select(v => (double)v)], rate, ChannelAudio.IsStereo(input));
        }

        private static RenderOutput Output(RenderRequest r, double[] left, double[] right, int rate, bool stereo, CancellationToken cancellationToken)
        {
            if (FloatTake.Makes(r.Block.Type, true, r.FloatMode))
            {
                // ample 3: divided by 32768 and written as a float take, with no rounding and no clip
                return new RenderOutput("out", FloatTake.EncodeScaled(left, stereo ? right : null, rate));
            }

            static short[] Whole(double[] x) => [.. x.Select(v => FixedAudio.Clip((long)Math.Round(v)))];
            return new RenderOutput("out", stereo ? StereoWav.Encode(new StereoBuffer(Whole(left), Whole(right)), rate) : Wav.Encode(Whole(left), rate, cancellationToken));
        }

        private static Func<int, double> MixLane(RenderRequest r, string text, int length, int fallback)
        {
            if (Automation.Is(text))
            {
                int[] curve = MixCurve(r, text, length);
                return i => curve[i] / 10000.0;
            }

            double fixedMix = Math.Clamp(Decibels.Hundredths(text, fallback), 0, 10000) / 10000.0;
            return _ => fixedMix;
        }

        // freeze: off, on, a percent or a curve, as a level 0..1 per frame
        private static Func<int, double> FreezeLane(RenderRequest r, string text, int length)
        {
            string t = text.Trim();
            if (t.Length == 0 || t == "off") return _ => 0;
            if (t == "on") return _ => 1;
            double[]? curve = CurveReader.PerSample(t, r.SamplesPerBar, r.SampleRate, r.FirstBar, length, 0, 100);
            double fixedFreeze = Math.Clamp(Decibels.Hundredths(t, 0), 0, 10000) / 10000.0;
            return curve is null ? _ => fixedFreeze : i => curve[Math.Min(i, curve.Length - 1)] / 100;
        }

        private static RenderOutput DelayWithSections(RenderRequest r, Func<string, string> text, byte[]? input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            double bpm = r.Span is null ? rate * 60.0 * r.BeatsPerBar / r.SamplesPerBar : r.BaseTempo;
            DelayPatch patch = SynthPatchReader.ReadDelay(r.Block.Name, r.Block.Sections, r.Template.Sections, bpm);
            (string sync, bool step) = DelaySync(text("sync"));
            double[]? timeCurve = null;
            double shared;

            // a note value in a song whose tempo changes: the echo follows the tempo (SyncedDelay)
            SyncedDelay? Follows(double quarters, double mostMs) =>
                r.Span is { } span && quarters > 0 ? new SyncedDelay(span.Clock, quarters, step, rate, mostMs / 1000) : null;
            SyncedDelay? sharedFollows = null;
            if (sync.Length > 0 && sync != "off")
            {
                shared = Math.Round(Math.Min(SynthPatchReader.MaxEchoMs, Modulators.SyncedSeconds(sync, bpm) * 1000) * rate / 1000.0);
                sharedFollows = Follows(Modulators.SyncedSeconds(sync, 60), SynthPatchReader.MaxEchoMs);
            }
            else
            {
                timeCurve = CurveReader.PerSample(text("time"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 1, 2000);
                shared = DelayTime.Samples(text("time"), rate, DelayTime.Word.IsLegacy(r.Block));
            }

            if (patch.Taps is { } taps)
            {
                // the taps section: a fixed number of copies, no feedback (DelayTwo.Taps)
                if (r.Block.Parameters.Any(p => p.Name == "feedback"))
                {
                    throw new AmpleException("AMP5351", $"{r.Block.Name}: taps: taps has no feedback (each echo is gain-step below the one before): leave feedback out");
                }

                double every = taps.TimeMs > 0 ? Math.Round(taps.TimeMs * rate / 1000.0)
                    : timeCurve is null ? shared : throw new AmpleException("AMP5351", $"{r.Block.Name}: taps: the time of the taps is fixed: write time in the taps section");
                SyncedDelay? tapFollows = taps.TimeMs > 0 ? Follows(patch.TapQuarters, SynthPatchReader.MaxEchoMs) : sharedFollows;
                if ((tapFollows?.Longest ?? every) * taps.Count * 1000.0 / rate > SynthPatchReader.MaxTapSpanMs)
                {
                    throw new AmpleException("AMP5351", $"{r.Block.Name}: taps: count x time is longer than {SynthPatchReader.MaxTapSpanMs:0} ms");
                }

                (double[] tl, double[] tr) = DelayTwo.Taps(taps, patch.Dry, left, right, MixLane(r, text("mix"), left.Length, 3000), rate, every,
                    (long)(r.FirstBar - 1) * r.SamplesPerBar, tapFollows);
                return Output(r, tl, tr, rate, true, cancellationToken);
            }

            SyncedDelay? leftFollows = patch.LeftMs > 0 ? Follows(patch.LeftQuarters, SynthPatchReader.MaxEchoMs) : sharedFollows;
            SyncedDelay? rightFollows = patch.RightMs > 0 ? Follows(patch.RightQuarters, SynthPatchReader.MaxEchoMs) : sharedFollows;
            double longest = Math.Max(timeCurve is null ? shared : 2000 * rate / 1000.0, Math.Max(patch.LeftMs, patch.RightMs) * rate / 1000.0);
            longest = Math.Max(longest, Math.Max(leftFollows?.Longest ?? 0, rightFollows?.Longest ?? 0));
            Func<int, double> Side(double ms, SyncedDelay? follows)
            {
                if (follows is not null) return i => follows.At(i);
                if (ms > 0)
                {
                    double own = Math.Round(ms * rate / 1000.0);
                    return _ => own;
                }

                return timeCurve is null ? _ => shared : i => timeCurve[Math.Min(i, timeCurve.Length - 1)] * rate / 1000.0;
            }

            double[]? feedbackCurve = CurveReader.PerSample(text("feedback"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 0, 90);
            double feedback = Math.Clamp(Decibels.Hundredths(text("feedback"), 3500), 0, 9000) / 10000.0;
            DelayTwo.Lanes lanes = new(
                Side(patch.LeftMs, leftFollows), Side(patch.RightMs, rightFollows), feedbackCurve is null ? _ => feedback : i => feedbackCurve[Math.Min(i, feedbackCurve.Length - 1)] / 100,
                MixLane(r, text("mix"), left.Length, 3000), FreezeLane(r, patch.Freeze, left.Length));
            (double[] l, double[] rr) = DelayTwo.Process(patch, left, right, lanes, rate, longest, (long)(r.FirstBar - 1) * r.SamplesPerBar);
            return Output(r, l, rr, rate, stereo || patch.Mode != "mono" || patch.Pan != 0, cancellationToken);
        }

        // compressor 2.0: knee, types, detector, look-ahead, hold, auto release, key filters, parallel mix (CompressorTwo)
        private static IReadOnlyList<RenderOutput> CompressorWithSections(RenderRequest r, Func<string, string> text, byte[]? input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            CompressorPatch patch = SynthPatchReader.ReadCompressor(r.Block.Name, r.Block.Sections, r.Template.Sections);
            int length = left.Length;
            // mode nectar: the measured law (CompressorNectar) in place of the detector and the smoothing; the options it does not use are refused
            bool nectar = text("mode") == "nectar";
            if (nectar)
            {
                RefuseUnusedByNectar(r);
                Refuse(r, "ratio", text("ratio"), 1, 30, "(mode nectar)");
                patch = patch with { Mode = "nectar" };
            }

            Refuse(r, "ratio", text("ratio"), 0.4, 30, "(version 2.0)");
            Refuse(r, "attack", text("attack"), 0, 500, "(version 2.0)");
            Refuse(r, "release", text("release"), 1, 4000, "(version 2.0)");
            Refuse(r, "makeup", text("makeup"), -30, 30, "(version 2.0)");
            Func<int, double> Lane(string name, double min, double max, int fallback)
            {
                double[]? curve = CurveReader.PerSample(text(name), r.SamplesPerBar, rate, r.FirstBar, length, min, max);
                double fixedValue = Math.Clamp(Decibels.Hundredths(text(name), fallback) / 100.0, min, max);
                return curve is null ? _ => fixedValue : i => curve[Math.Min(i, curve.Length - 1)];
            }

            Func<int, double> threshold = Lane("threshold", -60, 0, -1800);
            CompressorTwo.Lanes lanes = new(
                threshold, Lane("ratio", 0.4, 30, 400), Lane("attack", 0, 500, 1000), Lane("release", 1, 4000, 12000), Lane("makeup", -30, 30, 0),
                MixLane(r, patch.Mix, length, 10000));
            double[][]? key = null;
            double lowCut = patch.KeyLowCutHz;
            if (r.Inputs.TryGetValue("key", out byte[]? keyAudio))
            {
                (StereoBuffer keyChannels, _) = ChannelAudio.Decode(keyAudio);
                key = [[.. keyChannels.Left.Select(v => (double)v)], [.. keyChannels.Right.Select(v => (double)v)]];
                lowCut = Math.Max(lowCut, Decibels.Hundredths(text("keyFilter"), 0) / 100.0);
            }

            double[] meter = new double[length];
            double[][] both = CompressorTwo.Process(patch, stereo ? [left, right] : [left], key, lowCut, lanes, rate, meter);
            return [Output(r, both[0], stereo ? both[1] : both[0], rate, stereo, cancellationToken), ReductionOutput(r, meter, rate)];
        }

        // the reduction output of a compressor 2.0: a control<dB> at 1000 values per second, the largest reduction in each millisecond in thousandths of a dB
        // (positive: turned down, negative: turned up), 0 where nothing happens
        private static RenderOutput ReductionOutput(RenderRequest r, double[]? meter, int rate)
        {
            int length = meter?.Length ?? 0;
            int count = (int)(((long)length * ControlCurve.Rate / rate) + 1);
            int[] values = new int[count];
            if (meter is not null)
            {
                bool[] seen = new bool[count];
                for (int i = 0; i < length; i++)
                {
                    int k = (int)((long)i * ControlCurve.Rate / rate);
                    double v = Math.Clamp(meter[i], -120, 120);
                    int thousandths = (int)Math.Round(v * 1000);
                    if (!seen[k] || thousandths > values[k])
                    {
                        values[k] = thousandths;
                        seen[k] = true;
                    }
                }
            }

            return new RenderOutput("reduction", new ControlCurve(r.FirstBar, "dB", values).Encode());
        }

        // a number outside its range is refused with AMP5351 (a curve is held to its range by the curve reader); the web twin says the same
        // mode nectar has its own detector and timing: the curve type and range, the detector and the time sections are errors
        internal static readonly string[] NectarUnused = ["curve.type", "curve.range", "detector", "time"];

        // what mode nectar does take, named in its error
        internal const string NectarWorks = "threshold, ratio, attack, release, makeup, knee (or curve { knee }), key and output { mix auto-gain } work";

        private static void RefuseUnusedByNectar(RenderRequest r)
        {
            foreach (SectionNode section in r.Block.Sections)
            {
                foreach (Parameter parameter in section.Parameters)
                {
                    string at = $"{section.Kind}.{parameter.Name}";
                    if (NectarUnused.Contains(section.Kind) || NectarUnused.Contains(at))
                    {
                        throw new AmpleException("AMP5351", $"{r.Block.Name}: mode nectar does not use {section.Kind} {parameter.Name} (its detector and timing are measured): leave it out; "
                            + NectarWorks);
                    }
                }
            }
        }

        private static void Refuse(RenderRequest r, string name, string value, double min, double max, string suffix)
        {
            if (value.Length == 0 || Automation.Is(value)) return;
            double v = Decibels.Hundredths(value, (int)(min * 100)) / 100.0;
            if (v < min || v > max) throw new AmpleException("AMP5351", $"{r.Block.Name}: {name} {value} is outside {min} to {max} {suffix}");
        }

        // limiter 2.0: gain in, soft clip, true-peak, knee, hold, release curves, link, key filters, parallel mix (LimiterTwo)
        private static IReadOnlyList<RenderOutput> LimiterWithSections(RenderRequest r, Func<string, string> text, byte[]? input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            LimiterPatch patch = SynthPatchReader.ReadLimiter(r.Block.Name, r.Block.Sections, r.Template.Sections, TruePeakFilter.Word.IsLegacy(r.Block));
            int length = left.Length;
            Refuse(r, "ceiling", text("ceiling"), -24, 0, "dB");
            Refuse(r, "release", text("release"), 1, 4000, "(version 2.0)");
            Refuse(r, "lookahead", text("lookahead"), 0, 100, "(version 2.0)");
            double[]? gainCurve = CurveReader.PerSample(patch.Gain, r.SamplesPerBar, rate, r.FirstBar, length, -12, 36);
            double fixedGain = Math.Clamp(Decibels.Hundredths(patch.Gain, 0) / 100.0, -12, 36);
            LimiterTwo.Lanes lanes = new(gainCurve is null ? _ => fixedGain : i => gainCurve[Math.Min(i, gainCurve.Length - 1)], MixLane(r, patch.Mix, length, 10000));
            double[][]? key = null;
            if (r.Inputs.TryGetValue("key", out byte[]? keyAudio))
            {
                (StereoBuffer keyChannels, _) = ChannelAudio.Decode(keyAudio);
                key = [[.. keyChannels.Left.Select(v => (double)v)], [.. keyChannels.Right.Select(v => (double)v)]];
            }

            double ceiling = Math.Clamp(Decibels.Hundredths(text("ceiling"), -100) / 100.0, -24, 0);
            double release = Math.Clamp(Decibels.Hundredths(text("release"), 10000) / 100.0, 1, 4000);
            double lookahead = Math.Clamp(Decibels.Hundredths(text("lookahead"), 500) / 100.0, 0, 100);
            double[] meter = new double[length];
            double[][] both = LimiterTwo.Process(patch, stereo ? [left, right] : [left], key, ceiling, release, lookahead, lanes, rate, meter);
            return [Output(r, both[0], stereo ? both[1] : both[0], rate, stereo, cancellationToken), ReductionOutput(r, meter, rate)];
        }

        // gate 2.0: expander curve, hysteresis, hold, look-ahead, key filters, parallel mix (GateTwo)
        private static IReadOnlyList<RenderOutput> GateWithSections(RenderRequest r, Func<string, string> text, byte[]? input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            GatePatch patch = SynthPatchReader.ReadGate(r.Block.Name, r.Block.Sections, r.Template.Sections);
            int length = left.Length;
            Refuse(r, "threshold", text("threshold"), -80, 0, "(version 2.0)");
            Refuse(r, "attack", text("attack"), 0, 200, "(version 2.0)");
            Refuse(r, "hold", text("hold"), 0, 4000, "(version 2.0)");
            Refuse(r, "release", text("release"), 1, 4000, "(version 2.0)");
            double[]? curve = CurveReader.PerSample(text("threshold"), r.SamplesPerBar, rate, r.FirstBar, length, -80, 0);
            double fixedThreshold = Math.Clamp(Decibels.Hundredths(text("threshold"), -5000) / 100.0, -80, 0);
            GateTwo.Lanes lanes = new(curve is null ? _ => fixedThreshold : i => curve[Math.Min(i, curve.Length - 1)], MixLane(r, patch.Mix, length, 10000));
            double[][]? key = null;
            if (r.Inputs.TryGetValue("key", out byte[]? keyAudio))
            {
                (StereoBuffer keyChannels, _) = ChannelAudio.Decode(keyAudio);
                key = [[.. keyChannels.Left.Select(v => (double)v)], [.. keyChannels.Right.Select(v => (double)v)]];
            }

            double attack = Math.Clamp(Decibels.Hundredths(text("attack"), 500) / 100.0, 0, 200);
            double hold = Math.Clamp(Decibels.Hundredths(text("hold"), 8000) / 100.0, 0, 4000);
            double release = Math.Clamp(Decibels.Hundredths(text("release"), 15000) / 100.0, 1, 4000);
            double[] meter = new double[length];
            double[][] both = GateTwo.Process(patch, stereo ? [left, right] : [left], key, attack, hold, release, lanes, rate, meter);
            return [Output(r, both[0], stereo ? both[1] : both[0], rate, stereo, cancellationToken), ReductionOutput(r, meter, rate)];
        }

        // the 1.x compressor and chorus keep their old ranges: a value of the 2.0 range without sections is refused, as the template did before
        private static void OldRange(RenderRequest r, Func<string, string> text)
        {
            // one table with the upgrade step of ample 1 songs (they keep the cut of 0.1.32) and the check: OldRanges
            foreach ((string name, double min, double max) in OldRanges.Of(r.Block.Type)) Refuse(r, name, text(name), min, max, OldRanges.Suffix);
        }

        // eq 2.0: a low shelf, a peak and a high shelf as biquads with a Q each (the bands of the peq 2.0 run by PeqRenderer.RunBand), gains and corners that follow curves
        private static RenderOutput EqWithSections(RenderRequest r, Func<string, string> text, byte[]? input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            EqPatch patch = SynthPatchReader.ReadEq(r.Block.Name, r.Block.Sections, r.Template.Sections);
            int length = left.Length;
            PeqRenderer.BandTwo[] bands = PeqRenderer.EqBands(patch, text, (value, min, max) => CurveReader.PerSample(value, r.SamplesPerBar, rate, r.FirstBar, length, min, max), length);
            PeqRenderer.RunTwoD(left, right, stereo, bands, patch.OutputGainDb, rate);
            return Output(r, left, stereo ? right : left, rate, stereo, cancellationToken);
        }

        // distortion 2.0: saturation { model density3 | purestdrive | mackity | tube2 }, the Airwindows models (AirwindowsSaturation); null for model ample (the flat options run)
        private static RenderOutput? DistortionWithSections(RenderRequest r, byte[]? input, CancellationToken cancellationToken)
        {
            DistortionPatch patch = SynthPatchReader.ReadDistortion(r.Block.Name, r.Block.Sections, r.Template.Sections);
            if (patch.Knobs is null) return null;
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            AirwindowsSaturation core = new(patch.Model, rate, patch.Knobs);
            for (int i = 0; i < left.Length; i++)
            {
                if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                double l = left[i] / 32768.0, rr = (stereo ? right[i] : left[i]) / 32768.0;
                core.Next(ref l, ref rr);
                left[i] = l * 32768.0;
                right[i] = rr * 32768.0;
            }

            return Output(r, left, stereo ? right : left, rate, stereo, cancellationToken);
        }

        // bitcrusher 2.0: crusher { model bitglitter }, the Airwindows lo-fi models (AirwindowsLofi); null for model ample (the flat options run)
        private static RenderOutput? BitcrusherWithSections(RenderRequest r, byte[]? input, CancellationToken cancellationToken)
        {
            BitcrusherPatch patch = SynthPatchReader.ReadBitcrusher(r.Block.Name, r.Block.Sections, r.Template.Sections);
            if (patch.Knobs is null) return null;
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            AirwindowsLofi core = new(patch.Model, rate, patch.Knobs);
            for (int i = 0; i < left.Length; i++)
            {
                if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                double l = left[i] / 32768.0, rr = (stereo ? right[i] : left[i]) / 32768.0;
                core.Next(ref l, ref rr);
                left[i] = l * 32768.0;
                right[i] = rr * 32768.0;
            }

            return Output(r, left, stereo ? right : left, rate, stereo, cancellationToken);
        }

        // chorus 2.0: voices, delay, an oscillator on the song clock with shapes, spread, feedback and cuts (ChorusTwo)
        private static RenderOutput ChorusWithSections(RenderRequest r, Func<string, string> text, byte[]? input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, _) = InputOf(r, input);
            double bpm = r.Span is null ? rate * 60.0 * r.BeatsPerBar / r.SamplesPerBar : r.BaseTempo;
            ChorusPatch patch = SynthPatchReader.ReadChorus(r.Block.Name, r.Block.Sections, r.Template.Sections, bpm);
            if (patch.IsEnsemble)
            {
                // voices { model stereo-ensemble }: Airwindows StereoEnsemble, its own two knobs; depth, period and mix of the block are not read (ChorusVersions)
                (double[] l, double[] rr) = StereoEnsembleCore.Process(patch.EnsembleDepth, patch.EnsembleLevel, left, right, rate, cancellationToken);
                return Output(r, l, rr, rate, true, cancellationToken);
            }

            int length = left.Length;
            Refuse(r, "depth", text("depth"), 0, 30, "(version 2.0)");
            double[]? depthCurve = CurveReader.PerSample(text("depth"), r.SamplesPerBar, rate, r.FirstBar, length, 0, 30);
            double[]? periodCurve = CurveReader.PerSample(text("period"), r.SamplesPerBar, rate, r.FirstBar, length, 100, 10000);
            double fixedDepth = Math.Clamp(Decibels.Hundredths(text("depth"), 500) / 100.0, 0, 30);
            double fixedPeriod = Math.Clamp(Decibels.Hundredths(text("period"), 150000) / 100.0, 100, 10000);
            ChorusTwo.Lanes lanes = new(
                depthCurve is null ? _ => fixedDepth : i => depthCurve[Math.Min(i, depthCurve.Length - 1)],
                periodCurve is null ? _ => fixedPeriod : i => periodCurve[Math.Min(i, periodCurve.Length - 1)],
                MixLane(r, text("mix"), length, 5000), periodCurve is not null && patch.RateHz == 0,
                r.Span is { } span && patch.CycleQuarters > 0 ? i => span.Clock.QuartersAt(i * (double)span.Clock.Rate / rate) / patch.CycleQuarters : null);
            double[][] both = ChorusTwo.Process(patch, left, right, lanes, rate, (long)(r.FirstBar - 1) * r.SamplesPerBar);
            return Output(r, both[0], both[1], rate, true, cancellationToken);
        }

        private static RenderOutput ReverbWithSections(RenderRequest r, Func<string, string> text, byte[]? input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, bool stereo) = InputOf(r, input);
            ReverbPatch patch = SynthPatchReader.ReadReverb(r.Block.Name, r.Block.Sections, r.Template.Sections);
            if (patch.Nectar is { } knobs)
            {
                // the measured reverb (room { model nectar }): its own dry and wet levels, a side each, no latency on the dry sound
                double[] inRight = right.Length == left.Length && stereo ? right : left;
                long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
                // the tank sums its input to mono and reads it on both sides
                double[] intoLeft = left, intoRight = inRight;
                if (knobs.Shape == "tank")
                {
                    intoLeft = new double[left.Length];
                    for (int i = 0; i < left.Length; i++) intoLeft[i] = (left[i] + inRight[i]) / 2;
                    intoRight = intoLeft;
                }

                double[] l = ReverbNectar.Wet(knobs, intoLeft, rate, false, origin, cancellationToken), rr = ReverbNectar.Wet(knobs, intoRight, rate, true, origin, cancellationToken);
                for (int i = 0; i < l.Length; i++)
                {
                    l[i] = (left[i] * knobs.Dry) + (l[i] * knobs.Wet);
                    rr[i] = (inRight[i] * knobs.Dry) + (rr[i] * knobs.Wet);
                }

                return Output(r, l, rr, rate, input is not null, cancellationToken);
            }

            if (patch.AlienSpaceship is { } alien)
            {
                // the Airwindows kAlienSpaceship (room { model alien-spaceship }): the plugin mixes its own dry and wet sound; a mono source goes into both inputs
                double[] inRight = right.Length == left.Length && stereo ? right : left;
                (double[] al, double[] ar) = AlienSpaceshipCore.Process(alien.ToArray(), left, inRight, rate, cancellationToken);
                return Output(r, al, ar, rate, input is not null, cancellationToken);
            }

            if (patch.Freeverb is { } free)
            {
                // Jezar's Freeverb (room { model freeverb }): the original mixes its own dry and wet sound; a mono source goes into both inputs
                double[] inRight = right.Length == left.Length && stereo ? right : left;
                Func<int, double> freezeLane = FreezeLane(r, free.Freeze, left.Length);
                (double[] fl, double[] fr) = free.Flavour == "stk"
                    ? ReverbFreeverbStk.Process(free, left, inRight, rate, freezeLane, cancellationToken)
                    : ReverbFreeverb.Process(free, left, inRight, rate, freezeLane, cancellationToken);
                return Output(r, fl, fr, rate, input is not null, cancellationToken);
            }

            if (patch.KCyberCity is { } city)
            {
                // Airwindows kCyberCity (room { model kcybercity }): the plugin mixes its own dry sound; a mono source goes into both inputs
                (double[] cl, double[] cr) = ReverbKCyberCity.Process(city, left, right.Length == left.Length && stereo ? right : left, rate, cancellationToken);
                return Output(r, cl, cr, rate, input is not null, cancellationToken);
            }

            if (Automation.Is(text("size"))) throw new AmpleException("AMP5351", $"{r.Block.Name}: size takes no curve in a reverb with sections");
            double size = Math.Clamp(Decibels.Hundredths(text("size"), 5000), 100, 10000) / 100.0;
            Func<int, double> mix = MixLane(r, text("mix"), left.Length, 2500);
            Func<int, double> freeze = FreezeLane(r, patch.Freeze, left.Length);
            double[] dryRight = right.Length == left.Length && stereo ? right : left;
            double[] wetLeft = ReverbTwo.Wet(patch, left, rate, size, false, freeze), wetRight = ReverbTwo.Wet(patch, dryRight, rate, size, true, freeze);
            if (patch.Width != 1)
            {
                // the width of the room: the side signal of the wet sound, before it meets the dry one
                for (int i = 0; i < wetLeft.Length; i++)
                {
                    double mid = (wetLeft[i] + wetRight[i]) / 2, side = (wetLeft[i] - wetRight[i]) / 2 * patch.Width;
                    wetLeft[i] = mid + side;
                    wetRight[i] = mid - side;
                }
            }

            double[] Mixed(double[] dry, double[] wet) => [.. dry.Select((v, i) => (v * patch.Dry) + (wet[i] * mix(i)))];

            // a mono source gets a stereo room, as the 1.x reverb does
            return Output(r, Mixed(left, wetLeft), Mixed(dryRight, wetRight), rate, input is not null, cancellationToken);
        }

        // width 2.0: the side signal up to ten times; the middle stays
        private static RenderOutput WidthWithSections(RenderRequest r, byte[] input, CancellationToken cancellationToken)
        {
            (double[] left, double[] right, int rate, _) = InputOf(r, input);
            string text = r.Block.Sections.FirstOrDefault(s => s.Kind == "image")?.Parameters.LastOrDefault(p => p.Name == "width")?.Value.Trim().Trim('"') ?? "100";
            double[]? curve = CurveReader.PerSample(text, r.SamplesPerBar, rate, r.FirstBar, left.Length, 0, 1000);
            double fixedWidth = 100;
            string number = text.TrimEnd('%').Trim();
            if (curve is null && (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out fixedWidth) || fixedWidth is < 0 or > 1000))
            {
                throw new AmpleException("AMP5351", $"{r.Block.Name}: image: width {text} is a number from 0 to 1000 or a curve");
            }

            WidthPatch patch = SynthPatchReader.ReadWidth(r.Block.Name, r.Block.Sections, r.Template.Sections);
            double[] l = new double[left.Length], rr = new double[left.Length];
            WidthTwo two = new(patch, rate);   // the same frames as the live twin (StreamingEffects, WidthTwoStream)
            for (int i = 0; i < left.Length; i++)
            {
                double a = left[i], b = right[i];
                two.Next(ref a, ref b, CurveReader.At(curve, i, fixedWidth));
                l[i] = a;
                rr[i] = b;
            }

            return Output(r, l, rr, rate, true, cancellationToken);
        }

        private static int[] Blend(int[] dry, int[] wet, int[] percent)
        {
            int[] y = new int[dry.Length];
            for (int i = 0; i < y.Length; i++)
            {
                y[i] = (int)(((long)dry[i] * (10000 - percent[i]) + ((long)wet[i] * percent[i])) / 10000);
            }

            return y;
        }

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            byte[]? input = r.Inputs.GetValueOrDefault("in");
            bool stereo = input is not null && ChannelAudio.IsStereo(input);
            string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            // delay 2.0: the block has sections; without them nothing below differs
            if (blockType == "delay" && r.Block.Sections.Count > 0 && Text("enabled") != "off")
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([DelayWithSections(r, Text, input, cancellationToken)]);
            }

            if (blockType == "compressor" && r.Block.Sections.Count > 0 && Text("enabled") != "off")
            {
                return ValueTask.FromResult(CompressorWithSections(r, Text, input, cancellationToken));
            }

            if (blockType == "compressor" && r.Block.Sections.Count > 0 && Text("enabled") == "off")
            {
                // off: the sound goes through and the reduction output is 0, so a wire from it still has a value
                (double[] passLeft, double[] passRight, int passRate, bool passStereo) = InputOf(r, input);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                    [Output(r, passLeft, passStereo ? passRight : passLeft, passRate, passStereo, cancellationToken), ReductionOutput(r, new double[passLeft.Length], passRate)]);
            }

            if (blockType == "limiter" && r.Block.Sections.Count > 0 && Text("enabled") != "off")
            {
                return ValueTask.FromResult(LimiterWithSections(r, Text, input, cancellationToken));
            }

            if (blockType == "limiter" && r.Block.Sections.Count > 0)
            {
                (double[] passLeft, double[] passRight, int passRate, bool passStereo) = InputOf(r, input);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                    [Output(r, passLeft, passStereo ? passRight : passLeft, passRate, passStereo, cancellationToken), ReductionOutput(r, new double[passLeft.Length], passRate)]);
            }

            if (blockType == "gate" && r.Block.Sections.Count > 0 && Text("enabled") != "off")
            {
                return ValueTask.FromResult(GateWithSections(r, Text, input, cancellationToken));
            }

            if (blockType == "gate" && r.Block.Sections.Count > 0)
            {
                (double[] passLeft, double[] passRight, int passRate, bool passStereo) = InputOf(r, input);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                    [Output(r, passLeft, passStereo ? passRight : passLeft, passRate, passStereo, cancellationToken), ReductionOutput(r, new double[passLeft.Length], passRate)]);
            }

            if (blockType == "eq" && r.Block.Sections.Count > 0 && Text("enabled") != "off")
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([EqWithSections(r, Text, input, cancellationToken)]);
            }

            if (blockType == "chorus" && r.Block.Sections.Count > 0 && Text("enabled") != "off")
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([ChorusWithSections(r, Text, input, cancellationToken)]);
            }

            if (blockType is "compressor" or "chorus" or "limiter" or "gate" && r.Block.Sections.Count == 0 && Text("enabled") != "off") OldRange(r, Text);
            if (blockType == "distortion" && r.Block.Sections.Count > 0 && Text("enabled") != "off" && DistortionWithSections(r, input, cancellationToken) is { } saturated)
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([saturated]);
            }

            if (blockType == "bitcrusher" && r.Block.Sections.Count > 0 && Text("enabled") != "off" && BitcrusherWithSections(r, input, cancellationToken) is { } lofi)
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([lofi]);
            }

            if (blockType == "reverb" && r.Block.Sections.Count > 0 && Text("enabled") != "off")
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([ReverbWithSections(r, Text, input, cancellationToken)]);
            }

            if (blockType == "width" && r.Block.Sections.Count > 0 && input is not null && stereo && Text("enabled") != "off")
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([WidthWithSections(r, input, cancellationToken)]);
            }

            if (input is not null && FloatTake.Makes(blockType, false, r.FloatMode) && (FloatTake.Is(input) || r.FloatRuleVersion >= AmpleVersions.FloatByTypeFrom) && Text("enabled") != "off"
                && ((blockType == "stretch" && Automation.Is(Text("speed")))
                    || (blockType == "pitch" && (Text("method") == "repsycho" || Automation.Is(Text("semitones"))))))
            {
                // ample 3: the special paths of stretch and pitch on a float take (speed curve, repsycho, pitch curve), nothing rounded or clipped
                byte[] made;
                if (blockType == "stretch")
                {
                    (double[] sl, double[] sr, bool floatStereo, int floatRate) = FloatTake.DecodeScaled(input);
                    int[] floatSpeeds = Automation.CurveCenti(Text("speed"), r.SamplesPerBar, floatRate, r.FirstBar, sl.Length, 25, 400);
                    double[] doneLeft = TimeStretchD.Speed(sl, floatSpeeds, floatRate);
                    made = FloatTake.EncodeScaled(doneLeft, floatStereo ? TimeStretchD.Speed(sr, floatSpeeds, floatRate) : null, floatRate);
                }
                else if (Text("method") == "repsycho")
                {
                    if (MdaRePsycho.ValueNames.Any(n => Automation.Is(Text(n))))
                    {
                        throw new AmpleException("AMP5351", $"{r.Block.Name}: method repsycho takes fixed values (as the original's knobs): write a number, not a curve");
                    }

                    if (Decibels.Hundredths(Text("semitones"), 0) > 0)
                    {
                        throw new AmpleException("AMP5351", $"{r.Block.Name}: method repsycho only lowers a sound: semitones -24 to 0");
                    }

                    (float[] fl, float[] fr, bool floatStereo, int floatRate) = FloatTake.Decode(input);
                    float[][] psycho = MdaRePsycho.RenderFloat(floatStereo ? [fl, fr] : [fl], MdaRePsycho.Of(Text));
                    made = FloatTake.Encode(psycho[0], floatStereo ? psycho[1] : null, floatRate);
                }
                else
                {
                    (double[] sl, double[] sr, bool floatStereo, int floatRate) = FloatTake.DecodeScaled(input);
                    int bendRange = Math.Clamp(Decibels.Hundredths(Text("range"), 0), 0, 4800);
                    int[] bendCents = Automation.CurveAt(
                        Automation.ParseSamples(Text("semitones"), r.SamplesPerBar, floatRate, 100), r.FirstBar, r.SamplesPerBar, sl.Length,
                        value => bendRange > 0 ? (int)((long)Math.Clamp(value, -10000, 10000) * bendRange / 10000) : Math.Clamp(value, -4800, 4800));
                    double[][] floatBent = Autotune.SpectralD(
                        floatStereo ? [sl, sr] : [sl], floatRate, position => bendCents[(int)Math.Clamp(position, 0, bendCents.Length - 1)] / 100.0,
                        Text("method") == "voice", SampleMath.Of(r), cancellationToken);
                    made = FloatTake.EncodeScaled(floatBent[0], floatStereo ? floatBent[1] : null, floatRate);
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", made)]);
            }

            if (blockType == "stretch" && Automation.Is(Text("speed")) && Text("enabled") != "off")
            {
                int length = input is null ? r.BarCount * r.SamplesPerBar : ChannelAudio.Frames(input);
                int[] speeds = Automation.CurveCenti(Text("speed"), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, 25, 400);
                if (stereo)
                {
                    (StereoBuffer channels, int rate) = ChannelAudio.Decode(input!);
                    int[] left = TimeStretch.Speed([.. channels.Left.Select(s => (int)s)], speeds, rate);
                    int[] right = TimeStretch.Speed([.. channels.Right.Select(s => (int)s)], speeds, rate);
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer([.. left.Select(v => FixedAudio.Clip(v))], [.. right.Select(v => FixedAudio.Clip(v))]), rate))]);
                }

                short[] rampSamples = input is null ? new short[length] : Wav.Decode(input).Samples;
                int[] swept = TimeStretch.Speed([.. rampSamples.Select(s => (int)s)], speeds, r.SampleRate);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Wav.Encode([.. swept.Select(v => FixedAudio.Clip(v))], r.SampleRate, cancellationToken))]);
            }

            if (blockType == "pitch" && Text("method") == "repsycho" && Text("enabled") != "off" && input is not null)
            {
                // the mda RePsycho! (MdaRePsycho): fixed values, each hit recorded and played back lower
                if (MdaRePsycho.ValueNames.Any(n => Automation.Is(Text(n))))
                {
                    throw new AmpleException("AMP5351", $"{r.Block.Name}: method repsycho takes fixed values (as the original's knobs): write a number, not a curve");
                }

                if (Decibels.Hundredths(Text("semitones"), 0) > 0)
                {
                    throw new AmpleException("AMP5351", $"{r.Block.Name}: method repsycho only lowers a sound: semitones -24 to 0");
                }

                (StereoBuffer psycho, int psychoRate) = ChannelAudio.Decode(input);
                short[][] played = MdaRePsycho.Render(stereo ? [psycho.Left, psycho.Right] : [psycho.Left], MdaRePsycho.Of(Text));
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([stereo
                    ? new RenderOutput("out", StereoWav.Encode(new StereoBuffer(played[0], played[1]), psychoRate))
                    : new RenderOutput("out", Wav.Encode(played[0], psychoRate, cancellationToken))]);
            }

            if (blockType == "pitch" && Automation.Is(Text("semitones")) && Text("enabled") != "off")
            {
                // a pitch curve, semitones auto(1:0, 4:12): the move changes from sample to sample (a riser, a tape stop, a bend) and the length stays. With range the values are
                // percent of that many semitones (auto(1:0, 4:100) with range 12 is an octave), like the pitch knob and range of a sampler. The spectral method moves it; the voice
                // method keeps the colour of a voice (the formants), the others move the colour along like a tape.
                (StereoBuffer bendChannels, int bendRate) = input is not null ? ChannelAudio.Decode(input) : (new StereoBuffer(new short[r.BarCount * r.SamplesPerBar], new short[r.BarCount * r.SamplesPerBar]), r.SampleRate);
                int range = Math.Clamp(Decibels.Hundredths(Text("range"), 0), 0, 4800);   // hundredths of a semitone
                int[] cents = Automation.CurveAt(
                    Automation.ParseSamples(Text("semitones"), r.SamplesPerBar, bendRate, 100), r.FirstBar, r.SamplesPerBar, bendChannels.Left.Length,
                    value => range > 0 ? (int)((long)Math.Clamp(value, -10000, 10000) * range / 10000) : Math.Clamp(value, -4800, 4800));
                short[][] source = stereo ? [bendChannels.Left, bendChannels.Right] : [bendChannels.Left];
                double[][] bent = Autotune.Spectral(source, bendRate, position => cents[(int)Math.Clamp(position, 0, cents.Length - 1)] / 100.0, Text("method") == "voice", SampleMath.Of(r),
                    cancellationToken);
                short[][] clipped = [.. bent.Select(channel => channel.Select(v => (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue)).ToArray())];
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", stereo ? StereoWav.Encode(new StereoBuffer(clipped[0], clipped[1]), bendRate) : Wav.Encode(clipped[0], bendRate, cancellationToken))]);
            }

            // read before the float path below, which reads its numbers through Number
            bool mixAutomated = blockType is "delay" or "reverb" or "chorus" or "flanger" or "phaser" or "bitcrusher" or "distortion" && Automation.Is(Text("mix"));
            bool thresholdAutomated = blockType == "compressor" && Automation.Is(Text("threshold"));
            if (blockType == "bitcrusher" && input is not null && TakePrecision.MakesFrom("bitcrusher", false, r.FloatMode, FloatTake.Is(input), r.FloatRuleVersion))
            {
                if (Text("enabled") == "off") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input)]);
                (double[] sl, double[] sr, bool floatStereo, int floatRate) = FloatTake.DecodeScaled(input);
                double[]? bitsCurve = CurveReader.PerSample(Text("bits"), r.SamplesPerBar, floatRate, r.FirstBar, sl.Length, 2, 16);
                double[]? holdCurve = CurveReader.PerSample(Text("downsample"), r.SamplesPerBar, floatRate, r.FirstBar, sl.Length, 1, 64);
                bool automatedMix = Automation.Is(Text("mix"));
                int[]? mixCurve = automatedMix ? MixCurve(r, Text("mix"), sl.Length) : null;
                Func<string, int, int> crushNumber = automatedMix ? (name, fallback) => name == "mix" ? 10000 : Number(name, fallback) : Number;
                double[] CrushedRun(double[] x)
                {
                    double[] wet = CrushD(crushNumber, x, bitsCurve, holdCurve);
                    return mixCurve is null ? wet : [.. x.Select((v, k) => (v * (10000 - mixCurve[k]) / 10000.0) + (wet[k] * mixCurve[k] / 10000.0))];
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                    [new RenderOutput("out", FloatTake.EncodeScaled(CrushedRun(sl), floatStereo ? CrushedRun(sr) : null, floatRate))]);
            }

            if (blockType == "eq" && input is not null && TakePrecision.MakesFrom("eq", false, r.FloatMode, FloatTake.Is(input), r.FloatRuleVersion))
            {
                if (Text("enabled") == "off") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input)]);
                (double[] sl, double[] sr, bool floatStereo, int floatRate) = FloatTake.DecodeScaled(input);
                Func<double[], double[]> run;
                if (EqCurves.Any(name => Automation.Is(Text(name)) && !Fades.Is(Text(name))))
                {
                    double[]? Curve(string name, double min, double max) => CurveReader.PerSample(Text(name), r.SamplesPerBar, floatRate, r.FirstBar, sl.Length, min, max);
                    EqSettings floatSettings = new(
                        Curve("low", -12, 12), Curve("mid", -12, 12), Curve("high", -12, 12), Curve("low_hz", 40, 2000), Curve("high_hz", 1000, 12000),
                        Decibels.Hundredths(Text("low"), 0), Decibels.Hundredths(Text("mid"), 0), Decibels.Hundredths(Text("high"), 0),
                        Decibels.Hundredths(Text("low_hz"), 25000), Decibels.Hundredths(Text("high_hz"), 300000), Rounding.Bits(r.Block));
                    run = x => EqCurvedD(x, floatRate, floatSettings);
                }
                else
                {
                    run = x => EqD(Number, x, floatRate);
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                    [new RenderOutput("out", FloatTake.EncodeScaled(run(sl), floatStereo ? run(sr) : null, floatRate))]);
            }

            if (blockType == "eq" && Text("enabled") != "off" && EqCurves.Any(name => Automation.Is(Text(name)) && !Fades.Is(Text(name))))
            {
                // curves step 5: a band gain or a corner written as a curve (auto, lfo, env) follows it through the song (EqCurved)
                int silentLength = r.BarCount * r.SamplesPerBar;
                (StereoBuffer eqChannels, int eqRate) = input is not null
                    ? ChannelAudio.Decode(input)
                    : (new StereoBuffer(new short[silentLength], new short[silentLength]), r.SampleRate);
                int eqLength = eqChannels.Left.Length;
                double[]? Curve(string name, double min, double max) => CurveReader.PerSample(Text(name), r.SamplesPerBar, eqRate, r.FirstBar, eqLength, min, max);
                EqSettings settings = new(
                    Curve("low", -12, 12), Curve("mid", -12, 12), Curve("high", -12, 12), Curve("low_hz", 40, 2000), Curve("high_hz", 1000, 12000),
                    Decibels.Hundredths(Text("low"), 0), Decibels.Hundredths(Text("mid"), 0), Decibels.Hundredths(Text("high"), 0),
                    Decibels.Hundredths(Text("low_hz"), 25000), Decibels.Hundredths(Text("high_hz"), 300000), Rounding.Bits(r.Block));
                short[] EqRun(short[] channel) => [.. EqCurved([.. channel.Select(s => (int)s)], eqRate, settings).Select(v => FixedAudio.Clip(v))];
                short[] eqLeft = EqRun(eqChannels.Left);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([stereo
                    ? new RenderOutput("out", StereoWav.Encode(new StereoBuffer(eqLeft, EqRun(eqChannels.Right)), eqRate))
                    : new RenderOutput("out", Wav.Encode(eqLeft, eqRate, cancellationToken))]);
            }

            // an automated mix, mix auto(bar:percent, ...): the effect runs fully wet and the dry and wet sound are blended per sample afterwards
            // the pitch is given in semitones with a decimal point (1.5 is a semitone and a half) and used in hundredths
            // a delay locked to the tempo (sync 1/8): the time is a whole number of samples of the bar, so the echoes sit on the grid at any tempo (time is then not read)
            // a note value is a part of a whole note (four beats), whatever the meter: 1/8 is an eighth note in 3/4 too (delay 2, filter 5; it used to be a part of the bar)
            // a distortion with a curve on drive or level runs per sample; every other block runs its plain process
            int[] Run(Func<string, int, int> n, int[] x, int rt)
            {
                if (blockType == "bitcrusher")
                {
                    // curves on bits (2..16) and downsample (1..64): a whole number per sample, rounded half away from zero
                    double[]? bitsCurve = CurveReader.PerSample(Text("bits"), r.SamplesPerBar, rt, r.FirstBar, x.Length, 2, 16);
                    double[]? holdCurve = CurveReader.PerSample(Text("downsample"), r.SamplesPerBar, rt, r.FirstBar, x.Length, 1, 64);
                    return bitsCurve is null && holdCurve is null ? process(n, x, rt) : CrushCurved(n, x, bitsCurve, holdCurve);
                }

                if (blockType != "distortion")
                {
                    return process(n, x, rt);
                }

                double[]? driveCurve = CurveReader.PerSample(Text("drive"), r.SamplesPerBar, rt, r.FirstBar, x.Length, 0, 36);
                double[]? levelCurve = CurveReader.PerSample(Text("level"), r.SamplesPerBar, rt, r.FirstBar, x.Length, -24, 12);
                double[]? toneCurve = CurveReader.PerSample(Text("tone"), r.SamplesPerBar, rt, r.FirstBar, x.Length, 500, 16000);   // curves step 8
                return driveCurve is null && levelCurve is null && toneCurve is null ? process(n, x, rt) : Distortion(n, x, rt, driveCurve, levelCurve, toneCurve);
            }

            double PerBar(double perWholeNote) => perWholeNote * r.BeatsPerBar / 4.0;
            int SyncSamples() => DelayCycles(DelaySync(Text("sync")).Note) is not (> 0 and double cycles) ? 0
                : r.Span is null ? Math.Max(1, (int)Math.Round(r.SamplesPerBar / PerBar(cycles)))
                : Math.Max(1, (int)Math.Round(r.Span.Clock.FramesPerQuarterAt(0) * 4 / cycles));   // the start; the echo follows the tempo (RoomCurves.Synced)
            int Semitones() => double.TryParse(Text("semitones"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double semitones)
                ? (int)Math.Round(semitones * 100)
                : 0;
            int Method() => Text("method") switch { "granular" => TimeStretch.MethodGranular, "voice" => TimeStretch.MethodVoice, _ => TimeStretch.MethodWsola };
            int Number(string name, int fallback) => name == "legacy" ? (Envelopes.Of(r.Block) == "legacy" ? 1 : 0)
                : name == "fine" ? Rounding.Bits(r.Block)
                : name == "time_samples" && blockType == "delay" ? SyncSamples()
                : name == "semitones" && blockType == "pitch" ? Semitones()
                : name == "method" && blockType == "pitch" ? Method()
                : name == "threshold" && thresholdAutomated ? -1800
                : name == "mix" && mixAutomated ? 10000
                : blockType == "compressor" && name == "reduction" ? (Text(name) == "db" ? 1 : 0)
                : blockType == "compressor" && name == "mode" ? (Text(name) == "nectar" ? 1 : 0)
                // mode nectar keeps a knee the block writes; -1 is "not written" (the 5.5 dB knee of CompressorNectar);
                // a written knee is in hundredths of a dB, as the law reads it
                : blockType == "compressor" && name == "knee"
                    ? (Text("mode") == "nectar" && !r.Block.Parameters.Any(q => q.Name == "knee") ? -1
                        : Automation.Is(Text(name)) ? 0   // a knee curve is read per sample (ModCurves.KneeDb)
                        : Decibels.Hundredths(Text(name), fallback))
                : blockType == "distortion" && name == "oversample" ? (DistortionVersions.IsLegacyOversample(r.Block, r.AmpleVersion) ? 0 : 4)   // the block's word, else its version
                : Text(name) is "hard" or "highpass" ? 1
                : Text(name) is "soft" or "lowpass" ? 0
                : Decibels.Is(blockType, name) || Fine.Is(blockType, name) ? Decibels.Hundredths(Text(name), fallback)
                : Read(Text(name), fallback);
            double lfoCycles = PerBar(FilterLfoCycles(Text("lfo_rate")));
            double lfoDepth = Math.Clamp(Decibels.Hundredths(Text("lfo_depth"), 0), 0, 800) / 100.0;
            // curves step 5: the depth of the wobble follows a curve (octaves 0..8)
            int filterLength = blockType == "filter" && input is not null ? (ChannelAudio.Frames(input)) : 0;
            double[]? lfoDepths = blockType == "filter" && filterLength > 0 ? CurveReader.PerSample(Text("lfo_depth"), r.SamplesPerBar, r.SampleRate, r.FirstBar, filterLength, 0, 8) : null;
            bool lfoOn = blockType == "filter" && lfoCycles > 0 && (lfoDepth > 0 || lfoDepths is not null);
            bool resonanceAutomated = blockType == "filter" && Automation.Is(Text("resonance"));
            double resonance = blockType == "filter" && !resonanceAutomated ? Math.Clamp(double.TryParse(Text("resonance").Replace("%", string.Empty, StringComparison.Ordinal).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double resonanceValue) ? resonanceValue : 0, 0, 100) : 0;
            bool filterMoves = Automation.Is(Text("cutoff")) || lfoOn || resonance > 0 || resonanceAutomated || Text("type") is "bandpass" or "notch"
                || ResonantFilter.PassesOf(Text("slope")) > 1 || FilterVersions.IsTwo(r.Block);
            if (blockType == "filter" && input is not null && FloatTake.Is(input) && Text("enabled") == "off")
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input)]);
            }

            if (blockType == "filter" && input is not null && filterMoves && Text("enabled") != "off")
            {
                float[]? floatLeft = null, floatRight = null;
                // an automated cutoff, auto(bar:Hz, ...), and/or a tempo-synced low-frequency oscillator on the cutoff (the wobble): the two one-pole stages follow a cutoff per sample
                bool high = Text("type") == "highpass";
                int filterShape = ResonantFilter.ShapeOf(Text("type"));
                int passes = ResonantFilter.PassesOf(Text("slope"));
                // ample 3, filter 2.0: the float take is read as it is; the short buffers below only give the length
                if (TakePrecision.MakesFrom("filter", false, r.FloatMode, FloatTake.Is(input), r.FloatRuleVersion) || (FloatTake.Is(input) && FilterVersions.IsTwo(r.Block)))
                {
                    (floatLeft, float[] fr, bool isStereo, _) = FloatTake.Decode(input);
                    floatRight = isStereo ? fr : floatLeft;
                }

                (StereoBuffer both, int filterRate) = floatLeft is not null
                    ? (new StereoBuffer(new short[floatLeft.Length], new short[floatLeft.Length]), new FloatTake.FloatView(input).SampleRate)
                    : ChannelAudio.Decode(input);
                int[] cutoffs = Automation.Is(Text("cutoff"))   // hundredths of a hertz
                    ? Automation.CurveCenti(Text("cutoff"), r.SamplesPerBar, r.SampleRate, r.FirstBar, both.Left.Length, 20, 20000)
                    : [.. Enumerable.Repeat(Math.Clamp(Decibels.Hundredths(Text("cutoff"), 100000), 2000, 2000000), both.Left.Length)];
                if (lfoOn)
                {
                    // the cutoff is the lowest point of the swing; the oscillator lifts it by up to lfo_depth octaves; the phase follows the song bar, so every slice is the same
                    long barOffset = (long)(r.FirstBar - 1) * r.SamplesPerBar;
                    string shape = Text("lfo_shape");
                    for (int i = 0; i < cutoffs.Length; i++)
                    {
                        double cycle = (r.Span is { } span ? span.Clock.QuartersAt(i) / r.BeatsPerBar * lfoCycles
                            : (barOffset + i) / (double)r.SamplesPerBar * lfoCycles) % 1.0;
                        double wave = shape switch
                        {
                            "triangle" => cycle < 0.5 ? cycle * 2 : 2 - (cycle * 2),
                            "saw" => cycle,
                            "square" => cycle < 0.5 ? 0 : 1,
                            _ => 0.5 - (0.5 * EngineMath.Cos(2 * Math.PI * cycle)),
                        };
                        cutoffs[i] = Swung(cutoffs[i], EngineMath.Pow(2, CurveReader.At(lfoDepths, i, lfoDepth) * wave));
                    }
                }

                if (FilterVersions.IsTwo(r.Block))
                {
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                        [FilterTwo(r, both, filterRate, cutoffs, resonance, resonanceAutomated, stereo, cancellationToken, floatLeft, floatRight)]);
                }

                // resonance 0 keeps the two one-pole stages (byte-identical to older builds); above 0 a two-pole filter with a peak at the cutoff
                int[]? resonances = resonanceAutomated   // hundredths of a percent
                    ? Automation.CurveCenti(Text("resonance"), r.SamplesPerBar, r.SampleRate, r.FirstBar, both.Left.Length, 0, 100)
                    : null;
                bool twoPole = resonance > 0 || resonanceAutomated || filterShape >= ResonantFilter.BandPass || passes > 1;
                if (floatLeft is not null)
                {
                    // ample 3: the same filters in double at the 16-bit scale, no rounding, no clip, a float take out
                    double[] SweepD(float[] channel)
                    {
                        double[] xs = [.. channel.Select(v => v * 32768.0)];
                        return twoPole
                            ? ResonantFilter.ProcessD(xs, cutoffs, filterRate, filterShape, resonance, resonances, passes, 100)
                            : FilterSweepD(xs, cutoffs, filterRate, high);
                    }

                    double[] doneLeft = SweepD(floatLeft);
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(
                        [new RenderOutput("out", FloatTake.EncodeScaled(doneLeft, stereo ? SweepD(floatRight!) : null, filterRate))]);
                }

                int[] Sweep(int[] channel) => twoPole
                    ? ResonantFilter.Process(channel, cutoffs, filterRate, filterShape, resonance, resonances, passes, 100)
                    : FilterSweep(channel, cutoffs, filterRate, high, Rounding.Bits(r.Block));
                short[] sweptLeft = [.. Sweep([.. both.Left.Select(v => (int)v)]).Select(v => FixedAudio.Clip(v))];
                if (!stereo)
                {
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Wav.Encode(sweptLeft, filterRate, cancellationToken))]);
                }

                short[] sweptRight = [.. Sweep([.. both.Right.Select(v => (int)v)]).Select(v => FixedAudio.Clip(v))];
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer(sweptLeft, sweptRight), filterRate))]);
            }

            bool hasKey = r.Inputs.TryGetValue("key", out byte[]? keyAudio)
                && !(KeyInput.Word.Types.Contains(blockType) && KeyInput.Word.IsLegacy(r.Block));   // ample 3: a gate and a limiter did not listen to it
            if (input is not null && FloatTake.Makes(blockType, false, r.FloatMode) && FloatProcessors.TryGetValue(blockType, out var floatProcess))
            {
                if (Text("enabled") == "off") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input)]);
                // the curves of a delay or a reverb (time, feedback, size, decay) from ample 4, or with curves follow; ample 3 and curves ample-legacy-v0.3.0 play
                // the block's default value here, as v0.3.0 did (RoomCurves); the 16-bit path below follows them in every version
                FloatTake.FloatView floatInput = new(input);
                using IDisposable floatRoom = UseRoomCurves(blockType, Text, r, floatInput.SampleRate, floatInput.Frames,
                    Ample.Language.RoomCurves.Follows(r.Block, r.AmpleVersion));

                // a reverb and a delay without curves and without a mix curve go straight from the take into the take (plan D step 10, MEM-3); LaneD gives none
                // when a room curve is current, and then ReverbD and DelayD read it below. A mono sound gets a stereo room, and a mono echo
                if (!hasKey && !mixAutomated && LaneD(blockType, Number, floatInput.SampleRate, floatInput.Frames, right: false) is { } first
                    && LaneD(blockType, Number, floatInput.SampleRate, floatInput.Frames, right: true) is { } second)
                {
                    bool sides = floatInput.Stereo || blockType == "reverb";
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", ThroughD(floatInput, first, sides ? second : null))]);
                }

                if (blockType == "limiter" && !hasKey)
                {
                    using IDisposable limiterCurves = UseModCurves(blockType, Text, r, floatInput.SampleRate, floatInput.Frames);
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", LimitTakeD(Number, floatInput))]);
                }

                // read straight into the scale the processors work in: no float arrays in between (plan D step 10)
                (double[] sl, double[] sr, bool floatStereo, int floatRate) = FloatTake.DecodeScaled(input);
                int floatLength = sl.Length;
                double[]? floatKey = null;
                if (hasKey)
                {
                    // the louder channel of the key (high-passed above the key filter when one is set) drives the detector
                    (double[] keyLeft, double[] keyScaledRight, bool keyStereo, int keyRate) = FloatTake.DecodeScaled(keyAudio!);
                    double[] keyRight = keyStereo ? keyScaledRight : (double[])keyLeft.Clone();
                    int keyFilter = Decibels.Hundredths(Text("keyFilter"), 0);
                    if (keyFilter > 0)
                    {
                        double[] lowLeft = OnePoleD(keyLeft, CutoffCoefficientCenti(keyFilter, keyRate)), lowRight = OnePoleD(keyRight, CutoffCoefficientCenti(keyFilter, keyRate));
                        keyLeft = [.. keyLeft.Select((v, i) => v - lowLeft[i])];
                        keyRight = [.. keyRight.Select((v, i) => v - lowRight[i])];
                    }

                    floatKey = new double[floatLength];
                    for (int i = 0; i < floatLength && i < keyLeft.Length; i++) floatKey[i] = Math.Max(Math.Abs(keyLeft[i]), Math.Abs(keyRight[i]));
                }

                double[]? floatThresholds = thresholdAutomated
                    ? [.. Automation.CurveAt(Automation.ParseSamples(Text("threshold"), r.SamplesPerBar, r.SampleRate, 100), r.FirstBar, r.SamplesPerBar, floatLength,
                        v => (int)((long)FixedAudio.GainFromCentiDb(Math.Clamp(v, -6000, 0)) * 32767 >> 15)).Select(v => (double)v)]
                    : null;
                using IDisposable floatCurves = UseModCurves(blockType, Text, r, floatRate, floatLength);
                if (blockType is "chorus" or "reverb" && !floatStereo)
                {
                    // a mono sound is widened: the right channel is the same sound a quarter of a period later (as the 16-bit path);
                    // the chorus gets its own copy, so a processor that writes its input in place cannot change the other side; the reverb
                    // only reads its input (ReverbD, ReverbCurvedD), so both sides read the one array (plan D step 10)
                    sr = blockType == "reverb" ? sl : (double[])sl.Clone();
                    floatStereo = true;
                }

                double[][] floatSource = floatStereo ? [sl, sr] : [sl];
                double[][] floatDone;
                if (blockType == "distortion")
                {
                    int dLength = floatLength;
                    double[]? dDrive = CurveReader.PerSample(Text("drive"), r.SamplesPerBar, floatRate, r.FirstBar, dLength, 0, 36);
                    double[]? dLevel = CurveReader.PerSample(Text("level"), r.SamplesPerBar, floatRate, r.FirstBar, dLength, -24, 12);
                    double[]? dTone = CurveReader.PerSample(Text("tone"), r.SamplesPerBar, floatRate, r.FirstBar, dLength, 500, 16000);
                    floatDone = [.. floatSource.Select(c => DistortionD(Number, c, floatRate, dDrive, dLevel, dTone))];
                }
                else
                {
                    floatDone = floatProcess(Number, floatRate, floatKey, floatThresholds, floatSource);
                }

                // a distortion follows its mix curve from ample 4, or with curves follow; ample 3 and curves ample-legacy-v0.3.0 play it at 100 % here, as
                // v0.3.0 did (RoomCurves). A bitcrusher blends its own curve above
                if (mixAutomated && blockType != "bitcrusher" && (blockType != "distortion" || Ample.Language.RoomCurves.Follows(r.Block, r.AmpleVersion)))
                {
                    // the processors ran with a mix of 100 %; the mix curve blends the dry sound back in, in double
                    int[] floatMix = MixCurve(r, Text("mix"), floatLength);
                    floatDone = BlendInPlace(floatSource, floatDone, floatMix);
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", FloatTake.EncodeScaled(floatDone[0], floatStereo ? floatDone[1] : null, floatRate))]);
            }

            if (keyedProcess is not null && input is not null && (hasKey || thresholdAutomated) && Text("enabled") != "off")
            {
                // sidechain: the level of the key input (the louder channel) drives the detector, the gain goes to the input;
                // an automated threshold, threshold auto(bar:dB, ...), is a threshold per sample
                int frames = ChannelAudio.Frames(input);
                int[]? key = null;
                if (hasKey)
                {
                    (StereoBuffer keyChannels, int keyRate) = ChannelAudio.Decode(keyAudio!);
                    int[] keyLeft = [.. keyChannels.Left.Select(v => (int)v)], keyRight = [.. keyChannels.Right.Select(v => (int)v)];
                    int keyFilter = Decibels.Hundredths(Text("keyFilter"), 0);   // hundredths of a hertz
                    if (keyFilter > 0)
                    {
                        // only the part of the key above the frequency drives the detector (a high-pass, so a bass in the key does not trigger it)
                        int[] lowLeft = LowPassAtCenti(keyLeft, keyFilter, keyRate), lowRight = LowPassAtCenti(keyRight, keyFilter, keyRate);
                        keyLeft = [.. keyLeft.Select((v, i) => v - lowLeft[i])];
                        keyRight = [.. keyRight.Select((v, i) => v - lowRight[i])];
                    }

                    key = new int[frames];
                    for (int i = 0; i < frames && i < keyLeft.Length; i++)
                    {
                        key[i] = Math.Max(Math.Abs(keyLeft[i]), Math.Abs(keyRight[i]));
                    }
                }

                int[]? thresholds = thresholdAutomated
                    ? Automation.CurveAt(Automation.ParseSamples(Text("threshold"), r.SamplesPerBar, r.SampleRate, 100), r.FirstBar, r.SamplesPerBar, frames,
                        v => (int)((long)FixedAudio.GainFromCentiDb(Math.Clamp(v, -6000, 0)) * 32767 >> 15))
                    : null;

                using IDisposable keyedCurves = UseModCurves(blockType, Text, r, r.SampleRate, frames);
                if (stereo)
                {
                    (StereoBuffer both, int stereoRate) = ChannelAudio.Decode(input);
                    int[][] keyedStereo = keyedProcess(Number, stereoRate, key, thresholds, [[.. both.Left.Select(v => (int)v)], [.. both.Right.Select(v => (int)v)]]);
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer([.. keyedStereo[0].Select(v => FixedAudio.Clip(v))], [.. keyedStereo[1].Select(v => FixedAudio.Clip(v))]), stereoRate))]);
                }

                int[][] keyedMono = keyedProcess(Number, r.SampleRate, key, thresholds, [[.. Wav.Decode(input).Samples.Select(v => (int)v)]]);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Wav.Encode([.. keyedMono[0].Select(v => FixedAudio.Clip(v))], r.SampleRate, cancellationToken))]);
            }

            if (blockType == "deesser" && input is not null && TakePrecision.MakesFrom("deesser", false, r.FloatMode, FloatTake.Is(input), r.FloatRuleVersion))
            {
                if (Text("enabled") == "off") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input)]);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([FloatDeEsser(r, input, Number, Text)]);
            }

            if (blockType == "deesser" && input is not null && Text("enabled") != "off" && Text("model") == "mda")
            {
                // the mda De-ess (MdaDeEss): fixed values, a mono result in each channel of the input
                if (DeEssCurveNames.Append("drive").Any(n => Automation.Is(Text(n))))
                {
                    throw new AmpleException("AMP5351", $"{r.Block.Name}: model mda takes fixed values (as the original's knobs): write a number, not a curve");
                }

                (StereoBuffer de, int deRate) = ChannelAudio.Decode(input);
                short[][] heard = MdaDeEss.Render(
                    stereo ? [de.Left, de.Right] : [de.Left],
                    Decibels.Hundredths(Text("threshold"), -3000) / 100.0,
                    Decibels.Hundredths(Text("frequency"), 600000) / 100.0,
                    Decibels.Hundredths(Text("drive"), 0) / 100.0);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([stereo
                    ? new RenderOutput("out", StereoWav.Encode(new StereoBuffer(heard[0], heard[1]), deRate))
                    : new RenderOutput("out", Wav.Encode(heard[0], deRate, cancellationToken))]);
            }

            // a reverb and a chorus give a mono source a stereo result: the right channel of the reverb is a little longer and the chorus voices are a quarter period apart
            // (reverb 6, chorus 3; a mono source used to stay mono, so the room had no width)
            if (blockType == "deesser" && input is not null && Text("enabled") != "off"
                && DeEssCurveNames.Any(n => Automation.Is(Text(n)) && !Fades.Is(Text(n))))
            {
                // curves step 5: the frequency of the de-esser follows a curve (DeEssCurved)
                (StereoBuffer de, int deRate) = ChannelAudio.Decode(input);
                double[]? hzCurve = CurveReader.PerSample(Text("frequency"), r.SamplesPerBar, deRate, r.FirstBar, de.Left.Length, 2000, 12000);
                double[]? thresholdCurve = CurveReader.PerSample(Text("threshold"), r.SamplesPerBar, deRate, r.FirstBar, de.Left.Length, -60, 0);
                double[]? ratioCurve = CurveReader.PerSample(Text("ratio"), r.SamplesPerBar, deRate, r.FirstBar, de.Left.Length, 1, 20);
                int[][] source = stereo ? [[.. de.Left.Select(v => (int)v)], [.. de.Right.Select(v => (int)v)]] : [[.. de.Left.Select(v => (int)v)]];
                int[][] done = DeEssCurved(Number, deRate, hzCurve, source, thresholdCurve, ratioCurve);
                short[] doneLeft = [.. done[0].Select(v => FixedAudio.Clip(v))];
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([stereo
                    ? new RenderOutput("out", StereoWav.Encode(new StereoBuffer(doneLeft, [.. done[1].Select(v => FixedAudio.Clip(v))]), deRate))
                    : new RenderOutput("out", Wav.Encode(doneLeft, deRate, cancellationToken))]);
            }

            if (blockType == "width" && input is not null && TakePrecision.MakesFrom("width", false, r.FloatMode, FloatTake.Is(input), r.FloatRuleVersion))
            {
                // ample 3: the same mid/side matrix in double at the 16-bit scale (x * 32768), no rounding and no clip; a curve sets the width per sample.
                // A mono take has no sides: the width leaves it as it is (as the 16-bit path does, sample for sample).
                if (Text("enabled") == "off" || !new FloatTake.FloatView(input).Stereo) return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input)]);
                (double[] left, double[] right, _, int floatRate) = FloatTake.DecodeScaled(input);
                (double[] wideLeft, double[] wideRight) = WidthD(Number, left, right);
                if (Widths(Text("width"), r, floatRate, left.Length) is { } widths)
                {
                    for (int i = 0; i < left.Length; i++)
                    {
                        double mid = (left[i] + right[i]) / 2, side = (left[i] - right[i]) * widths[i] / 200.0;
                        wideLeft[i] = mid + side;
                        wideRight[i] = mid - side;
                    }
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", FloatTake.EncodeScaled(wideLeft, wideRight, floatRate))]);
            }

            bool widensMono = input is not null && stereoProcess is not null && blockType is "reverb" or "chorus";
            if (stereo || (widensMono && Text("enabled") != "off"))
            {
                // bypass: the very same bytes go through
                if (Text("enabled") == "off")
                {
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input!)]);
                }

                Pcm16 pcm = Wav.Read(input!, mono: false);
                int rate = Wav.SampleRate(input!);
                using IDisposable modCurves = UseModCurves(blockType, Text, r, rate, pcm.Frames);
                using IDisposable roomCurves = UseRoomCurves(blockType, Text, r, rate, pcm.Frames);

                // a delay and a reverb without curves go from the bytes into the bytes, frame by frame (MEM-3)
                if (!mixAutomated && Lane(blockType, Number, rate, pcm.Frames, right: false) is { } leftLane
                    && Lane(blockType, Number, rate, pcm.Frames, right: true) is { } rightLane)
                {
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Through(pcm, rate, leftLane, rightLane))]);
                }

                if (blockType == "limiter") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", LimitTake(Number, pcm, rate, true))]);

                (StereoBuffer channels, _) = ChannelAudio.Decode(input!);
                int[] left = [.. channels.Left.Select(s => (int)s)];
                int[] right = [.. channels.Right.Select(s => (int)s)];
                (int[] wideLeft, int[] wideRight) = stereoProcess is not null ? stereoProcess(Number, rate, left, right) : (Run(Number, left, rate), Run(Number, right, rate));
                if (blockType == "width" && Widths(Text("width"), r, rate, left.Length) is { } widths)
                {
                    // a curve on the width (percent): mid and side per sample, 100 leaves the image, 0 folds to mono
                    for (int i = 0; i < left.Length; i++)
                    {
                        long mid = (left[i] + (long)right[i]) >> 1;
                        long side = (long)Math.Round((left[i] - (long)right[i]) * widths[i] / 200.0);
                        wideLeft[i] = (int)(mid + side);
                        wideRight[i] = (int)(mid - side);
                    }
                }

                if (mixAutomated)
                {
                    int[] curve = MixCurve(r, Text("mix"), left.Length);
                    wideLeft = Blend(left, wideLeft, curve);
                    wideRight = Blend(right, wideRight, curve);
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer([.. wideLeft.Select(v => FixedAudio.Clip(v))], [.. wideRight.Select(v => FixedAudio.Clip(v))]), rate))]);
            }

            short[] samples = input is not null ? Wav.Decode(input).Samples : new short[r.BarCount * r.SamplesPerBar];
            short[] result;
            if (Text("enabled") == "off")
            {
                result = samples;
            }
            else
            {
                using IDisposable modCurves = UseModCurves(blockType, Text, r, r.SampleRate, samples.Length);
                using IDisposable roomCurves = UseRoomCurves(blockType, Text, r, r.SampleRate, samples.Length);
                if (!mixAutomated && Lane(blockType, Number, r.SampleRate, samples.Length, right: false) is { } lane)
                {
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Through(new Pcm16(samples), r.SampleRate, lane, null))]);
                }

                if (blockType == "limiter")
                {
                    return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", LimitTake(Number, new Pcm16(samples), r.SampleRate, false))]);
                }

                int[] wide = Run(Number, [.. samples.Select(s => (int)s)], r.SampleRate);
                if (mixAutomated)
                {
                    wide = Blend([.. samples.Select(s => (int)s)], wide, MixCurve(r, Text("mix"), samples.Length));
                }

                result = [.. wide.Select(v => FixedAudio.Clip(v))];
            }

            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Wav.Encode(result, r.SampleRate, cancellationToken))]);
        }
    }

    /// <summary>
    /// The DJ scratch: in the marked steps the sound is read from a moving point, as if the record were pushed and pulled by hand.
    /// The record holds the sound at the start of the step; x moves it forward and back (a triangle), b only back, f only forward, c forward and back
    /// with the fader shut at the turn, r spins it back faster and faster while it fades, - is silence. Integer arithmetic with a linear read between samples.
    /// </summary>
    private sealed class Scratch : IBlockRenderer
    {
        public string BlockType => "scratch";

        public string Id => "builtin.scratch";

        public string Version => "2";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            byte[]? input = r.Inputs.GetValueOrDefault("in");
            bool stereo = input is not null && ChannelAudio.IsStereo(input);
            string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            if (FloatTake.Makes("scratch", false, r.FloatMode)) return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", RenderFloat(r, input, Text, cancellationToken))]);
            StereoBuffer channels = default!;
            int rate = r.SampleRate;
            short[] mono = [];
            if (stereo)
            {
                (channels, rate) = ChannelAudio.Decode(input!);
            }
            else
            {
                mono = input is not null ? Wav.Decode(input).Samples : new short[r.BarCount * r.SamplesPerBar];
            }

            if (Text("enabled") == "off")
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", stereo ? input! : Wav.Encode(mono, r.SampleRate, cancellationToken))]);
            }

            string[] groups = [.. Text("pattern").Split('|').Select(g => g.Replace(" ", string.Empty, StringComparison.Ordinal)).Where(g => g.Length > 0)];
            if (groups.Length == 0)
            {
                groups = ["x.x.b...x.x.r..."];
            }

            HashSet<int> bars = [.. Text("bars").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(b => Read(b, 0)).Where(b => b > 0)];
            int depth = Fine.Samples(Math.Clamp(Decibels.Hundredths(Text("depth"), 12000), 1000, 60000), rate);
            int mix = Math.Clamp(Decibels.Hundredths(Text("mix"), 10000), 0, 10000);
            // curves on mix (percent, per sample) and depth (ms, read at the start of each step)
            int total = stereo ? channels.Left.Length : mono.Length;
            double[]? mixCurve = CurveReader.PerSample(Text("mix"), r.SamplesPerBar, rate, r.FirstBar, total, 0, 100);
            double[]? depthCurve = CurveReader.PerSample(Text("depth"), r.SamplesPerBar, rate, r.FirstBar, total, 10, 600);
            if (stereo)
            {
                short[] left = Apply(channels.Left, r, groups, bars, depth, mix, mixCurve, depthCurve);
                short[] right = Apply(channels.Right, r, groups, bars, depth, mix, mixCurve, depthCurve);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer(left, right), rate))]);
            }

            short[] scratched = Apply(mono, r, groups, bars, depth, mix, mixCurve, depthCurve);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Wav.Encode(scratched, r.SampleRate, cancellationToken))]);
        }

        // ample 3: the same moves on the float take at unit scale, with no integer step, no clip and no 16-bit rounding
        private static byte[] RenderFloat(RenderRequest r, byte[]? input, Func<string, string> text, CancellationToken cancellationToken)
        {
            int rate = r.SampleRate;
            float[] left, right;
            bool stereo = false;
            if (input is not null)
            {
                (left, right, stereo, rate) = FloatTake.Decode(input);
            }
            else
            {
                left = right = new float[r.BarCount * r.SamplesPerBar];
            }

            if (text("enabled") == "off") return input ?? FloatTake.Encode(left, null, rate);
            string[] groups = [.. text("pattern").Split('|').Select(g => g.Replace(" ", string.Empty, StringComparison.Ordinal)).Where(g => g.Length > 0)];
            if (groups.Length == 0) groups = ["x.x.b...x.x.r..."];
            HashSet<int> bars = [.. text("bars").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(b => Read(b, 0)).Where(b => b > 0)];
            int depth = Fine.Samples(Math.Clamp(Decibels.Hundredths(text("depth"), 12000), 1000, 60000), rate);
            int mix = Math.Clamp(Decibels.Hundredths(text("mix"), 10000), 0, 10000);
            double[]? mixCurve = CurveReader.PerSample(text("mix"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 0, 100);
            double[]? depthCurve = CurveReader.PerSample(text("depth"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 10, 600);
            float[] l = ApplyFloat(left, r, rate, groups, bars, depth, mix, mixCurve, depthCurve, cancellationToken);
            float[]? rr = stereo ? ApplyFloat(right, r, rate, groups, bars, depth, mix, mixCurve, depthCurve, cancellationToken) : null;
            return FloatTake.Encode(l, rr, rate);
        }

        private static float[] ApplyFloat(
            float[] x, RenderRequest r, int rate, string[] groups, HashSet<int> bars, int fixedDepth, int fixedMix, double[]? mixCurve, double[]? depthCurve,
            CancellationToken cancellationToken)
        {
            float[] y = (float[])x.Clone();
            int edge = Math.Max(1, rate / 500);
            static bool Moves(char c) => c is 'x' or 'c' or 'b' or 'f' or 'r' or '-';
            for (int ob = 0; BarSteps.Start(r, ob, 0, 1) < x.Length; ob++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int songBar = r.FirstBar + ob;
                if (bars.Count > 0 && !bars.Contains(songBar)) continue;
                string grid = groups[(songBar - 1) % groups.Length];
                int steps = grid.Length is 12 or 24 or 32 ? grid.Length : 16;
                for (int st = 0; st < steps; st++)
                {
                    char move = grid[st % grid.Length];
                    if (!Moves(move)) continue;
                    long start = BarSteps.Start(r, ob, st, steps);
                    int length = (int)(BarSteps.Start(r, ob, st + 1, steps) - start);
                    int depth = fixedDepth;
                    if (depthCurve is not null) depth = Fine.Samples((int)Math.Round(depthCurve[(int)Math.Min(start, x.Length - 1)] * 100), rate);
                    int half = Math.Max(1, length / 2);
                    bool rampIn = st == 0 || !Moves(grid[(st - 1) % grid.Length]);
                    bool rampOut = st == steps - 1 || !Moves(grid[(st + 1) % grid.Length]);
                    for (int i = 0; i < length && start + i < x.Length; i++)
                    {
                        long triangle = i < half ? (long)depth * 256 * i / half : (long)depth * 256 * (length - i) / Math.Max(1, length - half);
                        long position = move switch
                        {
                            'x' or 'c' => triangle,
                            'b' => (long)depth * 256 * (length - i) / Math.Max(1, length),
                            'f' => (long)depth * 256 * i / Math.Max(1, length),
                            'r' => (long)depth * 4 * 256 * ((long)(length - i) * (length - i)) / Math.Max(1L, (long)length * length),
                            _ => 0,
                        };
                        bool open = move != '-' && (move != 'c' || Math.Abs(i - half) > length / 8);
                        int amount = move == 'r' ? 256 * (length - i) / Math.Max(1, length) : 256;
                        long read = (start * 256) + position;
                        long whole = read >> 8;
                        int fraction = (int)(read & 255);
                        double a = whole < x.Length ? x[whole] : 0;
                        double b = whole + 1 < x.Length ? x[whole + 1] : 0;
                        double scratched = open ? (((a * (256 - fraction)) + (b * fraction)) / 256.0) * amount / 256.0 : 0;
                        int ramp = Math.Min(256, Math.Min(rampIn ? i : edge, rampOut ? length - 1 - i : edge) * 256 / edge);
                        double wet = ((scratched * ramp) + (x[start + i] * (double)(256 - ramp))) / 256.0;
                        int mix = mixCurve is null ? fixedMix : (int)Math.Round(mixCurve[start + i] * 100);
                        y[start + i] = (float)(((wet * mix) + (x[start + i] * (double)(10000 - mix))) / 10000.0);
                    }
                }
            }

            return y;
        }

        private static short[] Apply(short[] x, RenderRequest r, string[] groups, HashSet<int> bars, int fixedDepth, int fixedMix, double[]? mixCurve, double[]? depthCurve)
        {
            short[] y = (short[])x.Clone();
            int edge = Math.Max(1, r.SampleRate / 500);
            for (int ob = 0; BarSteps.Start(r, ob, 0, 1) < x.Length; ob++)
            {
                int songBar = r.FirstBar + ob;
                if (bars.Count > 0 && !bars.Contains(songBar))
                {
                    continue;
                }

                string grid = groups[(songBar - 1) % groups.Length];
                int steps = grid.Length is 12 or 24 or 32 ? grid.Length : 16;
                for (int st = 0; st < steps; st++)
                {
                    char move = grid[st % grid.Length];
                    if (move is not ('x' or 'c' or 'b' or 'f' or 'r' or '-'))
                    {
                        continue;
                    }

                    long start = BarSteps.Start(r, ob, st, steps);
                    int length = (int)(BarSteps.Start(r, ob, st + 1, steps) - start);
                    int depth = fixedDepth;
                    if (depthCurve is not null)
                    {
                        depth = Fine.Samples((int)Math.Round(depthCurve[(int)Math.Min(start, x.Length - 1)] * 100), r.SampleRate);
                    }

                    int half = Math.Max(1, length / 2);
                    // only an edge next to an untouched step is ramped, so two scratched or cut steps in a row join without a gap
                    bool rampIn = st == 0 || grid[(st - 1) % grid.Length] is not ('x' or 'c' or 'b' or 'f' or 'r' or '-');
                    bool rampOut = st == steps - 1 || grid[(st + 1) % grid.Length] is not ('x' or 'c' or 'b' or 'f' or 'r' or '-');
                    for (int i = 0; i < length && start + i < x.Length; i++)
                    {
                        // where the record is, in 1/256 samples ahead of the start of the step, how loud, and whether the fader is open
                        long triangle = i < half ? (long)depth * 256 * i / half : (long)depth * 256 * (length - i) / Math.Max(1, length - half);
                        long position = move switch
                        {
                            'x' or 'c' => triangle,
                            'b' => (long)depth * 256 * (length - i) / Math.Max(1, length),
                            'f' => (long)depth * 256 * i / Math.Max(1, length),
                            'r' => (long)depth * 4 * 256 * ((long)(length - i) * (length - i)) / Math.Max(1L, (long)length * length),
                            _ => 0,
                        };
                        bool open = move != '-' && (move != 'c' || Math.Abs(i - half) > length / 8);
                        int amount = move == 'r' ? 256 * (length - i) / Math.Max(1, length) : 256;
                        long read = (start * 256) + position;
                        long whole = read >> 8;
                        int fraction = (int)(read & 255);
                        int a = whole < x.Length ? x[whole] : 0;
                        int b = whole + 1 < x.Length ? x[whole + 1] : 0;
                        int scratched = open ? ((((a * (256 - fraction)) + (b * fraction)) >> 8) * amount) >> 8 : 0;
                        // short ramps at the edges of a step (about 2 ms), so a step never clicks
                        int ramp = Math.Min(256, Math.Min(rampIn ? i : edge, rampOut ? length - 1 - i : edge) * 256 / edge);
                        int wet = ((scratched * ramp) + (x[start + i] * (256 - ramp))) >> 8;
                        int mix = mixCurve is null ? fixedMix : (int)Math.Round(mixCurve[start + i] * 100);
                        y[start + i] = FixedAudio.Clip((int)((((long)wet * mix) + ((long)x[start + i] * (10000 - mix))) / 10000));
                    }
                }
            }

            return y;
        }
    }

    /// <summary>The sidechain-like duck: the sound dips at every hit of a step pattern and comes back up over the release (linear, integer gain), like a pumping compressor keyed by the kick.</summary>
    private sealed class Duck : IBlockRenderer
    {
        public string BlockType => "duck";

        public string Id => "builtin.duck";

        public string Version => "5";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            byte[]? floatInput = r.Inputs.GetValueOrDefault("in");
            if (floatInput is not null && TakePrecision.MakesFrom("duck", false, r.FloatMode, FloatTake.Is(floatInput), r.FloatRuleVersion))
            {
                // ample 3: the same integer gain curve, applied to the float samples (x * gain / 32768), no rounding and no clip
                if (Text("enabled") == "off") return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", floatInput)]);
                FloatTake.FloatView view = new(floatInput);   // read in place, written straight into the take (plan D step 10)
                int[] curve = Curve(r, Text, view.Frames);
                byte[] ducked = FloatTake.Header(view.Frames, view.Stereo, view.SampleRate);
                for (int k = 0; k < view.Frames; k++)
                {
                    FloatTake.Write(ducked, k, 0, view.Stereo, (float)((double)view.Left(k) * curve[k] / 32768.0));
                    if (view.Stereo) FloatTake.Write(ducked, k, 1, true, (float)((double)view.Right(k) * curve[k] / 32768.0));
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", ducked)]);
            }

            byte[]? input = r.Inputs.GetValueOrDefault("in");
            bool stereo = input is not null && ChannelAudio.IsStereo(input);
            StereoBuffer channels = default!;
            int rate = r.SampleRate;
            short[] samples;
            if (stereo)
            {
                (channels, rate) = ChannelAudio.Decode(input!);
                samples = channels.Left;
            }
            else
            {
                samples = input is not null ? Wav.Decode(input).Samples : new short[r.BarCount * r.SamplesPerBar];
            }

            string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            if (Text("enabled") == "off")
            {
                // bypass: the sound goes through untouched, stereo stays the very same bytes
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", stereo ? input! : Wav.Encode(samples, r.SampleRate, cancellationToken))]);
            }

            int[] gain = Curve(r, Text, samples.Length);
            if (stereo)
            {
                // one gain curve for both channels, so left and right can never pump differently
                short[] left = Apply(channels.Left, gain);
                short[] right = Apply(channels.Right, gain);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer(left, right), rate))]);
            }

            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", Wav.Encode(Apply(samples, gain), r.SampleRate, cancellationToken))]);
        }

        private static short[] Apply(short[] samples, int[] gain)
        {
            short[] result = new short[samples.Length];
            for (int i = 0; i < samples.Length; i++)
            {
                result[i] = FixedAudio.Clip((long)samples[i] * gain[i] >> 15);
            }

            return result;
        }

        private static int[] Curve(RenderRequest r, Func<string, string> text, int length)
        {
            int depth = Math.Clamp(Decibels.Hundredths(text("depth"), 1000), 0, 4000);
            int release = Math.Max(1, Fine.Samples(Math.Clamp(Decibels.Hundredths(text("release"), 16000), 1000, 200000), r.SampleRate));
            // a release curve is read where each dip starts ("follows": "note": a step of the pattern is the duck's note)
            double[]? releaseCurve = CurveReader.PerSample(text("release"), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, 10, 2000);
            string pattern = text("pattern").Replace("|", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
            if (pattern.Length == 0)
            {
                pattern = "x...x...x...x...";
            }

            int attack = Math.Max(1, r.SampleRate * 4 / 1000);
            release = Math.Max(release, attack + 1);
            int stepLength = Math.Max(1, (int)(r.SamplesPerBar / (4.0 * r.BeatsPerBar)));
            long StepAt(long step) => r.Span is { } span ? BarSteps.Quarter(span, step / 4.0) : step * stepLength;   // a step is a sixteenth note
            int floor = FixedAudio.GainFromCentiDb(-depth);
            // curves step 8: a depth curve (dB) gives the floor of the dip at every sample; without one the floor is fixed, as before
            double[]? depthCurve = CurveReader.PerSample(text("depth"), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, 0, 40);
            int[]? floors = null;
            if (depthCurve is not null)
            {
                floors = new int[length];
                int lastCenti = int.MinValue, lastFloor = floor;
                for (int i = 0; i < length; i++)
                {
                    int centi = Math.Clamp((int)Math.Round(depthCurve[i] * 100), 0, 4000);
                    if (centi != lastCenti)
                    {
                        lastCenti = centi;
                        lastFloor = FixedAudio.GainFromCentiDb(-centi);
                    }

                    floors[i] = lastFloor;
                }
            }

            int[] gain = new int[length];
            Array.Fill(gain, 32768);
            for (long step = 0; StepAt(step) < length; step++)
            {
                if (pattern[(int)(step % pattern.Length)] != 'x')
                {
                    continue;
                }

                long start = StepAt(step);
                int dip = releaseCurve is null
                    ? release
                    : Math.Max(Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(releaseCurve[start] * 100), 1000, 200000), r.SampleRate)), attack + 1);
                for (int i = 0; i < dip && start + i < length; i++)
                {
                    if (floors is not null)
                    {
                        floor = floors[start + i];
                    }

                    // the dip starts with a short ramp (about 4 ms) so the gain never jumps: a step makes a click
                    int g = i < attack
                        ? 32768 - (int)((long)(32768 - floor) * i / attack)
                        : floor + (int)((long)(32768 - floor) * (i - attack) / Math.Max(1, dip - attack));
                    if (g < gain[start + i])
                    {
                        gain[start + i] = g;
                    }
                }
            }

            return gain;
        }
    }

    /// <summary>Reads the leading whole number of a value like <c>-3 dB</c> or <c>40%</c>.</summary>
    internal static int Read(string text, int fallback)
    {
        int end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || end == 0 && text[end] is '-' or '+'))
        {
            end++;
        }

        return int.TryParse(text[..end], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? v : fallback;
    }

    /// <summary>Coefficient (Q15) of a one-pole filter at <paramref name="hz"/>: x/(1+x) with x = 2*pi*fc/fs.</summary>
    internal static long Coefficient(int hz, int sampleRate) => CoefficientCenti((int)Math.Min(int.MaxValue / 2, (long)hz * 100), sampleRate);

    /// <summary><see cref="Coefficient"/> for a frequency in hundredths of a hertz.</summary>
    internal static long CoefficientCenti(int centiHz, int sampleRate)
    {
        long x = 205887L * Math.Clamp((long)centiHz, 100, (sampleRate / 2 - 1) * 100L) / (sampleRate * 100L);
        return x * 32768 / (32768 + x);
    }

    /// <summary>
    /// Coefficient (Q15) of a one-pole low pass whose -3 dB point is close to <paramref name="hz"/>: 1 - e^(-2 pi fc / fs), with e^x summed as a series in integers (Q24), so it is
    /// the same everywhere. <see cref="Coefficient"/> is the older guess x/(1+x), which lands too low at high frequencies (6 kHz asked gave about 4.3 kHz); the instruments keep it.
    /// </summary>
    internal static long CutoffCoefficient(int hz, int sampleRate) =>
        CutoffCoefficientCenti((int)Math.Min(int.MaxValue / 2, (long)hz * 100), sampleRate);

    /// <summary><see cref="CutoffCoefficient"/> for a frequency in hundredths of a hertz.</summary>
    internal static long CutoffCoefficientCenti(int centiHz, int sampleRate)
    {
        long x = 105414357L * Math.Clamp((long)centiHz, 100, (sampleRate / 2 - 1) * 100L) / (sampleRate * 100L);   // 2 pi fc / fs in Q24 (2 pi is 105414357 / 2^24)
        long sum = 1L << 24, term = 1L << 24;
        for (int k = 1; k < 40 && term > 0; k++)
        {
            term = term * x / k >> 24;
            sum += term;
        }

        return 32768 - ((32768L << 24) / sum);
    }

    /// <summary>A one-pole low pass with its -3 dB point at <paramref name="hz"/> (see <see cref="CutoffCoefficient"/>); the effects use it.</summary>
    internal static int[] LowPassAt(int[] x, int hz, int sampleRate) => OnePole(x, CutoffCoefficient(hz, sampleRate));

    private static int[] LowPassAtCenti(int[] x, int centiHz, int sampleRate) => OnePole(x, CutoffCoefficientCenti(centiHz, sampleRate));

    /// <summary>Two one-pole low passes in a row with the -3 dB point of the pair at <paramref name="hz"/> (each stage sits higher, at 1.554 times: one stage is -1.5 dB there).</summary>
    private static int[] LowPass2At(int[] x, int hz, int sampleRate, int fine)
    {
        long a = CutoffCoefficientCenti(PairCenti(hz, sampleRate), sampleRate);   // hz in hundredths
        return OnePole(OnePole(x, a, fine), a, fine);
    }

    internal static int PairCutoff(int hz, int sampleRate) => (int)Math.Min(sampleRate / 2 - 1, (long)hz * 1554 / 1000);

    /// <summary>A filter state that carries <paramref name="fine"/> extra bits, as a sample: rounded to the nearest (0 bits: as it is, version 1.0).</summary>
    internal static long Rounded(long state, int fine) => fine == 0 ? state : (state + (1L << (fine - 1))) >> fine;

    // the same low pass as OnePole, into an array the caller gives (a rented scratch array: it may be longer than x, only x.Length values are written)
    // fine: extra bits in the state. With 0 (version 1.0) the step rounds down, so the output stops short of the input and silence leaves a constant behind.
    private static void OnePoleInto(int[] x, int count, long a, int[] y, int fine = 0)
    {
        long state = 0;
        for (int i = 0; i < count; i++)
        {
            state += a * (((long)x[i] << fine) - state) >> 15;
            y[i] = (int)Rounded(state, fine);
        }
    }

    private static int[] OnePole(int[] x, long a, int fine = 0)
    {
        int[] y = new int[x.Length];
        long state = 0;
        for (int i = 0; i < x.Length; i++)
        {
            state += a * (((long)x[i] << fine) - state) >> 15;
            y[i] = (int)Rounded(state, fine);
        }

        return y;
    }

    /// <summary>The same low pass over the first <paramref name="count"/> samples of an array that may be longer (a rented scratch array).
    /// The result is exactly <paramref name="count"/> long.</summary>
    internal static int[] LowPassFirst(int[] x, int count, int centiHz, int sampleRate)
    {
        long a = CoefficientCenti(centiHz, sampleRate);
        int[] y = new int[count];
        long state = 0;
        for (int i = 0; i < count; i++)
        {
            state += a * (x[i] - state) >> 15;
            y[i] = (int)state;
        }

        return y;
    }

    /// <summary>The low pass of <see cref="LowPassFirst"/> with a cutoff per sample (hundredths of a hertz): the coefficient follows the curve.</summary>
    internal static int[] LowPassCurve(int[] x, int count, int[] centiHz, int sampleRate)
    {
        int[] y = new int[count];
        long state = 0, a = 0;
        int last = -1;
        for (int i = 0; i < count; i++)
        {
            int c = centiHz[i];
            if (c != last)
            {
                a = CoefficientCenti(c, sampleRate);
                last = c;
            }

            state += a * (x[i] - state) >> 15;
            y[i] = (int)state;
        }

        return y;
    }

    internal static int[] LowPass(int[] x, int hz, int sampleRate)
    {
        long a = Coefficient(hz, sampleRate);
        int[] y = new int[x.Length];
        long state = 0;
        for (int i = 0; i < x.Length; i++)
        {
            state += a * (x[i] - state) >> 15;
            y[i] = (int)state;
        }

        return y;
    }

    private static int Db(Func<string, int, int> p, string name, int fallback, int min, int max) =>
        FixedAudio.GainFromCentiDb(Math.Clamp(p(name, fallback * 100), min * 100, max * 100));

    private static int Percent(Func<string, int, int> p, string name, int fallback) => Math.Clamp(p(name, fallback * 100), 0, 10000);   // hundredths

    private static int[] Mix(int[] dry, int[] wet, int percent) => [.. dry.Select((d, i) => (int)(((long)d * (10000 - percent) + (long)wet[i] * percent) / 10000))];

    private static int[] Eq(Func<string, int, int> p, int[] x, int rate)
    {
        int low = Db(p, "low", 0, -12, 12);
        int mid = Db(p, "mid", 0, -12, 12);
        int high = Db(p, "high", 0, -12, 12);
        int lowHz = Math.Clamp(p("low_hz", 25000), 4000, 200000);       // hundredths of a hertz
        int highHz = Math.Clamp(p("high_hz", 300000), 100000, 1200000);
        // the two corners may be written the wrong way round (their ranges overlap): the lower one is the low corner, else the mid band is negative and a boost cuts (eq 3)
        if (lowHz > highHz) (lowHz, highHz) = (highHz, lowHz);
        int[] a = ScratchPool.Rent<int>(x.Length);   // scratch: both low passes are gone when the band split is done
        int[] b = ScratchPool.Rent<int>(x.Length);
        try
        {
            int fine = p("fine", Rounding.Precise);
            OnePoleInto(x, x.Length, CutoffCoefficientCenti(lowHz, rate), a, fine);
            OnePoleInto(x, x.Length, CutoffCoefficientCenti(highHz, rate), b, fine);
            int[] y = new int[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                long bandLow = a[i];
                long bandMid = b[i] - a[i];
                long bandHigh = x[i] - b[i];
                y[i] = (int)((bandLow * low + bandMid * mid + bandHigh * high) >> 15);
            }

            return y;
        }
        finally
        {
            ScratchPool.Return(a);
            ScratchPool.Return(b);
        }
    }

    /// <summary>The parameters of the eq that may be curves (curves step 5).</summary>
    private static readonly string[] EqCurves = ["low", "mid", "high", "low_hz", "high_hz"];
    private static readonly string[] DeEssCurveNames = ["frequency", "threshold", "ratio"];

    /// <summary>The eq with curves: a curve per parameter (null: the fixed value), the fixed values in hundredths (dB, Hz) and the rounding bits.</summary>
    private sealed record EqSettings(double[]? Low, double[]? Mid, double[]? High, double[]? LowHz, double[]? HighHz, int FixedLow, int FixedMid, int FixedHigh,
        int FixedLowHz, int FixedHighHz, int Fine);

    /// <summary>How many samples share one pair of corner coefficients in <see cref="EqCurved"/> (the gains change every sample).</summary>
    internal const int EqCurveBlock = 32;

    // the low pass of the de-esser with its corner along a curve (Hz per sample), a coefficient per DeEssCurveBlock samples
    private static int[] SplitCurved(int[] x, double[] hzCurve, int rate)
    {
        int[] y = new int[x.Length];
        long state = 0, a = 0;
        for (int i = 0; i < x.Length; i++)
        {
            if (i % DeEssCurveBlock == 0)
            {
                int centi = (int)Math.Round(hzCurve[Math.Min(i, hzCurve.Length - 1)] * 100);
                a = CutoffCoefficientCenti(Math.Clamp(centi, 200000, Math.Max(2001, rate / 2 - 100) * 100), rate);
            }

            state += a * ((long)x[i] - state) >> 15;
            y[i] = (int)state;
        }

        return y;
    }

    /// <summary>How many samples share one drive, gain and vowel when they follow curves in the filter 2.0 (curves step 5).</summary>
    internal const int FilterCurveBlock = 32;

    /// <summary>
    /// The eq of <see cref="Eq"/> with band gains and corners that follow curves (curves step 5): a gain is read every sample, so a fade of a band has no steps; the
    /// two corners are read every <see cref="EqCurveBlock"/> samples (a one-pole coefficient moves smoothly along a curve that is a line between its points), with the
    /// state of each low pass kept, so a moving corner does not click. Fixed-point as <see cref="Eq"/>; JavaScript twin: the curve path of web/lib/clientside-eq.mjs.
    /// </summary>
    private static int[] EqCurved(int[] x, int rate, EqSettings s)
    {
        static int Centi(double[]? curve, int i, int fixedValue) => curve is null ? fixedValue : (int)Math.Round(curve[Math.Min(i, curve.Length - 1)] * 100);
        int[] y = new int[x.Length];
        long lowState = 0, highState = 0, aLow = 0, aHigh = 0;
        for (int i = 0; i < x.Length; i++)
        {
            if (i % EqCurveBlock == 0)
            {
                int lowHz = Math.Clamp(Centi(s.LowHz, i, s.FixedLowHz), 4000, 200000), highHz = Math.Clamp(Centi(s.HighHz, i, s.FixedHighHz), 100000, 1200000);
                if (lowHz > highHz) (lowHz, highHz) = (highHz, lowHz);   // the corners in order, as Eq does
                aLow = CutoffCoefficientCenti(lowHz, rate);
                aHigh = CutoffCoefficientCenti(highHz, rate);
            }

            lowState += aLow * (((long)x[i] << s.Fine) - lowState) >> 15;
            highState += aHigh * (((long)x[i] << s.Fine) - highState) >> 15;
            long a = Rounded(lowState, s.Fine), b = Rounded(highState, s.Fine);
            int low = FixedAudio.GainFromCentiDb(Math.Clamp(Centi(s.Low, i, s.FixedLow), -1200, 1200));
            int mid = FixedAudio.GainFromCentiDb(Math.Clamp(Centi(s.Mid, i, s.FixedMid), -1200, 1200));
            int high = FixedAudio.GainFromCentiDb(Math.Clamp(Centi(s.High, i, s.FixedHigh), -1200, 1200));
            y[i] = (int)((a * low + (b - a) * mid + (x[i] - b) * high) >> 15);
        }

        return y;
    }

    private static int[] Distortion(Func<string, int, int> p, int[] x, int rate) => Distortion(p, x, rate, null, null, null);

    // the drive (dB, 0 to 36), the level (dB, -24 to 12) and the tone (Hz, 500 to 16000) may be curves per sample; the gain of a drive and the coefficient of the
    // tone are worked out again only when their hundredth (of a dB, of a hertz) changes
    private static int[] Distortion(Func<string, int, int> p, int[] x, int rate, double[]? driveCurve, double[]? levelCurve, double[]? toneCurve)
    {
        int drive = Math.Clamp(p("drive", 1200), 0, 3600);   // hundredths of a dB
        long GainOf(int centi)
        {
            long g = 32768;
            for (int left = centi; left > 0; left -= 1200)
            {
                g = g * FixedAudio.GainFromCentiDb(Math.Min(left, 1200)) >> 15;
            }

            return g;
        }

        long gain = GainOf(drive);
        int lastDrive = drive;

        bool hard = p("mode", 0) == 1;
        bool oversampled = p("oversample", 4) == 4;   // ample 3: four times the rate with real filters; ample-legacy-v0.2.2: the four points below
        int level = Db(p, "level", 0, -24, 12);
        int lastLevelCenti = int.MinValue;
        int[] driven = ScratchPool.Rent<int>(x.Length);   // scratch: shaped, then low passed, then gone
        int[] tone = ScratchPool.Rent<int>(x.Length);
        try
        {
            if (oversampled)
            {
                long fixedGain = gain;
                long GainAt(int i)
                {
                    if (driveCurve is null) return fixedGain;
                    int centi = Math.Clamp((int)Math.Round(driveCurve[i] * 100), 0, 3600);
                    if (centi != lastDrive)
                    {
                        lastDrive = centi;
                        gain = GainOf(centi);
                    }

                    return gain;
                }

                DistortionOversampler.Run(x, x.Length, GainAt, hard, driven);
            }

            // ample-legacy-v0.2.2: four points on the line from the last sample to this one, each shaped, and their mean. The shaping makes harmonics above
            // half the sample rate; without this they fold back as fizz (aliasing), with it somewhat less of them do.
            for (int i = 0; !oversampled && i < x.Length; i++)
            {
                if (driveCurve is not null)
                {
                    int centi = Math.Clamp((int)Math.Round(driveCurve[i] * 100), 0, 3600);
                    if (centi != lastDrive)
                    {
                        lastDrive = centi;
                        gain = GainOf(centi);
                    }
                }

                long previous = i > 0 ? x[i - 1] : 0, sum = 0;
                for (int k = 1; k <= 4; k++)
                {
                    long v = (previous + ((x[i] - previous) * k >> 2)) * gain >> 15;
                    sum += hard ? Math.Clamp(v, -32767, 32767) : v * 32767 / (32768 + Math.Abs(v));
                }

                driven[i] = (int)(sum >> 2);
            }

            // the low pass runs over the shaped samples (driven may be longer than x: only x.Length of them count)
            if (toneCurve is null)
            {
                OnePoleInto(driven, x.Length, CutoffCoefficientCenti(Math.Clamp(p("tone", 800000), 50000, 1600000), rate), tone);
            }
            else
            {
                // the same low pass with its coefficient per sample; the state is kept, so the sweep has no steps
                long state = 0, a = 0;
                int lastCenti = int.MinValue;
                for (int i = 0; i < x.Length; i++)
                {
                    int centi = Math.Clamp((int)Math.Round(toneCurve[i] * 100), 50000, 1600000);
                    if (centi != lastCenti)
                    {
                        lastCenti = centi;
                        a = CutoffCoefficientCenti(centi, rate);
                    }

                    state += a * ((long)driven[i] - state) >> 15;
                    tone[i] = (int)state;
                }
            }

            int[] wet = new int[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                if (levelCurve is not null)
                {
                    int centi = Math.Clamp((int)Math.Round(levelCurve[i] * 100), -2400, 1200);
                    if (centi != lastLevelCenti)
                    {
                        lastLevelCenti = centi;
                        level = FixedAudio.GainFromCentiDb(centi);
                    }
                }

                wet[i] = (int)((long)tone[i] * level >> 15);
            }

            return Mix(x, wet, Percent(p, "mix", 100));
        }
        finally
        {
            ScratchPool.Return(driven);
            ScratchPool.Return(tone);
        }
    }

    /// <summary>The distortion in double (ample 3): the same drive, shaping, tone and level as the integer one, nothing rounded or clipped.</summary>
    private static double[] DistortionD(
        Func<string, int, int> p, double[] x, int rate, double[]? driveCurve, double[]? levelCurve, double[]? toneCurve)
    {
        int drive = Math.Clamp(p("drive", 1200), 0, 3600);
        static double GainOf(int centi)
        {
            double g = 1;
            for (int left = centi; left > 0; left -= 1200) g *= FixedAudio.GainFromCentiDb(Math.Min(left, 1200)) / 32768.0;
            return g;
        }

        double gain = GainOf(drive);
        int lastDrive = drive;
        double GainAt(int i)
        {
            if (driveCurve is null) return gain;
            int centi = Math.Clamp((int)Math.Round(driveCurve[i] * 100), 0, 3600);
            if (centi != lastDrive)
            {
                lastDrive = centi;
                gain = GainOf(centi);
            }

            return gain;
        }

        bool hard = p("mode", 0) == 1;
        bool oversampled = p("oversample", 4) == 4;
        double level = Db(p, "level", 0, -24, 12) / 32768.0;
        int lastLevelCenti = int.MinValue;
        double[] driven = new double[x.Length];
        if (oversampled)
        {
            DistortionOversampler.RunD(x, x.Length, GainAt, hard, driven);
        }
        else
        {
            for (int i = 0; i < x.Length; i++)
            {
                double g = GainAt(i), previous = i > 0 ? x[i - 1] : 0, sum = 0;
                for (int k = 1; k <= 4; k++)
                {
                    double v = (previous + ((x[i] - previous) * k / 4)) * g;
                    sum += hard ? Math.Clamp(v, -32767.0, 32767.0) : v * 32767.0 / (32768.0 + Math.Abs(v));
                }

                driven[i] = sum / 4;
            }
        }

        double[] tone;
        if (toneCurve is null)
        {
            tone = OnePoleD(driven, CutoffCoefficientCenti(Math.Clamp(p("tone", 800000), 50000, 1600000), rate));
        }
        else
        {
            tone = new double[x.Length];
            double state = 0, a = 0;
            int lastCenti = int.MinValue;
            for (int i = 0; i < x.Length; i++)
            {
                int centi = Math.Clamp((int)Math.Round(toneCurve[i] * 100), 50000, 1600000);
                if (centi != lastCenti)
                {
                    lastCenti = centi;
                    a = CutoffCoefficientCenti(centi, rate) / 32768.0;
                }

                state += a * (driven[i] - state);
                tone[i] = state;
            }
        }

        double mix = Percent(p, "mix", 100);
        double[] y = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            if (levelCurve is not null)
            {
                int centi = Math.Clamp((int)Math.Round(levelCurve[i] * 100), -2400, 1200);
                if (centi != lastLevelCenti)
                {
                    lastLevelCenti = centi;
                    level = FixedAudio.GainFromCentiDb(centi) / 32768.0;
                }
            }

            y[i] = (x[i] * (10000 - mix) + (tone[i] * level) * mix) / 10000;
        }

        return y;
    }

    private static int[] Delay(Func<string, int, int> p, int[] x, int rate)
    {
        int synced = p("time_samples", 0);   // sync: the length of the note value in samples (0 when sync is off)
        int length = synced > 0 ? synced : Math.Max(1, Fine.Samples(Math.Clamp(p("time", 25000), 100, 200000), rate));
        int feedback = Math.Clamp(p("feedback", 3500), 0, 9000);
        int mix = Percent(p, "mix", 30);
        if (currentRoom is { } room && (room.First is not null || room.Second is not null || room.Synced is not null))
        {
            return DelayCurved(x, rate, synced, room.First, room.Second, p("time", 25000), feedback, mix, room.Synced);
        }

        DelayLane lane = new(Math.Min(length, Math.Max(1, x.Length)), feedback, mix);
        int[] y = new int[x.Length];
        for (int i = 0; i < x.Length; i++) y[i] = lane.Step(x[i]);
        return y;
    }

    /// <summary>
    /// One side of the plain delay, a sample at a time: a ring as long as the echo time holds what comes out again (the sound and its feedback), so there is
    /// no array of echoes as long as the song (MEM-3). The first turn of the ring is silence.
    /// </summary>
    /// <param name="length">The echo time in samples.</param>
    /// <param name="feedback">The feedback in hundredths of a percent.</param>
    /// <param name="mix">The level of the echo in hundredths of a percent.</param>
    private sealed class DelayLane(int length, int feedback, int mix)
    {
        private readonly int[] ring = new int[length];
        private int at;

        public int Step(int x)
        {
            int echo = ring[at];
            ring[at] = x + (int)((long)echo * feedback / 10000);
            at = at + 1 == ring.Length ? 0 : at + 1;
            return x + (int)((long)echo * mix / 10000);
        }
    }

    /// <summary><see cref="DelayLane"/> in double (ample 3).</summary>
    /// <param name="length">The echo time in samples.</param>
    /// <param name="feedback">The feedback in hundredths of a percent.</param>
    /// <param name="mix">The level of the echo in hundredths of a percent.</param>
    private sealed class DelayLaneD(int length, int feedback, int mix)
    {
        private readonly double[] ring = new double[length];
        private int at;

        public double Step(double x)
        {
            double echo = ring[at];
            ring[at] = x + (echo * feedback / 10000.0);
            at = at + 1 == ring.Length ? 0 : at + 1;
            return x + (echo * mix / 10000.0);
        }
    }

    // the ring of the plain delay in samples: the note value when the delay is synced, else its time; never longer than the take (the rest is not heard)
    private static int DelaySamples(Func<string, int, int> p, int rate, int frames) => Math.Min(
        Math.Max(1, frames),
        p("time_samples", 0) is > 0 and int synced ? synced : Math.Max(1, Fine.Samples(Math.Clamp(p("time", 25000), 100, 200000), rate)));

    // whether a curve of the room or of the echo is current: then the block has no plain lane
    private static bool RoomMoves => currentRoom is { } room && (room.First is not null || room.Second is not null || room.Synced is not null);

    // one side of a 16-bit effect that needs no more of the sound than the sample of now, or null when it has no such form (or a curve moves it)
    private static Func<int, int>? Lane(string type, Func<string, int, int> p, int rate, int frames, bool right) => RoomMoves ? null : type switch
    {
        "delay" => new DelayLane(DelaySamples(p, rate, frames), Math.Clamp(p("feedback", 3500), 0, 9000), Percent(p, "mix", 30)).Step,
        "reverb" => ReverbLaneOf(p, rate, right).Step,
        _ => null,
    };

    // the same for the float takes (ample 3), at the 16-bit scale
    private static Func<double, double>? LaneD(string type, Func<string, int, int> p, int rate, int frames, bool right) => RoomMoves ? null : type switch
    {
        "delay" => new DelayLaneD(DelaySamples(p, rate, frames), Math.Clamp(p("feedback", 3500), 0, 9000), Percent(p, "mix", 30)).Step,
        "reverb" => new ReverbLaneD(Math.Clamp(p("size", 5000), 100, 10000), Math.Clamp(p("decay", 6000), 0, 9500), Percent(p, "mix", 25), rate, right).Step,
        _ => null,
    };

    // a 16-bit take through a lane per side into the bytes of the new take; without a right lane it is mono
    private static byte[] Through(Pcm16 input, int rate, Func<int, int> left, Func<int, int>? right)
    {
        byte[] take = right is null ? Wav.Header(input.Frames, rate) : StereoWav.Header(input.Frames, rate);
        int stride = right is null ? 2 : 4;
        for (int i = 0; i < input.Frames; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(44 + (i * stride)), FixedAudio.Clip(left(input.Left(i))));
            if (right is not null) BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(46 + (i * stride)), FixedAudio.Clip(right(input.Right(i))));
        }

        return take;
    }

    // the same for a float take: at the 16-bit scale into the lanes, over 32768 into the take
    private static byte[] ThroughD(FloatTake.FloatView input, Func<double, double> left, Func<double, double>? right)
    {
        byte[] take = FloatTake.Header(input.Frames, right is not null, input.SampleRate);
        for (int i = 0; i < input.Frames; i++)
        {
            FloatTake.Write(take, i, 0, right is not null, (float)(left(input.Left(i) * 32768.0) / 32768.0));
            if (right is not null) FloatTake.Write(take, i, 1, true, (float)(right(input.Right(i) * 32768.0) / 32768.0));
        }

        return take;
    }

    /// <summary>
    /// Curves step 9: a delay whose time (ms) and/or feedback (percent) follow curves, one value per sample. The echo is read through a moving pointer between two
    /// samples (a length in 1/65536 of a sample, linear between the two neighbours), so a moving time bends the pitch of the echo as a tape does and never jumps;
    /// a time curve that does not move reads whole samples, as the fixed delay does, and gives its very samples. With sync the time is not read.
    /// </summary>
    private static int[] DelayCurved(int[] x, int rate, int synced, double[]? timeMs, double[]? feedbackPercent, int fixedTime, int fixedFeedback, int mix,
        SyncedDelay? follows)
    {
        bool moves = synced == 0 && Moves(timeMs);
        int[] echo = new int[x.Length], y = new int[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            long q16 = synced > 0 ? follows is null ? (long)synced << 16 : (long)(follows.At(i) * 65536)
                : DelayQ16(timeMs is null ? fixedTime : (int)Math.Round(Read(timeMs, i) * 100), rate, moves);
            int feedback = feedbackPercent is null ? fixedFeedback : Math.Clamp((int)Math.Round(Read(feedbackPercent, i) * 100), 0, 9000);
            long whole = q16 >> 16, frac = q16 & 0xFFFF;
            long a = i - whole;
            if (a >= 0)
            {
                long input = Between(x, a, frac), back = Between(echo, a, frac);
                echo[i] = (int)Math.Clamp(input + (back * feedback / 10000), int.MinValue, int.MaxValue);
            }

            y[i] = (int)Math.Clamp(x[i] + ((long)echo[i] * mix / 10000), int.MinValue, int.MaxValue);
        }

        return y;
    }

    // the delay of a time in hundredths of a ms, in 1/65536 of a sample (a time that does not move is cut to whole samples, as Fine.Samples)
    internal static long DelayQ16(int centiMs, int rate, bool fractional)
    {
        long time = Math.Clamp(centiMs, 100, 200000);
        long q16 = Math.Max(1L << 16, time * rate * 65536 / 100000);
        return fractional ? q16 : q16 & ~0xFFFFL;
    }

    // the value at a - frac/65536 (frac of the way back to the sample before), with whole numbers only
    private static long Between(int[] s, long a, long frac)
    {
        long here = s[a], before = a > 0 ? s[a - 1] : 0;
        return here + ((before - here) * frac >> 16);
    }

    private static double Read(double[] curve, int i) => curve[Math.Min(i, curve.Length - 1)];

    private static bool Moves(double[]? curve)
    {
        if (curve is null)
        {
            return false;
        }

        for (int i = 1; i < curve.Length; i++)
        {
            if (curve[i] != curve[0])
            {
                return true;
            }
        }

        return false;
    }

    // the comb and all-pass lengths of the classic Freeverb (samples at 44.1 kHz); the right channel is a little longer, so a mono source gets a stereo tail
    private static readonly int[] CombLengths = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
    private static readonly int[] AllPassLengths = [556, 441, 341, 225];
    private const int StereoSpread = 23;

    /// <summary>
    /// A room in the way of Freeverb, integer only. The sound that goes into the room loses its lows first (a tail full of bass is mud), then eight comb filters ring in
    /// parallel with a damped feedback (the highs die sooner than the lows, as in a real room) and four all-pass filters smear the echoes into one smooth tail.
    /// The room is about as loud as the dry sound whatever the decay; the dry sound stays as it is and mix sets the level of the room.
    /// </summary>
    private static int[] Reverb(Func<string, int, int> p, int[] x, int rate, bool right)
    {
        int size = Math.Clamp(p("size", 5000), 100, 10000);
        int decay = Math.Clamp(p("decay", 6000), 0, 9500);
        int mix = Percent(p, "mix", 25);
        if (currentRoom is { } room && (room.First is not null || room.Second is not null))
        {
            return ReverbCurved(x, rate, right, room.First, room.Second, size, decay, mix, p("fine", Rounding.Precise));
        }

        ReverbLane lane = ReverbLaneOf(p, rate, right);
        int[] y = new int[x.Length];
        for (int i = 0; i < x.Length; i++) y[i] = lane.Step(x[i]);
        return y;
    }

    private static ReverbLane ReverbLaneOf(Func<string, int, int> p, int rate, bool right) =>
        new(Math.Clamp(p("size", 5000), 100, 10000), Math.Clamp(p("decay", 6000), 0, 9500), Percent(p, "mix", 25), p("fine", Rounding.Precise), rate, right);

    /// <summary>
    /// One side of the plain room (<see cref="Reverb"/>), a sample at a time through every comb and all-pass. The combs are summed in whole numbers, so the
    /// order of the sums does not matter: the same samples as a pass per comb over the whole song, without the arrays of the feed and the wet sound (MEM-3).
    /// </summary>
    private sealed class ReverbLane
    {
        private const long Damping = 9830;               // Q15 0.30: how much of its last value the filter in each comb keeps
        private readonly long[][] combRings, passRings;
        private readonly int[] combAt = new int[CombLengths.Length], passAt = new int[AllPassLengths.Length];
        private readonly long[] stores = new long[CombLengths.Length];
        private readonly long feedback, gain, lowCoefficient;
        private readonly int mix, fine;
        private long low;

        public ReverbLane(int size, int decay, int mix, int fine, int rate, bool right)
        {
            feedback = 22938 + (9175L * decay / 9500);   // Q15, 0.70 to 0.98
            double g = feedback / 32768.0;
            gain = (long)Math.Round(32768 * Math.Sqrt(0.5 * (1 - (g * g)) / CombLengths.Length));   // the input of each comb (Q15); Math.Sqrt is exact in IEEE
            lowCoefficient = CutoffCoefficient(160, rate);
            this.mix = mix;
            this.fine = fine;
            int spread = right ? StereoSpread : 0;

            // size 50 is the classic room, 1 about half of it, 100 half again as large
            combRings = [.. CombLengths.Select(b => new long[(int)Math.Max(1, (long)(b + spread) * rate * (6000 + size) / (44100L * 11000))])];
            passRings = [.. AllPassLengths.Select(b => new long[(int)Math.Max(1, (long)(b + spread) * rate / 44100)])];
        }

        public int Step(int x)
        {
            long raised = (long)x << fine;
            low += lowCoefficient * (raised - low) >> 15;
            long feed = (raised - low) * gain >> 15, wet = 0;
            for (int c = 0; c < combRings.Length; c++)
            {
                long[] ring = combRings[c];
                int at = combAt[c];
                long delayed = ring[at];
                stores[c] = ((delayed * (32768 - Damping)) + (stores[c] * Damping)) >> 15;
                ring[at] = feed + (stores[c] * feedback >> 15);
                wet += delayed;
                combAt[c] = at + 1 == ring.Length ? 0 : at + 1;
            }

            for (int a = 0; a < passRings.Length; a++)
            {
                long[] ring = passRings[a];
                int at = passAt[a];
                long delayed = ring[at], input = wet;
                wet = delayed - input;
                ring[at] = input + (delayed >> 1);
                passAt[a] = at + 1 == ring.Length ? 0 : at + 1;
            }

            return (int)Math.Clamp(x + (Rounded(wet, fine) * mix / 10000), int.MinValue, int.MaxValue);
        }
    }

    /// <summary>
    /// Curves step 9: the room of <see cref="Reverb"/> with its size and/or decay following curves (percent per sample). The decay sets the feedback (and the input
    /// gain that keeps the room as loud) every sample. The size sets the length of each comb (whole samples, as the fixed room) at the start of every
    /// <see cref="RoomFade"/> samples; when it changed, the comb fades from its old tap to the new one over those samples. Both taps stand still while they fade, so
    /// the room grows and shrinks without a jump and without bending the pitch of its tail (a moving read pointer in the loop of a comb would bend it again on every
    /// round: a tail 9 % flat while the size swept, measured). A curve that holds one value gives the fixed room's samples. The twin is ReverbStream
    /// (web/lib/reverb-stream.mjs, processCurved), sample for sample.
    /// </summary>
    private static int[] ReverbCurved(int[] x, int rate, bool right, double[]? sizePercent, double[]? decayPercent, int fixedSize, int fixedDecay, int mix, int fine)
    {
        const long Damping = 9830;
        int spread = right ? StereoSpread : 0;
        long[][] rings = [.. CombLengths.Select(b => new long[(int)(((long)(b + spread) * rate * 16000 / (44100L * 11000)) + 3)])];
        long[] stores = new long[CombLengths.Length];
        long[][] passes = [.. AllPassLengths.Select(b => new long[Math.Max(1, (int)((long)(b + spread) * rate / 44100))])];
        int[] passAt = new int[AllPassLengths.Length];
        int[] taps = new int[CombLengths.Length], next = new int[CombLengths.Length];
        long lowCoefficient = CutoffCoefficient(160, rate), low = 0, feedback = 0, gain = 0;
        int lastDecay = -1, fade = 0;
        long write = 0;
        int[] y = new int[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            int size = sizePercent is null ? fixedSize : Math.Clamp((int)Math.Round(Read(sizePercent, i) * 100), 100, 10000);
            int decay = decayPercent is null ? fixedDecay : Math.Clamp((int)Math.Round(Read(decayPercent, i) * 100), 0, 9500);
            if (decay != lastDecay)
            {
                lastDecay = decay;
                feedback = 22938 + (9175L * decay / 9500);
                double g = feedback / 32768.0;
                gain = (long)Math.Round(32768 * Math.Sqrt(0.5 * (1 - (g * g)) / CombLengths.Length));
            }

            if (i % RoomFade == 0)
            {
                // a new block: the fades that ran are done, and each comb takes the length of the size here (and fades to it when it changed)
                for (int k = 0; k < CombLengths.Length; k++)
                {
                    taps[k] = i == 0 ? CombLength(CombLengths[k] + spread, rate, size) : next[k];
                    next[k] = CombLength(CombLengths[k] + spread, rate, size);
                }

                fade = 0;
            }

            long raised = (long)x[i] << fine;
            low += lowCoefficient * (raised - low) >> 15;
            long feed = (raised - low) * gain >> 15;
            long wet = 0;
            for (int k = 0; k < CombLengths.Length; k++)
            {
                long[] ring = rings[k];
                int n = ring.Length;
                long delayed = ring[(int)((write - taps[k] + n) % n)];
                if (next[k] != taps[k])
                {
                    long target = ring[(int)((write - next[k] + n) % n)];
                    delayed += (target - delayed) * fade >> RoomFadeBits;
                }

                stores[k] = ((delayed * (32768 - Damping)) + (stores[k] * Damping)) >> 15;
                ring[(int)(write % n)] = feed + (stores[k] * feedback >> 15);
                wet += delayed;
            }

            write++;
            fade++;
            for (int k = 0; k < passes.Length; k++)
            {
                long[] ring = passes[k];
                long delayed = ring[passAt[k]], input = wet;
                wet = delayed - input;
                ring[passAt[k]] = input + (delayed >> 1);
                passAt[k] = passAt[k] + 1 == ring.Length ? 0 : passAt[k] + 1;
            }

            y[i] = (int)Math.Clamp(x[i] + (Rounded(wet, fine) * mix / 10000), int.MinValue, int.MaxValue);
        }

        return y;
    }

    /// <summary>The bits of <see cref="RoomFade"/>.</summary>
    internal const int RoomFadeBits = 9;

    /// <summary>How many samples a comb of a room with a size curve keeps one length, and fades to the next one in (curves step 9).</summary>
    internal const int RoomFade = 1 << RoomFadeBits;

    // the length of a comb for a size in hundredths of a percent, whole samples, as the fixed room
    internal static int CombLength(int baseLength, int rate, int size) => (int)Math.Max(1, (long)baseLength * rate * (6000 + size) / (44100L * 11000));

    /// <summary>The curves of the delay (time, feedback) or the reverb (size, decay) being rendered, per sample, or null. Set by the renderer around its process calls.</summary>
    [ThreadStatic]
    private static RoomCurves? currentRoom;

    private sealed record RoomCurves(double[]? First, double[]? Second, SyncedDelay? Synced = null);

    // makes the curves of a delay or a reverb current for the process calls of one render (curves step 9), and clears them afterwards
    private static NoRoom UseRoomCurves(string blockType, Func<string, string> text, RenderRequest r, int rate, int length, bool follows = true)
    {
        if (!follows)
        {
            // the old reading of the curves of this block; a note value still follows the tempo of a song that changes it
            currentRoom = blockType == "delay" && SyncedOf(text("sync"), r, rate) is { } only ? new RoomCurves(null, null, only) : null;
            return NoRoom.Instance;
        }

        double[]? Curve(string name, double min, double max) => CurveReader.PerSample(text(name), r.SamplesPerBar, rate, r.FirstBar, length, min, max);
        currentRoom = blockType switch
        {
            "delay" => new RoomCurves(Curve("time", 1, 2000), Curve("feedback", 0, 90), SyncedOf(text("sync"), r, rate)),
            "reverb" => new RoomCurves(Curve("size", 1, 100), Curve("decay", 0, 95)),
            _ => null,
        };
        return NoRoom.Instance;
    }

    private sealed class NoRoom : IDisposable
    {
        internal static readonly NoRoom Instance = new();

        public void Dispose() => currentRoom = null;
    }

    /// <summary>One compressor over one or two channels (the detector listens to the key when one is given: sidechain). With two channels the level is the louder of both and one gain goes to both (linked), so the stereo image does not shift.</summary>
    private static int[][] Compress(Func<string, int, int> p, int rate, int[]? key, int[]? thresholds, params int[][] channels)
    {
        if (p("mode", 0) == 1 || p("reduction", 0) == 1 || p("knee", 0) > 0 || KneeRises(currentCurves?.KneeDb))
        {
            return CompressLaw(p, rate, key, thresholds, channels);
        }

        long threshold = FixedAudio.GainFromCentiDb(Math.Clamp(p("threshold", -1800), -6000, 0));
        threshold = threshold * 32767 >> 15;
        int ratio = Math.Clamp(p("ratio", 400), 100, 2000);   // hundredths
        int attack = Math.Max(1, Fine.Samples(Math.Clamp(p("attack", 1000), 100, 50000), rate));
        int release = Math.Max(1, Fine.Samples(Math.Clamp(p("release", 12000), 500, 200000), rate));
        int makeup = Db(p, "makeup", 0, 0, 12);
        int length = channels[0].Length;
        int[][] y = [.. channels.Select(_ => new int[length])];
        int fine = p("legacy", 0) == 1 ? 0 : 16;   // the extra bits of the envelope (Envelopes)
        long follow = 0;
        ModCurves? dyn = currentCurves;
        int lastRatio = ratio, lastAttack = attack, lastRelease = release, lastMakeup = makeup;
        for (int i = 0; i < length; i++)
        {
            if (dyn is not null)
            {
                if (dyn.Ratio is not null)
                {
                    lastRatio = Math.Clamp((int)Math.Round(dyn.Ratio[i] * 100), 100, 2000);
                }

                if (dyn.AttackMs is not null)
                {
                    lastAttack = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(dyn.AttackMs[i] * 100), 100, 50000), rate));
                }

                if (dyn.ReleaseMs is not null)
                {
                    lastRelease = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(dyn.ReleaseMs[i] * 100), 500, 200000), rate));
                }

                if (dyn.MakeupDb is not null)
                {
                    lastMakeup = FixedAudio.GainFromCentiDb(Math.Clamp((int)Math.Round(dyn.MakeupDb[i] * 100), 0, 1200));
                }
            }

            long level = 0;
            if (key is not null)
            {
                level = i < key.Length ? key[i] : 0;
            }
            else
            {
                foreach (int[] channel in channels)
                {
                    level = Math.Max(level, Math.Abs((long)channel[i]));
                }
            }

            follow += ((level << fine) - follow) / ((level << fine) > follow ? lastAttack : lastRelease);
            long env = follow >> fine;
            long gain = 32768;
            long limit = thresholds is not null ? thresholds[i] : threshold;
            if (env > limit && env > 0)
            {
                long reduced = limit + ((env - limit) * 100 / lastRatio);
                gain = reduced * 32768 / env;
            }

            for (int c = 0; c < channels.Length; c++)
            {
                y[c][i] = (int)((((long)channels[c][i] * gain) >> 15) * lastMakeup >> 15);   // in 64 bits: with make-up above 6 dB a loud sample overflowed 32 bits (a click)
            }
        }

        return y;
    }

    // whether a knee curve leaves 0 dB anywhere (a curve that stays at 0 is the hard knee of the plain compressor, as knee 0 dB)
    private static bool KneeRises(double[]? knee)
    {
        if (knee is null) return false;
        foreach (double v in knee)
        {
            if (Math.Round(v * 100) > 0) return true;
        }

        return false;
    }

    /// <summary>The gain reduction in dB of the reduction db for a level over the threshold (dB), the ratio and a soft knee of a width in dB.</summary>
    /// <param name="over">The level minus the threshold, in dB.</param>
    /// <param name="ratio">The ratio, 1 or more.</param>
    /// <param name="knee">The width of the knee in dB (0: hard).</param>
    /// <returns>The reduction in dB, 0 or more.</returns>
    internal static double ReductionDb(double over, double ratio, double knee)
    {
        // one knee law for both compressors: the curve of compressor 2.0 with the threshold at 0, seen as a reduction
        return -CompressorTwo.Curve(over, 0, ratio, knee, false, 0);
    }

    /// <summary>The step of a one-pole follower with a time constant in ms: 1 - e^(-1 / (ms x rate / 1000)) (reduction db and a knee; mode nectar has its
    /// own smoothing in CompressorNectar).</summary>
    /// <param name="ms">The time constant in ms.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The step.</returns>
    internal static double FollowCoefficient(double ms, int rate) => 1 - EngineMath.Exp(-1000 / (ms * rate));

    // the compressor with the detector, reduction, knee and mode options: a one-pole follower of the peak or of the power (attack and release as time
    // constants), the reduction in amplitude or in dB with a soft knee; mode nectar is the measured law of CompressorNectar
    private static int[][] CompressLaw(Func<string, int, int> p, int rate, int[]? key, int[]? thresholds, params int[][] channels)
    {
        bool nectar = p("mode", 0) == 1, db = p("reduction", 0) == 1;
        double[]? kneeCurve = currentCurves?.KneeDb;
        int kneeHundredths = kneeCurve is null ? p("knee", 0) : 0;
        double knee = Math.Clamp(kneeHundredths, 0, 2400) / 100.0;
        // a knee curve (dB) per sample, in the hundredths of the fixed value
        double KneeAt(int i) => kneeCurve is null ? knee : Math.Clamp((int)Math.Round(kneeCurve[Math.Min(i, kneeCurve.Length - 1)] * 100), 0, 2400) / 100.0;
        double thresholdDb = Math.Clamp(p("threshold", -1800), -6000, 0) / 100.0;
        double ratio = Math.Clamp(p("ratio", 400), 100, 2000) / 100.0;
        double attackMs = Math.Clamp(p("attack", 1000), 100, 50000) / 100.0, releaseMs = Math.Clamp(p("release", 12000), 500, 200000) / 100.0;
        double makeup = EngineMath.Exp10(Math.Clamp(p("makeup", 0), 0, 1200) / 2000.0);
        ThresholdMemo limits = new();
        int length = channels[0].Length;
        int[][] y = [.. channels.Select(_ => new int[length])];
        // curves on ratio, attack and release (ms) and makeup (dB): per sample, in the hundredths and clamps of the plain compressor (Compress)
        ModCurves? dyn = currentCurves;
        static int Hundredths(double[] curve, int i, int low, int high) => Math.Clamp((int)Math.Round(curve[Math.Min(i, curve.Length - 1)] * 100), low, high);
        Func<int, double> ratioAt = dyn?.Ratio is { } rc ? i => Hundredths(rc, i, 100, 2000) / 100.0 : _ => ratio;
        Func<int, double> attackAt = dyn?.AttackMs is { } ac ? i => Hundredths(ac, i, 100, 50000) / 100.0 : _ => attackMs;
        Func<int, double> releaseAt = dyn?.ReleaseMs is { } lc ? i => Hundredths(lc, i, 500, 200000) / 100.0 : _ => releaseMs;
        double[]? makeupCurve = dyn?.MakeupDb;
        int lastMakeup = int.MinValue;
        double makeupNow = makeup;
        double MakeupAt(int i)
        {
            if (makeupCurve is null) return makeup;
            int h = Hundredths(makeupCurve, i, 0, 1200);
            if (h != lastMakeup)
            {
                lastMakeup = h;
                makeupNow = EngineMath.Exp10(h / 2000.0);
            }

            return makeupNow;
        }

        if (nectar)
        {
            // the law of kit 38 (CompressorNectar): a short power detector, the threshold read 1.25 dB lower, a knee of 5.5 dB, the gain smoothed
            Func<int, double>[] detect = key is not null
                ? [i => i < key.Length ? key[i] : 0]
                : [.. channels.Select(channel => (Func<int, double>)(i => channel[i]))];
            double writtenDb = Math.Clamp(p("threshold", -1800), -6000, 0) / 100.0, ln10 = EngineMath.Log(10);
            Func<int, double> threshold = thresholds is null ? _ => writtenDb : i => 20 * EngineMath.Log(Math.Max(1, thresholds[i]) / 32768.0) / ln10;
            double kneeDb = kneeHundredths < 0 ? CompressorNectar.KneeDb : knee;
            double[] gains = CompressorNectar.Gains(
                detect, length, threshold, ratioAt, attackAt, releaseAt, kneeCurve is null ? _ => kneeDb : KneeAt, rate);
            for (int i = 0; i < length; i++)
            {
                double m = MakeupAt(i);
                for (int c = 0; c < channels.Length; c++) y[c][i] = (int)Math.Round(channels[c][i] * gains[i] * m);
            }

            return y;
        }

        double up = FollowCoefficient(attackMs, rate), down = FollowCoefficient(releaseMs, rate);
        double follow = 0, lastAttack = attackMs, lastRelease = releaseMs;
        for (int i = 0; i < length; i++)
        {
            double a = attackAt(i), r = releaseAt(i);
            if (a != lastAttack)
            {
                lastAttack = a;
                up = FollowCoefficient(a, rate);
            }

            if (r != lastRelease)
            {
                lastRelease = r;
                down = FollowCoefficient(r, rate);
            }

            double level = 0;
            if (key is not null) level = i < key.Length ? Math.Abs(key[i]) / 32768.0 : 0;
            else
            {
                foreach (int[] channel in channels) level = Math.Max(level, Math.Abs(channel[i]) / 32768.0);
            }

            follow += (level - follow) * (level > follow ? up : down);
            double gain = 1;
            double limitDb = thresholds is not null ? limits.Db(thresholds[i]) : thresholdDb;
            if (follow > 1e-12)
            {
                double levelDb = 20 * EngineMath.Log(follow) / EngineMath.LogOf10;
                double ratioNow = ratioAt(i);
                if (db) gain = EngineMath.Exp10(-ReductionDb(levelDb - limitDb, ratioNow, KneeAt(i)) / 20);
                else if (levelDb > limitDb)
                {
                    double env = follow, limit = limits.Linear(limitDb);
                    gain = (limit + ((env - limit) / ratioNow)) / env;
                }
            }

            double m = MakeupAt(i);
            for (int c = 0; c < channels.Length; c++) y[c][i] = (int)Math.Round(channels[c][i] * gain * m);
        }

        return y;
    }

    /// <summary>
    /// A look-ahead peak limiter over one or two channels (linked: one gain for both). The gain needed to keep each sample under the ceiling is released slowly, the minimum over the
    /// look-ahead window is taken and averaged over the window, and the signal is delayed by that window, so no sample passes the ceiling and the gain never jumps.
    /// </summary>
    private static int[][] Limit(Func<string, int, int> p, int rate, int[]? key, int[][] channels)
    {
        int length = channels[0].Length;
        int[][] y = [.. channels.Select(_ => new int[length])];
        LimiterGains(p, rate, length, i =>
        {
            if (key is not null) return key[i];
            long level = 0;
            foreach (int[] channel in channels) level = Math.Max(level, Math.Abs((long)channel[i]));
            return level;
        }, (k, gain) =>
        {
            for (int c = 0; c < channels.Length; c++) y[c][k] = (int)((long)channels[c][k] * gain >> 15);
        });
        return y;
    }

    // the limiter on a 16-bit take, read from the bytes and written into the bytes: no arrays of the song in between (MEM-3)
    // truePeak: the level is the true peak, rounded up to a whole step (the master with true-peak on)
    private static byte[] LimitTake(Func<string, int, int> p, Pcm16 input, int rate, bool stereo, bool truePeak = false)
    {
        byte[] take = stereo ? StereoWav.Header(input.Frames, rate) : Wav.Header(input.Frames, rate);
        Func<int, double>? peaks = truePeak ? FloatMaster.TruePeaks(stereo ? 2 : 1, (c, i) => i >= input.Frames ? 0 : c == 0 ? input.Left(i) : input.Right(i)) : null;
        LimiterGains(p, rate, input.Frames, i => peaks is null ? Math.Max(Math.Abs((int)input.Left(i)), stereo ? Math.Abs((int)input.Right(i)) : 0) : (long)Math.Ceiling(peaks(i)), (k, gain) =>
        {
            BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(44 + (k * (stereo ? 4 : 2))), FixedAudio.Clip(input.Left(k) * gain >> 15));
            if (stereo) BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(46 + (k * 4)), FixedAudio.Clip(input.Right(k) * gain >> 15));
        }, past: truePeak);
        return take;
    }

    // the Q15 gain of the 16-bit limiter for every frame, in order; the level of a frame is read before the frame a look-ahead earlier is written
    // past: levelAt also knows the frames after the end (the true peak rings a little into the silence)
    private static void LimiterGains(Func<string, int, int> p, int rate, int length, Func<int, long> levelAt, Action<int, long> write, bool past = false)
    {
        long ceiling = (long)FixedAudio.GainFromCentiDb(Math.Clamp(p("ceiling", -100), -2400, 0)) * 32767 >> 15;
        int look = Math.Max(1, Fine.Samples(Math.Clamp(p("lookahead", 500), 100, 2000), rate));
        int release = Math.Max(1, Fine.Samples(Math.Clamp(p("release", 10000), 1000, 100000), rate));
        // a release curve ("follows": "block"): read at the start of each block of 512 samples, in the units and clamp of the fixed value; after the take
        // the last block's value holds
        double[]? releaseCurve = currentCurves?.ReleaseMs is { Length: > 0 } rc && rc.Length >= length ? rc : null;
        LookAheadGain<long> gains = new(look);   // rings of the look-ahead, no arrays as long as the song (MEM-3)
        long previous = 32768;
        for (int i = 0; i < length + look; i++)
        {
            long level = i < length || past ? levelAt(i) : 0;
            long wanted = level > ceiling ? ceiling * 32768 / level : 32768;
            if (releaseCurve is not null && length > 0)
            {
                int at = Math.Min(i, length - 1);
                release = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(releaseCurve[at - (at % 512)] * 100), 1000, 100000), rate));
            }

            previous = wanted < previous ? wanted : Math.Min(wanted, previous + Math.Max(1, (32768 - previous) / release));
            long gain = gains.Next(previous);
            if (i >= look) write(i - look, gain);
        }
    }

    /// <summary>The look-ahead limiter on samples that may be over full scale (the normalize block with <c>limit on</c>).</summary>
    /// <param name="channels">One or two channels, linked.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="ceilingCentiDb">The ceiling in hundredths of a dB.</param>
    /// <param name="releaseMs">The release in ms.</param>
    /// <param name="lookaheadMs">The look-ahead in ms.</param>
    /// <returns>The limited channels.</returns>
    internal static int[][] LimitSamples(int[][] channels, int rate, int ceilingCentiDb, int releaseMs = 100, int lookaheadMs = 5)
    {
        int Settings(string name, int fallback) => name switch { "ceiling" => ceilingCentiDb, "release" => releaseMs * 100, "lookahead" => lookaheadMs * 100, _ => fallback };
        return Limit(Settings, rate, key: null, channels);
    }

    /// <summary>Limits a whole audio file (mono or stereo) to a ceiling in dB with the look-ahead limiter; used by the master block.</summary>
    internal static byte[] LimitAudio(byte[] audio, int ceilingCentiDb, int releaseMs = 100, int lookaheadMs = 5, bool truePeak = false)
    {
        int Settings(string name, int fallback) => name switch { "ceiling" => ceilingCentiDb, "release" => releaseMs * 100, "lookahead" => lookaheadMs * 100, _ => fallback };
        return LimitTake(Settings, Wav.Read(audio, mono: false), Wav.SampleRate(audio), ChannelAudio.IsStereo(audio), truePeak);
    }

    // the width of every sample in percent: a curve or a control (WidthControl); null for a fixed width
    private static double[]? Widths(string text, RenderRequest r, int rate, int length) => ControlBinding.Is(text)
        ? [.. Automation.CurveCenti(text, r.SamplesPerBar, rate, r.FirstBar, length, 0, 200).Select(v => v / 100.0)]
        : CurveReader.PerSample(text, r.SamplesPerBar, rate, r.FirstBar, length, 0, 200);

    /// <summary>Mid/side width: 100 percent leaves the image, 0 folds to mono, 200 doubles the side signal.</summary>
    private static (int[] Left, int[] Right) Width(Func<string, int, int> p, int[] left, int[] right)
    {
        int width = Math.Clamp(p("width", 10000), 0, 20000);
        int[] l = new int[left.Length];
        int[] r = new int[left.Length];
        for (int i = 0; i < left.Length; i++)
        {
            long mid = (left[i] + (long)right[i]) >> 1;
            long side = (left[i] - (long)right[i]) * width / 20000;
            l[i] = (int)(mid + side);
            r[i] = (int)(mid - side);
        }

        return (l, r);
    }

    /// <summary><see cref="Width"/> in double at the 16-bit scale: the same matrix, no rounding and no clip (ample 3, float takes). JS twin: clientside-width.mjs.</summary>
    private static (double[] Left, double[] Right) WidthD(Func<string, int, int> p, double[] left, double[] right)
    {
        int width = Math.Clamp(p("width", 10000), 0, 20000);
        double[] l = new double[left.Length];
        double[] r = new double[left.Length];
        for (int i = 0; i < left.Length; i++)
        {
            double mid = (left[i] + right[i]) / 2, side = (left[i] - right[i]) * width / 20000.0;
            l[i] = mid + side;
            r[i] = mid - side;
        }

        return (l, r);
    }

    /// <summary>The pan effect: a mono input becomes stereo with the equal-power table, a stereo input is balanced (the far channel gets quieter, the near one is left alone).</summary>
    private sealed class Panner : IBlockRenderer
    {
        public string BlockType => "pan";

        public string Id => "builtin.pan";

        public string Version => "3";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
        {
            byte[]? input = r.Inputs.GetValueOrDefault("in");
            string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            bool stereo = input is not null && ChannelAudio.IsStereo(input);
            if (Text("enabled") == "off" && input is not null)
            {
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", input)]);
            }

            if (FloatTake.Makes("pan", false, r.FloatMode)) return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([FloatPan(r, input, Text)]);

            // model mda-roundpan: the mda RoundPan (MdaRoundPan.cs) turns the sound round the listener; a mono input is played on both channels
            if (PanVersions.IsRoundPan(r.Block))
            {
                (float angle, float turn) = MdaRoundPanCore.KnobsOf(Text("angle"), Text("turn"));
                StereoBuffer channels;
                int roundRate = r.SampleRate;
                if (stereo)
                {
                    (channels, roundRate) = ChannelAudio.Decode(input!);
                }
                else
                {
                    short[] mono = input is not null ? Wav.Decode(input).Samples : new short[r.BarCount * r.SamplesPerBar];
                    channels = new StereoBuffer(mono, mono);
                }

                (short[] roundLeft, short[] roundRight) = MdaRoundPanCore.Render(angle, turn, roundRate, channels.Left, channels.Right);
                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer(roundLeft, roundRight), roundRate))]);
            }

            // the pan can be automated: auto(bar:pan, ...) gives one gain per sample for each side
            if (Automation.Is(Text("pan")))
            {
                IReadOnlyList<(long Sample, int Value)> points = Automation.ParseSamples(Text("pan"), r.SamplesPerBar, r.SampleRate, 100);
                int rate2 = r.SampleRate;
                StereoBuffer source;
                if (stereo)
                {
                    (source, rate2) = ChannelAudio.Decode(input!);
                }
                else
                {
                    short[] mono = input is not null ? Wav.Decode(input).Samples : new short[r.BarCount * r.SamplesPerBar];
                    source = new StereoBuffer(mono, mono);
                }

                int length = source.Left.Length;
                int Side(int v, bool leftSide)
                {
                    int at = Math.Clamp(v, -PanTable.Range * 100, PanTable.Range * 100);
                    int gain = leftSide ? PanTable.LeftGainCenti(at) : PanTable.RightGainCenti(at);
                    return stereo ? (int)Math.Min(32768, (long)gain * 32768 / (leftSide ? PanTable.LeftGain(0) : PanTable.RightGain(0))) : gain;
                }

                int[] leftCurve = Automation.CurveAt(points, r.FirstBar, r.SamplesPerBar, length, v => Side(v, true));
                int[] rightCurve = Automation.CurveAt(points, r.FirstBar, r.SamplesPerBar, length, v => Side(v, false));
                short[] left = new short[length], rightChannel = new short[length];
                for (int i = 0; i < length; i++)
                {
                    left[i] = FixedAudio.Clip(PanTable.Apply(source.Left[i], leftCurve[i]));
                    rightChannel[i] = FixedAudio.Clip(PanTable.Apply(source.Right[i], rightCurve[i]));
                }

                return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(new StereoBuffer(left, rightChannel), rate2))]);
            }

            int pan = Math.Clamp(Decibels.Hundredths(Text("pan"), 0), -(PanTable.Range * 100), (PanTable.Range * 100));   // hundredths
            StereoBuffer result;
            int rate = r.SampleRate;
            if (stereo)
            {
                (StereoBuffer channels, rate) = ChannelAudio.Decode(input!);
                int leftScale = (int)Math.Min(32768, (long)PanTable.LeftGainCenti(pan) * 32768 / PanTable.LeftGain(0));
                int rightScale = (int)Math.Min(32768, (long)PanTable.RightGainCenti(pan) * 32768 / PanTable.RightGain(0));
                result = new StereoBuffer([.. channels.Left.Select(v => FixedAudio.Clip(PanTable.Apply(v, leftScale)))], [.. channels.Right.Select(v => FixedAudio.Clip(PanTable.Apply(v, rightScale)))]);
            }
            else
            {
                short[] samples = input is not null ? Wav.Decode(input).Samples : new short[r.BarCount * r.SamplesPerBar];
                result = StereoBuffer.PanCenti(samples, pan);
            }

            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", StereoWav.Encode(result, rate))]);
        }

        // ample 3: the same gains (the Q15 tables) applied to float samples as x * gain / 32768, with no rounding and no clip
        private static RenderOutput FloatPan(RenderRequest r, byte[]? input, Func<string, string> text)
        {
            // read in place and written straight into the take: no arrays as long as the song (plan D step 10)
            FloatTake.FloatView? view = input is null ? null : new FloatTake.FloatView(input);
            bool stereo = view is { Stereo: true };
            int rate = view?.SampleRate ?? r.SampleRate;
            int length = view?.Frames ?? (r.BarCount * r.SamplesPerBar);
            float Left(int i) => view is { } v ? v.Left(i) : 0f;
            float Right(int i) => view is { } v ? v.Right(i) : 0f;   // a mono take gives its one channel on both sides
            byte[] panned = FloatTake.Header(length, true, rate);
            if (PanVersions.IsRoundPan(r.Block))
            {
                (float angle, float turn) = MdaRoundPanCore.KnobsOf(text("angle"), text("turn"));
                MdaRoundPanCore core = new(rate, angle, turn);
                for (int i = 0; i < length; i++)
                {
                    core.Step(Left(i), Right(i), out float stepLeft, out float stepRight);
                    FloatTake.Write(panned, i, 0, true, stepLeft);
                    FloatTake.Write(panned, i, 1, true, stepRight);
                }

                return new RenderOutput("out", panned);
            }

            int Side(int v, bool leftSide)
            {
                int at = Math.Clamp(v, -PanTable.Range * 100, PanTable.Range * 100);
                int gain = leftSide ? PanTable.LeftGainCenti(at) : PanTable.RightGainCenti(at);
                return stereo ? (int)Math.Min(32768, (long)gain * 32768 / (leftSide ? PanTable.LeftGain(0) : PanTable.RightGain(0))) : gain;
            }

            int[] leftCurve, rightCurve;
            if (Automation.Is(text("pan")))
            {
                IReadOnlyList<(long Sample, int Value)> points = Automation.ParseSamples(text("pan"), r.SamplesPerBar, r.SampleRate, 100);
                leftCurve = Automation.CurveAt(points, r.FirstBar, r.SamplesPerBar, length, v => Side(v, true));
                rightCurve = Automation.CurveAt(points, r.FirstBar, r.SamplesPerBar, length, v => Side(v, false));
            }
            else
            {
                int pan = Math.Clamp(Decibels.Hundredths(text("pan"), 0), -(PanTable.Range * 100), PanTable.Range * 100);
                leftCurve = [.. Enumerable.Repeat(Side(pan, true), length)];
                rightCurve = [.. Enumerable.Repeat(Side(pan, false), length)];
            }

            for (int i = 0; i < length; i++)
            {
                FloatTake.Write(panned, i, 0, true, (float)((double)Left(i) * leftCurve[i] / 32768.0));
                FloatTake.Write(panned, i, 1, true, (float)((double)Right(i) * rightCurve[i] / 32768.0));
            }

            return new RenderOutput("out", panned);
        }
    }

    /// <summary>A noise gate over one or two channels (linked): below the threshold the sound is faded out after the hold time, above it faded in.</summary>
    private static int[][] Gate(Func<string, int, int> p, int rate, int[]? key, int[][] channels)
    {
        long threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(p("threshold", -5000), -8000, 0)) * 32767 >> 15;
        int attack = Math.Max(1, Fine.Samples(Math.Clamp(p("attack", 500), 100, 20000), rate));
        int hold = Fine.Samples(Math.Clamp(p("hold", 8000), 0, 100000), rate);
        int release = Math.Max(1, Fine.Samples(Math.Clamp(p("release", 15000), 500, 200000), rate));
        int length = channels[0].Length;
        int[][] y = [.. channels.Select(_ => new int[length])];
        int fine = p("legacy", 0) == 1 ? 0 : 16;
        long volume = 0;
        long follow = 0;
        int open = 0;
        ModCurves? curves = currentCurves;
        for (int i = 0; i < length; i++)
        {
            if (curves is not null)
            {
                // curves step 8: the values of this sample (a curve holds until the next one is read)
                if (curves.ThresholdDb is not null)
                {
                    threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp((int)Math.Round(curves.ThresholdDb[i] * 100), -8000, 0)) * 32767 >> 15;
                }

                if (curves.AttackMs is not null)
                {
                    attack = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(curves.AttackMs[i] * 100), 100, 20000), rate));
                }

                if (curves.HoldMs is not null)
                {
                    hold = Fine.Samples(Math.Clamp((int)Math.Round(curves.HoldMs[i] * 100), 0, 100000), rate);
                }

                if (curves.ReleaseMs is not null)
                {
                    release = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(curves.ReleaseMs[i] * 100), 500, 200000), rate));
                }
            }

            long level = key?[i] ?? 0;
            if (key is null)
            {
                foreach (int[] channel in channels)
                {
                    level = Math.Max(level, Math.Abs((long)channel[i]));
                }
            }

            long raised = level << fine;
            follow = raised > follow ? raised : follow - (follow / Math.Max(1, release / 4));
            long env = follow >> fine;
            if (env > threshold)
            {
                open = hold;
            }
            else if (open > 0)
            {
                open--;
            }

            long target = (open > 0 || env > threshold ? 32768L : 0) << fine;
            volume += target > volume ? Math.Max(1, (target - volume) / attack) : (target - volume) / release;
            volume = Math.Clamp(volume, 0, 32768L << fine);
            long gain = volume >> fine;
            for (int c = 0; c < channels.Length; c++)
            {
                y[c][i] = (int)((long)channels[c][i] * gain >> 15);
            }
        }

        return y;
    }

    // the threshold of a compressor law in dB and as a level, worked out again only when the threshold changes (plan D step 10, the filter
    // memo): a threshold curve holds a value for many samples and a fixed one for all, while Log and Exp10 ran on every sample. The same
    // input gives the same double (EngineMath is deterministic), so the bytes are those of the work done every sample; the key is the
    // threshold sample, or the dB value by its bits
    private struct ThresholdMemo
    {
        private int intThreshold;
        private long doubleThreshold, linearOf;
        private bool hasInt, hasDouble, hasLinear;
        private double db, linear;

        public double Db(int threshold)
        {
            if (!hasInt || threshold != intThreshold)
            {
                hasInt = true;
                intThreshold = threshold;
                db = 20 * EngineMath.Log(Math.Max(1, threshold) / 32768.0) / EngineMath.LogOf10;
            }

            return db;
        }

        public double Db(double threshold)
        {
            long bits = BitConverter.DoubleToInt64Bits(threshold);
            if (!hasDouble || bits != doubleThreshold)
            {
                hasDouble = true;
                doubleThreshold = bits;
                db = 20 * EngineMath.Log(Math.Max(1, threshold) / 32768.0) / EngineMath.LogOf10;
            }

            return db;
        }

        public double Linear(double limitDb)
        {
            long bits = BitConverter.DoubleToInt64Bits(limitDb);
            if (!hasLinear || bits != linearOf)
            {
                hasLinear = true;
                linearOf = bits;
                linear = EngineMath.Exp10(limitDb / 20);
            }

            return linear;
        }
    }

    /// <summary><see cref="Compress"/> in double at the 16-bit scale (ample 3): the follower, gain and make-up without integer steps.</summary>
    private static double[][] CompressD(Func<string, int, int> p, int rate, double[]? key, double[]? thresholds, double[][] channels)
    {
        if (p("mode", 0) == 1 || p("reduction", 0) == 1 || p("knee", 0) > 0 || KneeRises(currentCurves?.KneeDb))
        {
            return CompressLawD(p, rate, key, thresholds, channels);
        }

        double threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(p("threshold", -1800), -6000, 0)) * 32767 >> 15;
        int ratio = Math.Clamp(p("ratio", 400), 100, 2000);   // hundredths
        int attack = Math.Max(1, Fine.Samples(Math.Clamp(p("attack", 1000), 100, 50000), rate));
        int release = Math.Max(1, Fine.Samples(Math.Clamp(p("release", 12000), 500, 200000), rate));
        int makeup = Db(p, "makeup", 0, 0, 12);
        int length = channels[0].Length;
        double[][] y = [.. channels.Select(_ => new double[length])];
        double follow = 0;
        ModCurves? dyn = currentCurves;
        int lastRatio = ratio, lastAttack = attack, lastRelease = release;
        double lastMakeup = makeup / 32768.0;
        for (int i = 0; i < length; i++)
        {
            if (dyn is not null)
            {
                if (dyn.Ratio is not null)
                {
                    lastRatio = Math.Clamp((int)Math.Round(dyn.Ratio[i] * 100), 100, 2000);
                }

                if (dyn.AttackMs is not null)
                {
                    lastAttack = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(dyn.AttackMs[i] * 100), 100, 50000), rate));
                }

                if (dyn.ReleaseMs is not null)
                {
                    lastRelease = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(dyn.ReleaseMs[i] * 100), 500, 200000), rate));
                }

                if (dyn.MakeupDb is not null)
                {
                    lastMakeup = FixedAudio.GainFromCentiDb(Math.Clamp((int)Math.Round(dyn.MakeupDb[i] * 100), 0, 1200)) / 32768.0;
                }
            }

            double level = 0;
            if (key is not null)
            {
                level = i < key.Length ? key[i] : 0;
            }
            else
            {
                foreach (double[] channel in channels)
                {
                    level = Math.Max(level, Math.Abs(channel[i]));
                }
            }

            follow += (level - follow) / (level > follow ? lastAttack : lastRelease);
            double env = follow;
            double gain = 1;
            double limit = thresholds is not null ? thresholds[i] : threshold;
            if (env > limit && env > 0)
            {
                double reduced = limit + ((env - limit) * 100.0 / lastRatio);
                gain = reduced / env;
            }

            for (int c = 0; c < channels.Length; c++)
            {
                y[c][i] = channels[c][i] * gain * lastMakeup;
            }
        }

        return y;
    }


    /// <summary><see cref="CompressLaw"/> in double (ample 3).</summary>
    private static double[][] CompressLawD(Func<string, int, int> p, int rate, double[]? key, double[]? thresholds, double[][] channels)
    {
        bool nectar = p("mode", 0) == 1, db = p("reduction", 0) == 1;
        double[]? kneeCurve = currentCurves?.KneeDb;
        int kneeHundredths = kneeCurve is null ? p("knee", 0) : 0;
        double knee = Math.Clamp(kneeHundredths, 0, 2400) / 100.0;
        // a knee curve (dB) per sample, in the hundredths of the fixed value
        double KneeAt(int i) => kneeCurve is null ? knee : Math.Clamp((int)Math.Round(kneeCurve[Math.Min(i, kneeCurve.Length - 1)] * 100), 0, 2400) / 100.0;
        double thresholdDb = Math.Clamp(p("threshold", -1800), -6000, 0) / 100.0;
        double ratio = Math.Clamp(p("ratio", 400), 100, 2000) / 100.0;
        double attackMs = Math.Clamp(p("attack", 1000), 100, 50000) / 100.0, releaseMs = Math.Clamp(p("release", 12000), 500, 200000) / 100.0;
        double makeup = EngineMath.Exp10(Math.Clamp(p("makeup", 0), 0, 1200) / 2000.0);
        ThresholdMemo limits = new();
        int length = channels[0].Length;
        double[][] y = [.. channels.Select(_ => new double[length])];
        // curves on ratio, attack and release (ms) and makeup (dB): per sample, in the hundredths and clamps of the plain compressor (Compress)
        ModCurves? dyn = currentCurves;
        static int Hundredths(double[] curve, int i, int low, int high) => Math.Clamp((int)Math.Round(curve[Math.Min(i, curve.Length - 1)] * 100), low, high);
        Func<int, double> ratioAt = dyn?.Ratio is { } rc ? i => Hundredths(rc, i, 100, 2000) / 100.0 : _ => ratio;
        Func<int, double> attackAt = dyn?.AttackMs is { } ac ? i => Hundredths(ac, i, 100, 50000) / 100.0 : _ => attackMs;
        Func<int, double> releaseAt = dyn?.ReleaseMs is { } lc ? i => Hundredths(lc, i, 500, 200000) / 100.0 : _ => releaseMs;
        double[]? makeupCurve = dyn?.MakeupDb;
        int lastMakeup = int.MinValue;
        double makeupNow = makeup;
        double MakeupAt(int i)
        {
            if (makeupCurve is null) return makeup;
            int h = Hundredths(makeupCurve, i, 0, 1200);
            if (h != lastMakeup)
            {
                lastMakeup = h;
                makeupNow = EngineMath.Exp10(h / 2000.0);
            }

            return makeupNow;
        }

        if (nectar)
        {
            // the law of kit 38 (CompressorNectar): a short power detector, the threshold read 1.25 dB lower, a knee of 5.5 dB, the gain smoothed
            Func<int, double>[] detect = key is not null
                ? [i => i < key.Length ? key[i] : 0]
                : [.. channels.Select(channel => (Func<int, double>)(i => channel[i]))];
            double writtenDb = Math.Clamp(p("threshold", -1800), -6000, 0) / 100.0, ln10 = EngineMath.Log(10);
            Func<int, double> threshold = thresholds is null ? _ => writtenDb : i => 20 * EngineMath.Log(Math.Max(1, thresholds[i]) / 32768.0) / ln10;
            double kneeDb = kneeHundredths < 0 ? CompressorNectar.KneeDb : knee;
            double[] gains = CompressorNectar.Gains(
                detect, length, threshold, ratioAt, attackAt, releaseAt, kneeCurve is null ? _ => kneeDb : KneeAt, rate);
            for (int i = 0; i < length; i++)
            {
                double m = MakeupAt(i);
                for (int c = 0; c < channels.Length; c++) y[c][i] = channels[c][i] * gains[i] * m;
            }

            return y;
        }

        double up = FollowCoefficient(attackMs, rate), down = FollowCoefficient(releaseMs, rate);
        double follow = 0, lastAttack = attackMs, lastRelease = releaseMs;
        for (int i = 0; i < length; i++)
        {
            double a = attackAt(i), r = releaseAt(i);
            if (a != lastAttack)
            {
                lastAttack = a;
                up = FollowCoefficient(a, rate);
            }

            if (r != lastRelease)
            {
                lastRelease = r;
                down = FollowCoefficient(r, rate);
            }

            double level = 0;
            if (key is not null) level = i < key.Length ? Math.Abs(key[i]) / 32768.0 : 0;
            else
            {
                foreach (double[] channel in channels) level = Math.Max(level, Math.Abs(channel[i]) / 32768.0);
            }

            follow += (level - follow) * (level > follow ? up : down);
            double gain = 1;
            double limitDb = thresholds is not null ? limits.Db(thresholds[i]) : thresholdDb;
            if (follow > 1e-12)
            {
                double levelDb = 20 * EngineMath.Log(follow) / EngineMath.LogOf10;
                double ratioNow = ratioAt(i);
                if (db) gain = EngineMath.Exp10(-ReductionDb(levelDb - limitDb, ratioNow, KneeAt(i)) / 20);
                else if (levelDb > limitDb)
                {
                    double env = follow, limit = limits.Linear(limitDb);
                    gain = (limit + ((env - limit) / ratioNow)) / env;
                }
            }

            double m = MakeupAt(i);
            for (int c = 0; c < channels.Length; c++) y[c][i] = channels[c][i] * gain * m;
        }

        return y;
    }

    /// <summary><see cref="Eq"/> in double (ample 3): the two one-pole splits and the three band gains, nothing rounded.</summary>
    private static double[] EqD(Func<string, int, int> p, double[] x, int rate)
    {
        double low = Db(p, "low", 0, -12, 12) / 32768.0, mid = Db(p, "mid", 0, -12, 12) / 32768.0, high = Db(p, "high", 0, -12, 12) / 32768.0;
        int lowHz = Math.Clamp(p("low_hz", 25000), 4000, 200000), highHz = Math.Clamp(p("high_hz", 300000), 100000, 1200000);
        if (lowHz > highHz) (lowHz, highHz) = (highHz, lowHz);
        double[] a = OnePoleD(x, CutoffCoefficientCenti(lowHz, rate)), b = OnePoleD(x, CutoffCoefficientCenti(highHz, rate)), y = new double[x.Length];
        for (int i = 0; i < x.Length; i++) y[i] = (a[i] * low) + ((b[i] - a[i]) * mid) + ((x[i] - b[i]) * high);
        return y;
    }

    /// <summary><see cref="EqCurved"/> in double (ample 3).</summary>
    private static double[] EqCurvedD(double[] x, int rate, EqSettings s)
    {
        static int Centi(double[]? curve, int i, int fixedValue) => curve is null ? fixedValue : (int)Math.Round(curve[Math.Min(i, curve.Length - 1)] * 100);
        double[] y = new double[x.Length];
        double lowState = 0, highState = 0, kLow = 0, kHigh = 0;
        for (int i = 0; i < x.Length; i++)
        {
            if (i % EqCurveBlock == 0)
            {
                int lowHz = Math.Clamp(Centi(s.LowHz, i, s.FixedLowHz), 4000, 200000), highHz = Math.Clamp(Centi(s.HighHz, i, s.FixedHighHz), 100000, 1200000);
                if (lowHz > highHz) (lowHz, highHz) = (highHz, lowHz);
                kLow = CutoffCoefficientCenti(lowHz, rate) / 32768.0;
                kHigh = CutoffCoefficientCenti(highHz, rate) / 32768.0;
            }

            lowState = Vanishing.Settled(lowState + (kLow * (x[i] - lowState)));
            highState = Vanishing.Settled(highState + (kHigh * (x[i] - highState)));
            double low = FixedAudio.GainFromCentiDb(Math.Clamp(Centi(s.Low, i, s.FixedLow), -1200, 1200)) / 32768.0;
            double mid = FixedAudio.GainFromCentiDb(Math.Clamp(Centi(s.Mid, i, s.FixedMid), -1200, 1200)) / 32768.0;
            double high = FixedAudio.GainFromCentiDb(Math.Clamp(Centi(s.High, i, s.FixedHigh), -1200, 1200)) / 32768.0;
            y[i] = (lowState * low) + ((highState - lowState) * mid) + ((x[i] - highState) * high);
        }

        return y;
    }

    /// <summary>
    /// The bitcrusher in double at the 16-bit scale (ample 3): the sample held every hold samples is cut down to the grid of its bits (its own sound, the floor of
    /// <see cref="Crush"/>), with no other 16-bit step and no clip; bits and hold may follow curves (<see cref="CrushCurved"/>).
    /// </summary>
    private static double[] CrushD(Func<string, int, int> p, double[] x, double[]? bitsCurve, double[]? holdCurve)
    {
        int fixedBits = Math.Clamp(p("bits", 8), 2, 16), fixedHold = Math.Clamp(p("downsample", 1), 1, 64), mix = Math.Clamp(p("mix", 10000), 0, 10000);
        double[] y = new double[x.Length];
        double held = 0;
        int count = 0;
        for (int i = 0; i < x.Length; i++)
        {
            int bits = bitsCurve is null ? fixedBits : Math.Clamp((int)Math.Round(bitsCurve[Math.Min(i, bitsCurve.Length - 1)], MidpointRounding.AwayFromZero), 2, 16);
            int hold = holdCurve is null ? fixedHold : Math.Clamp((int)Math.Round(holdCurve[Math.Min(i, holdCurve.Length - 1)], MidpointRounding.AwayFromZero), 1, 64);
            if (count == 0)
            {
                double grid = 1 << (16 - bits);
                held = Math.Floor(x[i] / grid) * grid;
            }

            if (++count >= hold) count = 0;
            y[i] = (x[i] * (10000 - mix) / 10000.0) + (held * mix / 10000.0);
        }

        return y;
    }

    /// <summary><see cref="Gate"/> in double at the 16-bit scale: the same follower, hold and attack/release, the gain not stepped to integers (ample 3).</summary>
    private static double[][] GateD(Func<string, int, int> p, int rate, double[]? key, double[][] channels)
    {
        double Level(int centi) => (long)FixedAudio.GainFromCentiDb(centi) * 32767 >> 15;
        double threshold = Level(Math.Clamp(p("threshold", -5000), -8000, 0));
        int attack = Math.Max(1, Fine.Samples(Math.Clamp(p("attack", 500), 100, 20000), rate));
        int hold = Fine.Samples(Math.Clamp(p("hold", 8000), 0, 100000), rate);
        int release = Math.Max(1, Fine.Samples(Math.Clamp(p("release", 15000), 500, 200000), rate));
        int length = channels[0].Length;
        double[][] y = [.. channels.Select(_ => new double[length])];
        double volume = 0, follow = 0, smallest = 1.0 / (32768.0 * 65536.0);
        int open = 0;
        ModCurves? curves = currentCurves;
        for (int i = 0; i < length; i++)
        {
            if (curves is not null)
            {
                if (curves.ThresholdDb is not null) threshold = Level(Math.Clamp((int)Math.Round(curves.ThresholdDb[i] * 100), -8000, 0));
                if (curves.AttackMs is not null) attack = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(curves.AttackMs[i] * 100), 100, 20000), rate));
                if (curves.HoldMs is not null) hold = Fine.Samples(Math.Clamp((int)Math.Round(curves.HoldMs[i] * 100), 0, 100000), rate);
                if (curves.ReleaseMs is not null) release = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(curves.ReleaseMs[i] * 100), 500, 200000), rate));
            }

            double level = key?[i] ?? 0;
            if (key is null) foreach (double[] channel in channels) level = Math.Max(level, Math.Abs(channel[i]));
            follow = level > follow ? level : follow - (follow / Math.Max(1, release / 4));
            if (follow > threshold) open = hold;
            else if (open > 0) open--;
            double target = open > 0 || follow > threshold ? 1.0 : 0.0;
            volume += target > volume ? Math.Max(smallest, (target - volume) / attack) : (target - volume) / release;
            volume = Math.Clamp(volume, 0, 1);
            for (int c = 0; c < channels.Length; c++) y[c][i] = channels[c][i] * volume;
        }

        return y;
    }

    /// <summary><see cref="Limit"/> in double at the 16-bit scale: the same look-ahead minimum and running mean, the gain not stepped to integers (ample 3).</summary>
    private static double[][] LimitD(Func<string, int, int> p, int rate, double[]? key, double[][] channels)
    {
        int length = channels[0].Length;
        double[][] y = [.. channels.Select(_ => new double[length])];
        LimiterGainsD(p, rate, length, i =>
        {
            if (key is not null) return key[i];
            double level = 0;
            foreach (double[] channel in channels) level = Math.Max(level, Math.Abs(channel[i]));
            return level;
        }, (k, gain) =>
        {
            for (int c = 0; c < channels.Length; c++) y[c][k] = channels[c][k] * gain;
        });
        return y;
    }

    // LimitD on a float take, at the 16-bit scale: the samples go from the take into the take (MEM-3)
    private static byte[] LimitTakeD(Func<string, int, int> p, FloatTake.FloatView input)
    {
        bool stereo = input.Stereo;
        byte[] take = FloatTake.Header(input.Frames, stereo, input.SampleRate);
        LimiterGainsD(p, input.SampleRate, input.Frames, i =>
        {
            double left = Math.Max(0, Math.Abs(input.Left(i) * 32768.0));
            return stereo ? Math.Max(left, Math.Abs(input.Right(i) * 32768.0)) : left;
        }, (k, gain) =>
        {
            FloatTake.Write(take, k, 0, stereo, (float)(input.Left(k) * 32768.0 * gain / 32768.0));
            if (stereo) FloatTake.Write(take, k, 1, true, (float)(input.Right(k) * 32768.0 * gain / 32768.0));
        });
        return take;
    }

    // LimiterGains in double: the gain is not stepped to integers
    private static void LimiterGainsD(Func<string, int, int> p, int rate, int length, Func<int, double> levelAt, Action<int, double> write)
    {
        double ceiling = (long)FixedAudio.GainFromCentiDb(Math.Clamp(p("ceiling", -100), -2400, 0)) * 32767 >> 15;
        int look = Math.Max(1, Fine.Samples(Math.Clamp(p("lookahead", 500), 100, 2000), rate));
        int release = Math.Max(1, Fine.Samples(Math.Clamp(p("release", 10000), 1000, 100000), rate));
        double[]? releaseCurve = currentCurves?.ReleaseMs is { Length: > 0 } rc && rc.Length >= length ? rc : null;
        LookAheadGain<double> gains = new(look);
        double previous = 1, smallest = 1.0 / 32768.0;
        for (int i = 0; i < length + look; i++)
        {
            double level = i < length ? levelAt(i) : 0;
            double wanted = level > ceiling ? ceiling / level : 1;
            if (releaseCurve is not null && length > 0)
            {
                int at = Math.Min(i, length - 1);
                release = Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(releaseCurve[at - (at % 512)] * 100), 1000, 100000), rate));
            }

            previous = wanted < previous ? wanted : Math.Min(wanted, previous + Math.Max(smallest, (1 - previous) / release));
            double gain = gains.Next(previous);
            if (i >= look) write(i - look, gain);
        }
    }

    // the effects of this class with a float form on the whole take (ample 3); the key is the sound itself here, a keyed or sectioned block goes its own way
    private static readonly Dictionary<string, Func<Func<string, int, int>, int, double[]?, double[]?, double[][], double[][]>> FloatProcessors = new(StringComparer.Ordinal)
    {
        ["gate"] = (p, rate, key, _, channels) => GateD(p, rate, key, channels),
        ["limiter"] = (p, rate, key, _, channels) => LimitD(p, rate, key, channels),
        ["compressor"] = CompressD,
        ["distortion"] = (p, rate, _, _, channels) => [.. channels.Select(c => DistortionD(p, c, rate, null, null, null))],
        ["filter"] = (p, rate, _, _, channels) => [.. channels.Select(c => FilterD(p, c, rate))],
        ["delay"] = (p, rate, _, _, channels) => [.. channels.Select(c => DelayD(p, c, rate))],
        ["flanger"] = (p, rate, _, _, channels) => [.. channels.Select(c => ModDelayD(
            c, rate, 3, Math.Clamp(p("depth", 200), 100, 300), Math.Clamp(p("period", 200000), 10000, 1000000),
            Math.Clamp(p("feedback", 5000), 0, 9000), Math.Clamp(p("mix", 5000), 0, 10000)))],
        ["phaser"] = (p, rate, _, _, channels) => [.. channels.Select(c => PhaseD(p, c, rate))],
        ["reverb"] = (p, rate, _, _, channels) => [.. channels.Select((c, side) => ReverbD(p, c, rate, side == 1))],
        ["pitch"] = (p, rate, _, _, channels) => [.. channels.Select(c => TimeStretchD.PitchShift(c, p("semitones", 0), rate, p("method", TimeStretch.MethodWsola)))],
        ["stretch"] = (p, rate, _, _, channels) => [.. channels.Select(c => TimeStretchD.Speed(c, p("speed", 10000), rate))],
        ["chorus"] = (p, rate, _, _, channels) => [.. channels.Select((c, quarter) => ModDelayD(
            c, rate, 20, Math.Clamp(p("depth", 500), 100, 1500), Math.Clamp(p("period", 150000), 10000, 1000000), 0, Math.Clamp(p("mix", 5000), 0, 10000), quarter))],
    };

    /// <summary>
    /// The room of <see cref="Reverb"/> in double at the 16-bit scale (ample 3): the same combs, all-passes, spread and Q15 numbers (the feedback, the damping and the input
    /// gain are the same whole numbers, divided by 32768), but no value is rounded or shifted, so the tail of a quiet sound is kept. The twin is reverb-stream.mjs.
    /// </summary>
    private static double[] ReverbD(Func<string, int, int> p, double[] x, int rate, bool right)
    {
        int size = Math.Clamp(p("size", 5000), 100, 10000);
        int decay = Math.Clamp(p("decay", 6000), 0, 9500);
        int mix = Percent(p, "mix", 25);
        if (currentRoom is { } room && (room.First is not null || room.Second is not null))
        {
            return ReverbCurvedD(x, rate, right, room.First, room.Second, size, decay, mix);
        }

        ReverbLaneD lane = new(size, decay, mix, rate, right);
        double[] result = new double[x.Length];
        for (int i = 0; i < x.Length; i++) result[i] = lane.Step(x[i]);
        return result;
    }

    // the dry sound blended back into the wet one by a mix curve, written into the wet arrays (plan D step 10): each sample reads the dry and the wet value of
    // its own frame before it is written, so the sums are those of a new array; a wet array that is also another channel's or a dry array gets new arrays
    internal static double[][] BlendInPlace(double[][] dry, double[][] wet, int[] mix)
    {
        bool shared = false;
        for (int c = 0; c < wet.Length; c++)
        {
            for (int other = 0; other < wet.Length; other++) shared |= other != c && ReferenceEquals(wet[c], wet[other]);
            foreach (double[] source in dry) shared |= ReferenceEquals(wet[c], source);
        }

        double[][] into = shared ? [.. wet.Select(w => new double[w.Length])] : wet;
        for (int c = 0; c < wet.Length; c++)
        {
            double[] d = dry[c], w = wet[c], o = into[c];
            for (int k = 0; k < w.Length; k++) o[k] = (d[k] * (10000 - mix[k]) / 10000.0) + (w[k] * mix[k] / 10000.0);
        }

        return into;
    }

    // one side of the plain reverb in double, a sample at a time through every comb and all-pass in their order (plan D step 10): the same sums in the
    // same order as a pass per comb over the whole song did, without the arrays of the feed and the wet sound
    private sealed class ReverbLaneD
    {
        private const long DampingQ = 9830;
        private readonly double[][] combRings;
        private readonly double[][] passRings;
        private readonly int[] combAt;
        private readonly int[] passAt;
        private readonly double[] stores;
        private readonly double feedback;
        private readonly double gain;
        private readonly double damping;
        private readonly double lowCoefficient;
        private readonly int mix;
        private double low;

        public ReverbLaneD(int size, int decay, int mix, int rate, bool right)
        {
            long feedbackQ = 22938 + (9175L * decay / 9500);
            double g = feedbackQ / 32768.0;
            long gainQ = (long)Math.Round(32768 * Math.Sqrt(0.5 * (1 - (g * g)) / CombLengths.Length));
            feedback = feedbackQ / 32768.0;
            gain = gainQ / 32768.0;
            damping = DampingQ / 32768.0;
            lowCoefficient = CutoffCoefficient(160, rate) / 32768.0;
            this.mix = mix;
            int spread = right ? StereoSpread : 0;
            combRings = new double[CombLengths.Length][];
            passRings = new double[AllPassLengths.Length][];
            combAt = new int[CombLengths.Length];
            passAt = new int[AllPassLengths.Length];
            stores = new double[CombLengths.Length];
            for (int c = 0; c < combRings.Length; c++)
            {
                combRings[c] = new double[(int)Math.Max(1, (long)(CombLengths[c] + spread) * rate * (6000 + size) / (44100L * 11000))];
            }

            for (int a = 0; a < passRings.Length; a++) passRings[a] = new double[(int)Math.Max(1, (long)(AllPassLengths[a] + spread) * rate / 44100)];
        }

        public double Step(double x)
        {
            low = Vanishing.Settled(low + (lowCoefficient * (x - low)));
            double feed = (x - low) * gain, wet = 0;
            for (int c = 0; c < combRings.Length; c++)
            {
                double[] ring = combRings[c];
                int at = combAt[c];
                double delayed = ring[at];
                stores[c] = Vanishing.Settled((delayed * (1 - damping)) + (stores[c] * damping));
                ring[at] = feed + (stores[c] * feedback);
                wet += delayed;
                combAt[c] = at + 1 == ring.Length ? 0 : at + 1;
            }

            for (int a = 0; a < passRings.Length; a++)
            {
                double[] ring = passRings[a];
                int at = passAt[a];
                double delayed = ring[at], input = wet;
                wet = delayed - input;
                ring[at] = Vanishing.Settled(input + (delayed * 0.5));
                passAt[a] = at + 1 == ring.Length ? 0 : at + 1;
            }

            return x + (wet * mix / 10000.0);
        }
    }

    // ReverbCurved in double: the same size and decay curves, the same fade between two comb lengths (RoomFade), no rounding
    private static double[] ReverbCurvedD(double[] x, int rate, bool right, double[]? sizePercent, double[]? decayPercent, int fixedSize, int fixedDecay, int mix)
    {
        const long DampingQ = 9830;
        double damping = DampingQ / 32768.0;
        int spread = right ? StereoSpread : 0;
        double[][] rings = [.. CombLengths.Select(b => new double[(int)(((long)(b + spread) * rate * 16000 / (44100L * 11000)) + 3)])];
        double[] stores = new double[CombLengths.Length];
        double[][] passes = [.. AllPassLengths.Select(b => new double[Math.Max(1, (int)((long)(b + spread) * rate / 44100))])];
        int[] passAt = new int[AllPassLengths.Length];
        int[] taps = new int[CombLengths.Length], next = new int[CombLengths.Length];
        double lowCoefficient = CutoffCoefficient(160, rate) / 32768.0, low = 0, feedback = 0, gain = 0;
        int lastDecay = -1, fade = 0;
        long write = 0;
        double[] y = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            int size = sizePercent is null ? fixedSize : Math.Clamp((int)Math.Round(Read(sizePercent, i) * 100), 100, 10000);
            int decay = decayPercent is null ? fixedDecay : Math.Clamp((int)Math.Round(Read(decayPercent, i) * 100), 0, 9500);
            if (decay != lastDecay)
            {
                lastDecay = decay;
                long feedbackQ = 22938 + (9175L * decay / 9500);
                double g = feedbackQ / 32768.0;
                feedback = feedbackQ / 32768.0;
                gain = (long)Math.Round(32768 * Math.Sqrt(0.5 * (1 - (g * g)) / CombLengths.Length)) / 32768.0;
            }

            if (i % RoomFade == 0)
            {
                for (int k = 0; k < CombLengths.Length; k++)
                {
                    taps[k] = i == 0 ? CombLength(CombLengths[k] + spread, rate, size) : next[k];
                    next[k] = CombLength(CombLengths[k] + spread, rate, size);
                }

                fade = 0;
            }

            low = Vanishing.Settled(low + (lowCoefficient * (x[i] - low)));
            double feed = (x[i] - low) * gain, wet = 0;
            for (int k = 0; k < CombLengths.Length; k++)
            {
                double[] ring = rings[k];
                int n = ring.Length;
                double delayed = ring[(int)((write - taps[k] + n) % n)];
                if (next[k] != taps[k])
                {
                    double target = ring[(int)((write - next[k] + n) % n)];
                    delayed += (target - delayed) * fade / (double)RoomFade;
                }

                stores[k] = Vanishing.Settled((delayed * (1 - damping)) + (stores[k] * damping));
                ring[(int)(write % n)] = feed + (stores[k] * feedback);
                wet += delayed;
            }

            write++;
            fade++;
            for (int k = 0; k < passes.Length; k++)
            {
                double[] ring = passes[k];
                double delayed = ring[passAt[k]], input = wet;
                wet = delayed - input;
                ring[passAt[k]] = Vanishing.Settled(input + (delayed * 0.5));
                passAt[k] = passAt[k] + 1 == ring.Length ? 0 : passAt[k] + 1;
            }

            y[i] = x[i] + (wet * mix / 10000.0);
        }

        return y;
    }

    /// <summary>The delay in double at the 16-bit scale (ample 3): the same time, feedback and mix, no truncation of the echo.</summary>
    private static double[] DelayD(Func<string, int, int> p, double[] x, int rate)
    {
        int synced = p("time_samples", 0);
        int length = synced > 0 ? synced : Math.Max(1, Fine.Samples(Math.Clamp(p("time", 25000), 100, 200000), rate));
        int feedback = Math.Clamp(p("feedback", 3500), 0, 9000);
        int mix = Percent(p, "mix", 30);
        double[] y = new double[x.Length];
        if (currentRoom is { } room && (room.First is not null || room.Second is not null || room.Synced is not null))
        {
            double[] echo = new double[x.Length];
            bool moves = synced == 0 && Moves(room.First);
            double Between(double[] s, long at, long frac) => s[at] + (((at > 0 ? s[at - 1] : 0) - s[at]) * frac / 65536.0);
            for (int i = 0; i < x.Length; i++)
            {
                long q16 = synced > 0 ? room.Synced is null ? (long)synced << 16 : (long)(room.Synced.At(i) * 65536)
                    : DelayQ16(room.First is null ? p("time", 25000) : (int)Math.Round(Read(room.First, i) * 100), rate, moves);
                int feedbackNow = room.Second is null ? feedback : Math.Clamp((int)Math.Round(Read(room.Second, i) * 100), 0, 9000);
                long at = i - (q16 >> 16);
                if (at >= 0) echo[i] = Between(x, at, q16 & 0xFFFF) + (Between(echo, at, q16 & 0xFFFF) * feedbackNow / 10000.0);
                y[i] = x[i] + (echo[i] * mix / 10000.0);
            }

            return y;
        }

        DelayLaneD lane = new(Math.Min(length, Math.Max(1, x.Length)), feedback, mix);
        for (int i = 0; i < x.Length; i++) y[i] = lane.Step(x[i]);
        return y;
    }

    /// <summary><see cref="ModDelay"/> in double (ample 3): the same delay time and LFO, the interpolation and the mix without truncation.</summary>
    private static double[] ModDelayD(double[] x, int rate, int baseMs, int depthCentiMs, int periodCentiMs, int feedback, int mix, int quarter = 0)
    {
        int length = x.Length;
        int period = Math.Max(2, Fine.Samples(periodCentiMs, rate));
        ModCurves? curves = currentCurves;
        double cycles = quarter == 1 ? 0.25 : 0;
        long offset = (long)quarter * period / 4;
        long baseSamples = (long)baseMs * rate / 1000;
        long depth = Fine.Samples(depthCentiMs, rate);
        double[] w = new double[length], y = new double[length];
        for (int i = 0; i < length; i++)
        {
            int triangle;
            if (curves?.PeriodMs is { } periodCurve)
            {
                triangle = TriangleOfCycles(cycles);
                cycles += 1.0 / Math.Max(2, (int)Math.Floor(periodCurve[i] * rate / 1000));
            }
            else
            {
                triangle = Triangle(i + offset, period);
            }

            long depthNow = curves?.DepthMs is { } depthCurve ? (long)(depthCurve[i] * rate / 1000) : depth;
            int feedbackNow = curves?.FeedbackPercent is { } feedbackCurve ? Math.Clamp((int)Math.Round(feedbackCurve[i] * 100), 0, 9000) : feedback;
            long modulation = ((triangle - 16384L) * depthNow * 256) >> 14;
            long delayQ8 = Math.Max(2 * 256, (baseSamples * 256) + modulation);
            long position = ((long)i * 256) - delayQ8;
            double delayed = 0;
            if (position >= 0)
            {
                int index = (int)(position >> 8);
                int frac = (int)(position & 255);
                double[] source = feedback > 0 || curves?.FeedbackPercent is not null ? w : x;
                delayed = ((source[index] * (256 - frac)) + (source[Math.Min(index + 1, i)] * frac)) / 256.0;
            }

            w[i] = x[i] + (delayed * feedbackNow / 10000.0);
            y[i] = (x[i] * (10000 - mix) / 10000.0) + (delayed * mix / 10000.0);
        }

        return y;
    }

    /// <summary><see cref="Phase"/> in double (ample 3): the same Q15 all-pass coefficient, the stages kept as they are.</summary>
    private static double[] PhaseD(Func<string, int, int> p, double[] x, int rate)
    {
        int stages = Math.Clamp(p("stages", 4), 2, 8);
        int period = Math.Max(2, Fine.Samples(Math.Clamp(p("period", 250000), 10000, 1000000), rate));
        int mix = Math.Clamp(p("mix", 5000), 0, 10000);
        double[]? phaserPeriod = currentCurves?.PeriodMs;
        double phaserCycles = 0;
        double[] x1 = new double[stages], y1 = new double[stages], y = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            int triangle;
            if (phaserPeriod is not null)
            {
                triangle = TriangleOfCycles(phaserCycles);
                phaserCycles += 1.0 / Math.Max(2, (int)Math.Floor(phaserPeriod[i] * rate / 1000));
            }
            else
            {
                triangle = Triangle(i, period);
            }

            long a = 3277 + (triangle * 26000L >> 15);
            double v = x[i];
            for (int s = 0; s < stages; s++)
            {
                double o = (-a * v / 32768.0) + x1[s] + (a * y1[s] / 32768.0);
                x1[s] = v;
                y1[s] = o;
                v = o;
            }

            y[i] = (x[i] * (10000 - mix) / 10000.0) + (v * mix / 10000.0);
        }

        return y;
    }

    /// <summary>The plain 1.x filter (a fixed cutoff, no resonance) in double: the same Q15 coefficients, the state kept as it is (ample 3, no rounding).</summary>
    private static double[] FilterD(Func<string, int, int> p, double[] x, int rate)
    {
        int hz = Math.Clamp(p("cutoff", 100000), 2000, 2000000);
        if (p("type", 0) != 1)
        {
            double k = CutoffCoefficientCenti(PairCenti(hz, rate), rate) / 32768.0;
            return OnePoleSweepD(OnePoleSweepD(x, _ => k), _ => k);
        }

        long a = CutoffCoefficientCenti(HighPairCenti(hz), rate);
        return HighPassStepsD(HighPassStepsD(x, _ => a), _ => a);
    }

    private static double[] OnePoleSweepD(double[] x, Func<int, double> k)
    {
        double[] y = new double[x.Length];
        double state = 0;
        for (int i = 0; i < x.Length; i++)
        {
            state = Vanishing.Settled(state + (k(i) * (x[i] - state)));
            y[i] = state;
        }

        return y;
    }

    // HighPassStep in double: y = (g * (x - x1) + b * y1) / 32768 with g = (32768 + b) / 2 (an integer, as in the 16-bit path) and b = 32768 - a
    private static double[] HighPassStepsD(double[] x, Func<int, long> a)
    {
        double[] y = new double[x.Length];
        double previousIn = 0, previousOut = 0;
        for (int i = 0; i < x.Length; i++)
        {
            long b = 32768 - a(i), g = (32768 + b) >> 1;
            double o = Vanishing.Settled(((g * (x[i] - previousIn)) + (b * previousOut)) / 32768.0);
            previousIn = x[i];
            previousOut = o;
            y[i] = o;
        }

        return y;
    }

    /// <summary><see cref="FilterSweep"/> in double (ample 3): the same coefficient per cutoff, nothing rounded.</summary>
    private static double[] FilterSweepD(double[] x, int[] cutoffs, int rate, bool highpass)
    {
        long[] coefficients = new long[x.Length];
        long a = 0;
        int last = -1;
        for (int i = 0; i < x.Length; i++)
        {
            if (cutoffs[i] != last)
            {
                last = cutoffs[i];
                a = CutoffCoefficientCenti(highpass ? HighPairCenti(last) : PairCenti(last, rate), rate);
            }

            coefficients[i] = a;
        }

        return highpass
            ? HighPassStepsD(HighPassStepsD(x, i => coefficients[i]), i => coefficients[i])
            : OnePoleSweepD(OnePoleSweepD(x, i => coefficients[i] / 32768.0), i => coefficients[i] / 32768.0);
    }

    /// <summary>The one-pole low pass of <see cref="OnePole"/> in double: the same coefficient (Q15 value over 32768), the state kept as it is (ample 3, no rounding).</summary>
    private static double[] OnePoleD(double[] x, long a)
    {
        double[] y = new double[x.Length];
        double state = 0, k = a / 32768.0;
        for (int i = 0; i < x.Length; i++)
        {
            state = Vanishing.Settled(state + (k * (x[i] - state)));
            y[i] = state;
        }

        return y;
    }

    /// <summary><see cref="SplitCurved"/> in double.</summary>
    private static double[] SplitCurvedD(double[] x, double[] hzCurve, int rate)
    {
        double[] y = new double[x.Length];
        double state = 0, k = 0;
        for (int i = 0; i < x.Length; i++)
        {
            if (i % DeEssCurveBlock == 0)
            {
                int centi = (int)Math.Round(hzCurve[Math.Min(i, hzCurve.Length - 1)] * 100);
                k = CutoffCoefficientCenti(Math.Clamp(centi, 200000, Math.Max(2001, rate / 2 - 100) * 100), rate) / 32768.0;
            }

            state += k * (x[i] - state);
            y[i] = state;
        }

        return y;
    }

    /// <summary><see cref="DeEssCurved"/> in double, at the 16-bit scale: the envelope follower, the threshold and the gain without integer steps (ample 3).</summary>
    private static double[][] DeEssD(
        Func<string, int, int> p, int rate, double[]? hzCurve, double[][] channels, double[]? thresholdCurve = null, double[]? ratioCurve = null)
    {
        int hz = Math.Clamp(p("frequency", 600000), 200000, Math.Max(2001, rate / 2 - 100) * 100);
        double threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(p("threshold", -3000), -6000, 0)) * 32767 >> 15;
        int ratio = Math.Clamp(p("ratio", 400), 100, 2000);
        int length = channels[0].Length;
        double[][] low = hzCurve is null
            ? [.. channels.Select(c => OnePoleD(c, CutoffCoefficientCenti(hz, rate)))]
            : [.. channels.Select(c => SplitCurvedD(c, hzCurve, rate))];
        double[][] y = [.. channels.Select(_ => new double[length])];
        double follow = 0;
        int attack = Math.Max(1, rate / 2000), release = Math.Max(1, rate / 50);
        int lastCenti = int.MinValue;
        for (int i = 0; i < length; i++)
        {
            if (thresholdCurve is not null)
            {
                int centi = Math.Clamp((int)Math.Round(thresholdCurve[i] * 100), -6000, 0);
                if (centi != lastCenti)
                {
                    lastCenti = centi;
                    threshold = (long)FixedAudio.GainFromCentiDb(centi) * 32767 >> 15;
                }
            }

            if (ratioCurve is not null) ratio = Math.Clamp((int)Math.Round(ratioCurve[i] * 100), 100, 2000);
            double level = 0;
            for (int c = 0; c < channels.Length; c++) level = Math.Max(level, Math.Abs(channels[c][i] - low[c][i]));
            follow += (level - follow) / (level > follow ? attack : release);
            double gain = 1;
            if (follow > threshold && follow > 0) gain = (threshold + ((follow - threshold) * 100.0 / ratio)) / follow;
            for (int c = 0; c < channels.Length; c++) y[c][i] = low[c][i] + ((channels[c][i] - low[c][i]) * gain);
        }

        return y;
    }

    // ample 3: the three paths of the de-esser (mda model, curves, plain) on a float take
    private static RenderOutput FloatDeEsser(RenderRequest r, byte[] input, Func<string, int, int> number, Func<string, string> text)
    {
        if (text("model") == "mda")
        {
            (float[] fl, float[] fr, bool mdaStereo, int mdaRate) = FloatTake.Decode(input);
            if (DeEssCurveNames.Append("drive").Any(n => Automation.Is(text(n))))
            {
                throw new AmpleException("AMP5351", $"{r.Block.Name}: model mda takes fixed values (as the original's knobs): write a number, not a curve");
            }

            float[] l = fl, rt = mdaStereo ? fr : fl, y = new float[fl.Length];
            new MdaDeEss(Decibels.Hundredths(text("threshold"), -3000) / 100.0, Decibels.Hundredths(text("frequency"), 600000) / 100.0, Decibels.Hundredths(text("drive"), 0) / 100.0)
                .Process(l, rt, y, 0);
            return new RenderOutput("out", FloatTake.Encode(y, mdaStereo ? y : null, mdaRate));
        }

        (double[] sl, double[] sr, bool stereo, int rate) = FloatTake.DecodeScaled(input);
        double[][] source = stereo ? [sl, sr] : [sl];
        double[][] done;
        if (DeEssCurveNames.Any(n => Automation.Is(text(n)) && !Fades.Is(text(n))))
        {
            double[]? hz = CurveReader.PerSample(text("frequency"), r.SamplesPerBar, rate, r.FirstBar, sl.Length, 2000, 12000);
            double[]? threshold = CurveReader.PerSample(text("threshold"), r.SamplesPerBar, rate, r.FirstBar, sl.Length, -60, 0);
            double[]? ratio = CurveReader.PerSample(text("ratio"), r.SamplesPerBar, rate, r.FirstBar, sl.Length, 1, 20);
            done = DeEssD(number, rate, hz, source, threshold, ratio);
        }
        else
        {
            done = DeEssD(number, rate, null, source);
        }

        return new RenderOutput("out", FloatTake.EncodeScaled(done[0], stereo ? done[1] : null, rate));
    }

    /// <summary>A de-esser: the part of the sound above the frequency is compressed on its own (linked for stereo) and added back to the rest.</summary>
    private static int[][] DeEss(Func<string, int, int> p, int rate, params int[][] channels) => DeEssCurved(p, rate, null, channels);

    /// <summary>How many samples share one coefficient of the split when the frequency of the de-esser follows a curve (curves step 5).</summary>
    internal const int DeEssCurveBlock = 32;

    /// <summary>The de-esser, with the frequency of its split following a curve when one is given (curves step 5): the coefficient of the low pass is worked out
    /// again every <see cref="DeEssCurveBlock"/> samples and its state is kept. JavaScript twin: the curve of DeesserCore (web/lib/dynamics-core.mjs).</summary>
    private static int[][] DeEssCurved(
        Func<string, int, int> p, int rate, double[]? hzCurve, int[][] channels, double[]? thresholdCurve = null, double[]? ratioCurve = null)
    {
        int hz = Math.Clamp(p("frequency", 600000), 200000, Math.Max(2001, rate / 2 - 100) * 100);
        long threshold = (long)FixedAudio.GainFromCentiDb(Math.Clamp(p("threshold", -3000), -6000, 0)) * 32767 >> 15;
        int ratio = Math.Clamp(p("ratio", 400), 100, 2000);   // hundredths
        int length = channels[0].Length;
        int[][] low = hzCurve is null ? [.. channels.Select(c => LowPassAtCenti(c, hz, rate))] : [.. channels.Select(c => SplitCurved(c, hzCurve, rate))];
        int[][] y = [.. channels.Select(_ => new int[length])];
        int fine = p("legacy", 0) == 1 ? 0 : 16;
        long follow = 0;
        int attack = Math.Max(1, rate / 2000);
        int release = Math.Max(1, rate / 50);
        int lastCenti = int.MinValue;
        for (int i = 0; i < length; i++)
        {
            // threshold (dB) and ratio as curves, per sample, in the hundredths of the fixed values; the limit is worked out again only where it changes
            if (thresholdCurve is not null)
            {
                int centi = Math.Clamp((int)Math.Round(thresholdCurve[i] * 100), -6000, 0);
                if (centi != lastCenti)
                {
                    lastCenti = centi;
                    threshold = (long)FixedAudio.GainFromCentiDb(centi) * 32767 >> 15;
                }
            }

            if (ratioCurve is not null) ratio = Math.Clamp((int)Math.Round(ratioCurve[i] * 100), 100, 2000);
            long level = 0;
            for (int c = 0; c < channels.Length; c++)
            {
                level = Math.Max(level, Math.Abs((long)channels[c][i] - low[c][i]));
            }

            follow += ((level << fine) - follow) / ((level << fine) > follow ? attack : release);
            long env = follow >> fine;
            long gain = 32768;
            if (env > threshold && env > 0)
            {
                gain = (threshold + ((env - threshold) * 100 / ratio)) * 32768 / env;
            }

            for (int c = 0; c < channels.Length; c++)
            {
                long high = channels[c][i] - low[c][i];
                y[c][i] = (int)(low[c][i] + (high * gain >> 15));
            }
        }

        return y;
    }

    /// <summary>The triangle LFO (0 to 32767) at a sample, period in samples.</summary>
    /// <summary>The curves of the block being rendered (chorus, flanger, phaser): depth and period in ms per sample, or null.
    /// Set by the renderer around its process calls.</summary>
    [ThreadStatic]
    private static ModCurves? currentCurves;

    private sealed record ModCurves(
        double[]? DepthMs, double[]? PeriodMs, double[]? Ratio = null, double[]? AttackMs = null, double[]? ReleaseMs = null,
        double[]? MakeupDb = null, double[]? ThresholdDb = null, double[]? HoldMs = null, double[]? KneeDb = null, double[]? FeedbackPercent = null);

    // makes the curves of a chorus, flanger or phaser current for the process calls of one render, and clears them afterwards
    private static NoCurves UseModCurves(string blockType, Func<string, string> text, RenderRequest r, int rate, int length)
    {
        if (blockType == "compressor")
        {
            double[]? ratio = CurveReader.PerSample(text("ratio"), r.SamplesPerBar, rate, r.FirstBar, length, 1, 20);
            double[]? attack = CurveReader.PerSample(text("attack"), r.SamplesPerBar, rate, r.FirstBar, length, 1, 500);
            double[]? release = CurveReader.PerSample(text("release"), r.SamplesPerBar, rate, r.FirstBar, length, 5, 2000);
            double[]? makeup = CurveReader.PerSample(text("makeup"), r.SamplesPerBar, rate, r.FirstBar, length, 0, 12);
            double[]? knee = KneeCurve(text, r, rate, length);
            currentCurves = ratio is null && attack is null && release is null && makeup is null && knee is null
                ? null
                : new ModCurves(null, null, ratio, attack, release, makeup, KneeDb: knee);
            return NoCurves.Instance;
        }

        if (blockType == "limiter")
        {
            double[]? release = CurveReader.PerSample(text("release"), r.SamplesPerBar, rate, r.FirstBar, length, 10, 1000);
            currentCurves = release is null ? null : new ModCurves(null, null, ReleaseMs: release);
            return NoCurves.Instance;
        }

        if (blockType == "gate")
        {
            // curves step 8: threshold (dB), attack, hold and release (ms) per sample
            double[]? threshold = CurveReader.PerSample(text("threshold"), r.SamplesPerBar, rate, r.FirstBar, length, -80, 0);
            double[]? attack = CurveReader.PerSample(text("attack"), r.SamplesPerBar, rate, r.FirstBar, length, 1, 200);
            double[]? hold = CurveReader.PerSample(text("hold"), r.SamplesPerBar, rate, r.FirstBar, length, 0, 1000);
            double[]? release = CurveReader.PerSample(text("release"), r.SamplesPerBar, rate, r.FirstBar, length, 5, 2000);
            currentCurves = threshold is null && attack is null && hold is null && release is null ? null : new ModCurves(null, null, null, attack, release, null, threshold, hold);
            return NoCurves.Instance;
        }

        if (blockType is not ("chorus" or "flanger" or "phaser"))
        {
            return NoCurves.Instance;
        }

        (double Min, double Max) depthRange = blockType == "chorus" ? (1, 15) : (1, 3);
        double[]? depthMs = blockType == "phaser" ? null : CurveReader.PerSample(text("depth"), r.SamplesPerBar, rate, r.FirstBar, length, depthRange.Min, depthRange.Max);
        double[]? periodMs = CurveReader.PerSample(text("period"), r.SamplesPerBar, rate, r.FirstBar, length, 100, 10000);
        double[]? feedback = blockType == "flanger" ? CurveReader.PerSample(text("feedback"), r.SamplesPerBar, rate, r.FirstBar, length, 0, 90) : null;
        currentCurves = depthMs is null && periodMs is null && feedback is null ? null : new ModCurves(depthMs, periodMs, FeedbackPercent: feedback);
        return NoCurves.Instance;
    }

    // the knee of a compressor as a curve (dB per sample), or null
    private static double[]? KneeCurve(Func<string, string> text, RenderRequest r, int rate, int length) =>
        CurveReader.PerSample(text("knee"), r.SamplesPerBar, rate, r.FirstBar, length, 0, 24);

    private sealed class NoCurves : IDisposable
    {
        internal static readonly NoCurves Instance = new();

        public void Dispose() => currentCurves = null;
    }

    // the triangle (0..32767) of a phase in cycles
    internal static int TriangleOfCycles(double cycles)
    {
        double frac = cycles - Math.Floor(cycles);
        return (int)(frac < 0.5 ? frac * 2 * 32767 : (1 - frac) * 2 * 32767);
    }

    internal static int Triangle(long i, int period)
    {
        long phase = i % period;
        long half = Math.Max(1, period / 2);
        return (int)(phase < half ? phase * 32767 / half : (period - phase) * 32767 / half);
    }

    /// <summary>A modulated delay for chorus (no feedback) and flanger (feedback): the delay moves up and down with an integer triangle LFO, read with linear interpolation.</summary>
    private static int[] ModDelay(int[] x, int rate, int baseMs, int depthCentiMs, int periodCentiMs, int feedback, int mix, int quarter = 0)
    {
        int length = x.Length;
        int period = Math.Max(2, Fine.Samples(periodCentiMs, rate));
        ModCurves? curves = currentCurves;
        double cycles = quarter == 1 ? 0.25 : 0;   // with a curve on the period the triangle runs on a phase that adds up 1 / period per sample
        long offset = (long)quarter * period / 4;
        long baseSamples = (long)baseMs * rate / 1000;
        long depth = Fine.Samples(depthCentiMs, rate);
        int[] w = new int[length];
        int[] y = new int[length];
        for (int i = 0; i < length; i++)
        {
            int triangle;
            if (curves?.PeriodMs is { } periodCurve)
            {
                triangle = TriangleOfCycles(cycles);
                cycles += 1.0 / Math.Max(2, (int)Math.Floor(periodCurve[i] * rate / 1000));
            }
            else
            {
                triangle = Triangle(i + offset, period);
            }

            long depthNow = curves?.DepthMs is { } depthCurve ? (long)(depthCurve[i] * rate / 1000) : depth;
            int feedbackNow = curves?.FeedbackPercent is { } feedbackCurve ? Math.Clamp((int)Math.Round(feedbackCurve[i] * 100), 0, 9000) : feedback;
            long modulation = ((triangle - 16384L) * depthNow * 256) >> 14;
            long delayQ8 = Math.Max(2 * 256, (baseSamples * 256) + modulation);
            long position = ((long)i * 256) - delayQ8;
            long delayed = 0;
            if (position >= 0)
            {
                int index = (int)(position >> 8);
                int frac = (int)(position & 255);
                int[] source = feedback > 0 || curves?.FeedbackPercent is not null ? w : x;
                delayed = ((source[index] * (long)(256 - frac)) + (source[Math.Min(index + 1, i)] * (long)frac)) >> 8;
            }

            w[i] = (int)(x[i] + (delayed * feedbackNow / 10000));
            y[i] = (int)(((long)x[i] * (10000 - mix) / 10000) + (delayed * mix / 10000));
        }

        return y;
    }

    /// <summary>A phaser: a chain of first-order all-pass filters whose coefficient moves with the triangle LFO, mixed with the dry sound.</summary>
    private static int[] Phase(Func<string, int, int> p, int[] x, int rate)
    {
        int stages = Math.Clamp(p("stages", 4), 2, 8);
        int period = Math.Max(2, Fine.Samples(Math.Clamp(p("period", 250000), 10000, 1000000), rate));
        int mix = Math.Clamp(p("mix", 5000), 0, 10000);
        double[]? phaserPeriod = currentCurves?.PeriodMs;
        double phaserCycles = 0;
        long[] x1 = new long[stages];
        long[] y1 = new long[stages];
        int[] y = new int[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            int phaserTriangle;
            if (phaserPeriod is not null)
            {
                phaserTriangle = TriangleOfCycles(phaserCycles);
                phaserCycles += 1.0 / Math.Max(2, (int)Math.Floor(phaserPeriod[i] * rate / 1000));
            }
            else
            {
                phaserTriangle = Triangle(i, period);
            }

            long a = 3277 + (phaserTriangle * 26000L >> 15);
            long v = x[i];
            for (int s = 0; s < stages; s++)
            {
                long o = (-a * v >> 15) + x1[s] + (a * y1[s] >> 15);
                x1[s] = v;
                y1[s] = o;
                v = o;
            }

            y[i] = (int)(((long)x[i] * (10000 - mix) / 10000) + (v * mix / 10000));
        }

        return y;
    }

    /// <summary>A bit crusher: fewer bits and a held sample for several samples (sample-rate reduction).</summary>
    private static int[] Crush(Func<string, int, int> p, int[] x, int rate)
    {
        int bits = Math.Clamp(p("bits", 8), 2, 16);
        int hold = Math.Clamp(p("downsample", 1), 1, 64);
        int mix = Math.Clamp(p("mix", 10000), 0, 10000);
        int shift = 16 - bits;
        int[] y = new int[x.Length];
        int held = 0;
        for (int i = 0; i < x.Length; i++)
        {
            if (i % hold == 0)
            {
                held = (x[i] >> shift) << shift;
            }

            y[i] = (int)(((long)x[i] * (10000 - mix) / 10000) + ((long)held * mix / 10000));
        }

        return y;
    }

    /// <summary>
    /// The bitcrusher with bits or downsample per sample: a sample is held every hold samples (a counter that starts at the take's first sample, so a fixed hold gives
    /// the samples of <see cref="Crush"/>), kept to the bits of the sample where it is taken.
    /// </summary>
    private static int[] CrushCurved(Func<string, int, int> p, int[] x, double[]? bitsCurve, double[]? holdCurve)
    {
        int fixedBits = Math.Clamp(p("bits", 8), 2, 16);
        int fixedHold = Math.Clamp(p("downsample", 1), 1, 64);
        int mix = Math.Clamp(p("mix", 10000), 0, 10000);
        int[] y = new int[x.Length];
        int held = 0, count = 0;
        for (int i = 0; i < x.Length; i++)
        {
            int bits = bitsCurve is null ? fixedBits : Math.Clamp((int)Math.Round(bitsCurve[Math.Min(i, bitsCurve.Length - 1)], MidpointRounding.AwayFromZero), 2, 16);
            int hold = holdCurve is null ? fixedHold : Math.Clamp((int)Math.Round(holdCurve[Math.Min(i, holdCurve.Length - 1)], MidpointRounding.AwayFromZero), 1, 64);
            if (count == 0)
            {
                held = (x[i] >> (16 - bits)) << (16 - bits);
            }

            if (++count >= hold) count = 0;
            y[i] = (int)(((long)x[i] * (10000 - mix) / 10000) + ((long)held * mix / 10000));
        }

        return y;
    }

    /// <summary>The filter with a cutoff (Hz) per sample: two cascaded one-pole low-pass stages, or the input minus them for a high-pass.</summary>
    /// <summary>Cycles of the filter oscillator in one bar (4/4): 1/4 is four a bar, 1/8 eight, a t after it is a triplet; 0 is off.</summary>
    /// <summary>How many of a note value fit in a whole note (four beats): 1/8 is 8, 1/8t is 12. Times the beats of a bar over four, it is the number per bar.</summary>
    /// <summary>
    /// Whether a filter with these values takes the moving path (an automated cutoff, a wobble, a resonance, a band or notch, a slope above 12): the path that
    /// keeps a float take only after a float input in ample 3.
    /// </summary>
    /// <param name="text">The value of a parameter as written.</param>
    /// <returns>True for the moving path (a 2.0 filter always takes it: <see cref="FilterVersions.IsTwo"/>).</returns>
    public static bool FilterMoves(Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        double cycles = FilterLfoCycles(text("lfo_rate"));
        bool lfoOn = cycles > 0 && (Math.Clamp(Decibels.Hundredths(text("lfo_depth"), 0), 0, 800) > 0 || Automation.Is(text("lfo_depth")));
        bool resonanceAutomated = Automation.Is(text("resonance"));
        string resonanceText = text("resonance").Replace("%", string.Empty, StringComparison.Ordinal).Trim();
        double resonance = !resonanceAutomated && double.TryParse(resonanceText, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? Math.Clamp(value, 0, 100)
            : 0;
        return Automation.Is(text("cutoff")) || lfoOn || resonance > 0 || resonanceAutomated || text("type") is "bandpass" or "notch"
            || ResonantFilter.PassesOf(text("slope")) > 1;
    }

    internal static double FilterLfoCycles(string rate) => rate switch
    {
        "1/1" => 1,
        "1/2" => 2,
        "1/4" => 4,
        "1/8" => 8,
        "1/16" => 16,
        "1/32" => 32,
        "1/4t" => 6,
        "1/8t" => 12,
        "1/16t" => 24,
        _ => 0,
    };

    /// <summary>How many of the note value of a delay fit in a whole note: those of <see cref="FilterLfoCycles"/>, and the dotted ones (a d after it: one and a half times as long).</summary>
    /// <param name="note">The note value, without the word step.</param>
    /// <returns>The number, or 0 when it is no note value.</returns>
    internal static double DelayCycles(string note) => note switch
    {
        "1/2d" => 2 / 1.5,
        "1/4d" => 4 / 1.5,
        "1/8d" => 8 / 1.5,
        "1/16d" => 16 / 1.5,
        _ => FilterLfoCycles(note),
    };

    /// <summary>The <c>sync</c> of a delay: its note value, and whether it holds for a whole bar (<c>1/8 step</c>) in a song whose tempo changes.</summary>
    /// <param name="text">The value as written.</param>
    /// <returns>The note value without the word step, and the word.</returns>
    internal static (string Note, bool Step) DelaySync(string text)
    {
        string t = text.Trim();
        return t.EndsWith(" step", StringComparison.Ordinal) ? (t[..^5].TrimEnd(), true) : (t, false);
    }

    // the echo of a delay without sections in a song whose tempo changes, or null when its time is not a note value
    private static SyncedDelay? SyncedOf(string sync, RenderRequest r, int rate)
    {
        (string note, bool step) = DelaySync(sync);
        double cycles = DelayCycles(note);
        return r.Span is { } span && cycles > 0 ? new SyncedDelay(span.Clock, 4 / cycles, step, rate, double.PositiveInfinity) : null;
    }

    private static int[] FilterSweep(int[] x, int[] cutoffs, int rate, bool highpass, int fine)
    {
        int[] y = new int[x.Length];
        long first = 0, second = 0, inFirst = 0, inSecond = 0, a = 0;
        int last = -1;
        for (int i = 0; i < x.Length; i++)
        {
            if (cutoffs[i] != last)
            {
                last = cutoffs[i];
                a = CutoffCoefficientCenti(highpass ? HighPairCenti(last) : PairCenti(last, rate), rate);
            }

            if (highpass)
            {
                long stage = HighPassStep(x[i], a, ref inFirst, ref first, fine);
                y[i] = (int)HighPassStep(stage, a, ref inSecond, ref second, fine);
            }
            else
            {
                first += a * (((long)x[i] << fine) - first) >> 15;
                second += a * ((Rounded(first, fine) << fine) - second) >> 15;
                y[i] = (int)Rounded(second, fine);
            }
        }

        return y;
    }

    private static int[] Filter(Func<string, int, int> p, int[] x, int rate)
    {
        int hz = Math.Clamp(p("cutoff", 100000), 2000, 2000000);   // hundredths of a hertz
        int fine = p("fine", Rounding.Precise);
        if (p("type", 0) != 1)
        {
            return LowPass2At(x, hz, rate, fine);
        }

        long a = CutoffCoefficientCenti(HighPairCenti(hz), rate);
        int[] y = new int[x.Length];
        long inFirst = 0, first = 0, inSecond = 0, second = 0;
        for (int i = 0; i < x.Length; i++)
        {
            long stage = HighPassStep(x[i], a, ref inFirst, ref first, fine);
            y[i] = (int)HighPassStep(stage, a, ref inSecond, ref second, fine);
        }

        return y;
    }

    /// <summary>
    /// One step of a one-pole high pass, y = (1 + b) / 2 * (x - x1) + b * y1 with b = 1 - a (Q15): exactly 1 at the Nyquist, so the highs are not dulled
    /// (the input minus a low pass lost 1.5 dB near the top), and -3 dB at the frequency of <paramref name="a"/>.
    /// </summary>
    internal static long HighPassStep(long x, long a, ref long previousIn, ref long previousOut, int fine)
    {
        long b = 32768 - a, g = (32768 + b) >> 1;
        long y = ((g * ((x - previousIn) << fine)) + (b * previousOut)) >> 15;
        previousIn = x;
        previousOut = y;   // keeps the extra bits
        return Rounded(y, fine);
    }

    /// <summary>The cutoff of each of two one-pole high passes in a row, so the pair is about -3 dB at <paramref name="hz"/> (each stage sits lower, at 0.644 times).</summary>
    internal static int HighPairCutoff(int hz) => (int)Math.Max(1, (long)hz * 644 / 1000);

    /// <summary><see cref="PairCutoff"/> in hundredths of a hertz; a whole frequency gives the whole hertz it always gave.</summary>
    internal static int PairCenti(int centiHz, int sampleRate) => centiHz % 100 == 0
        ? PairCutoff(centiHz / 100, sampleRate) * 100
        : (int)Math.Min(((sampleRate / 2) - 1) * 100L, (long)centiHz * 1554 / 1000);

    /// <summary><see cref="HighPairCutoff"/> in hundredths of a hertz.</summary>
    internal static int HighPairCenti(int centiHz) => centiHz % 100 == 0 ? HighPairCutoff(centiHz / 100) * 100 : (int)Math.Max(100, (long)centiHz * 644 / 1000);

    /// <summary>A cutoff in hundredths of a hertz lifted by an oscillator.</summary>
    internal static int Swung(int centiHz, double factor) => centiHz % 100 == 0
        ? (int)Math.Clamp(centiHz / 100 * factor, 20, 20000) * 100
        : (int)Math.Clamp(centiHz * factor, 2000, 2000000);

    /// <summary>The chorus over one channel; the right channel (quarter 1) sweeps a quarter of a period ahead of the left, so a stereo sound gets width.</summary>
    private static int[] Chorus(Func<string, int, int> p, int[] x, int rate, int quarter) =>
        ModDelay(x, rate, 20, Math.Clamp(p("depth", 500), 100, 1500), Math.Clamp(p("period", 150000), 10000, 1000000),
            0, Math.Clamp(p("mix", 5000), 0, 10000), quarter);
}
