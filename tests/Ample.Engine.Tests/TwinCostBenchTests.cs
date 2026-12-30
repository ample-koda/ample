using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Mutable.Elements;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Core.Tests.Instruments;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// P0 of plan/pulse-live/PLAN.md: the cost of the C# live twins in CPU seconds per second of audio (one thread, Release), per block type and per voice, and of the
/// offline renderers of macro, modal, galactic and talkbox for comparison. Opt-in: set AMPLE_TWIN_BENCH=1 (and run with -c Release). AMPLE_TWIN_BENCH_OUT is the file
/// the table is appended to (tab separated), AMPLE_TWIN_BENCH_ONLY is a part of a row name to measure only some rows (effects, rooms, instruments, macro-twin, mda, macro, modal, galactic,
/// talkbox), AMPLE_TWIN_BENCH_TYPES a comma list of effect types for the effects row. Not a test of correctness: the only assertion is that the sound was
/// not silent. Rerun: plan/pulse-live/MEASUREMENTS.md.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class TwinCostBenchTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Seconds = 10, Runs = 7, WarmSeconds = 2;
    private static readonly int[] Rates = [44100, 48000];
    private static readonly int[] Buffers = [128, 480, 1024];
    private static readonly int[] HeldCounts = [1, 2, 4, 8, 16], HeldTwo = [1, 8], HeldMda = [1, 4, 8];

    /// <summary>A measurement of one or more groups (#2523: a benchmark, Skipped with the reason unless AMPLE_TWIN_BENCH=1 and the group is asked).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class TwinBenchFactAttribute(params string[] groups) : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (groups.Any(Wanted) ? null : "a measurement: set AMPLE_TWIN_BENCH=1 (and AMPLE_TWIN_BENCH_ONLY to one of " + string.Join(", ", groups) + ") to run it");
            set => base.Skip = value;
        }
    }

    private static bool Wanted(string group) =>
        Environment.GetEnvironmentVariable("AMPLE_TWIN_BENCH") == "1"
        && (Environment.GetEnvironmentVariable("AMPLE_TWIN_BENCH_ONLY") is not { Length: > 0 } only || only.Split(',').Contains(group));

    private void Row(string group, string name, string config, double[] secondsPerSecond, double? p99Share, double bytesPerSecond, string note = "")
    {
        double[] sorted = [.. secondsPerSecond.Order()];
        double median = sorted[sorted.Length / 2];
        string line = string.Join('\t', group, name, config, F(median), F(sorted[0]), F(sorted[^1]), p99Share is { } p ? F(p) : "-", bytesPerSecond.ToString("0", CultureInfo.InvariantCulture), note);
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("AMPLE_TWIN_BENCH_OUT") is { Length: > 0 } path) File.AppendAllText(path, line + Environment.NewLine);
    }

    private static string F(double x) => x.ToString("0.00000", CultureInfo.InvariantCulture);

    // a stereo test signal: two sines and a little noise, loud enough to open gates and compressors
    private static int[] Signal(int rate, int frames)
    {
        int[] x = new int[frames * 2];
        Random random = new(5);
        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)rate;
            double v = (6000 * Math.Sin(2 * Math.PI * 220 * t)) + (3000 * Math.Sin(2 * Math.PI * 1330 * t)) + random.Next(-1500, 1500);
            x[2 * i] = (int)v;
            x[(2 * i) + 1] = (int)(v * 0.8);
        }

        return x;
    }

    [TwinBenchFact("effects")]
    [Trait("Category", "Benchmark")]
    public void Effect_twins_with_the_defaults_of_their_template()
    {
        string[] only = Environment.GetEnvironmentVariable("AMPLE_TWIN_BENCH_TYPES")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
        foreach (string type in StreamingEffects.Types.Order(StringComparer.Ordinal))
        {
            if (only.Length > 0 && !only.Contains(type)) continue;   // AMPLE_TWIN_BENCH_TYPES: some effect types only
            Dictionary<string, string> defaults = EngineRig.Spec.Templates.TryGetValue(type, out TemplateSpec? t) ? new(t.Parameters) : [];
            foreach (int rate in Rates)
            {
                foreach (int buffer in Buffers)
                {
                    IStreamingEffect? probe = Make(type, defaults, rate);
                    if (probe is null)
                    {
                        if (buffer == Buffers[0]) Row("effect", type, $"{rate}", [0], null, 0, "no twin with the template defaults");
                        continue;
                    }

                    int[] input = Signal(rate, rate * Seconds);
                    (double[] per, double p99, double bytes) = Measure(() => Make(type, defaults, rate)!, input, rate, buffer);
                    Row("effect", type, $"{rate} Hz, buffer {buffer}", per, p99, bytes, probe.Exact ? "exact" : "approximate");
                }
            }
        }
    }

    [TwinBenchFact("mda-subsynth-oscillator")]
    [Trait("Category", "Benchmark")]
    public void Mda_subsynth_oscillator_twin_stereo()
    {
        // the oscillator type of mda-subsynth (a sine of every sample): the type the default row (distort) does not reach; found slow on 2026-12-13, see MdaSubSynthCore.SineOfFloat
        Dictionary<string, string> values = new(EngineRig.Spec.Templates["mda-subsynth"].Parameters)
        {
            ["type"] = "oscillator",
            ["level"] = "12 %",
            ["tune"] = "52 Hz",
            ["dry"] = "100 %",
            ["threshold"] = "-28 dB",
            ["release"] = "110 ms",
        };
        foreach (int rate in Rates)
        {
            int[] input = Signal(rate, rate * Seconds);
            (double[] per, double p99, double bytes) = Measure(() => Make("mda-subsynth", values, rate)!, input, rate, 480);
            Row("effect", "mda-subsynth oscillator", $"{rate} Hz, buffer 480, stereo", per, p99, bytes, "exact");
        }
    }

    [TwinBenchFact("mda-repsycho")]
    [Trait("Category", "Benchmark")]
    public void Mda_repsycho_twin_stereo()
    {
        Dictionary<string, string> values = new(EngineRig.Spec.Templates["pitch"].Parameters)
        {
            ["method"] = "repsycho",
            ["semitones"] = "-7.5",
            ["threshold"] = "-20 dB",
            ["hold"] = "40 ms",
            ["mix"] = "80 %",
        };
        foreach (int rate in Rates)
        {
            int[] input = Signal(rate, rate * Seconds);
            (double[] per, double p99, double bytes) = Measure(() => Make("pitch", values, rate)!, input, rate, 480);
            Row("effect", "mda-repsycho", $"{rate} Hz, buffer 480, stereo", per, p99, bytes, "exact");
        }
    }

    [TwinBenchFact("mda-deess")]
    [Trait("Category", "Benchmark")]
    public void Mda_de_ess_twin_stereo()
    {
        Dictionary<string, string> values = new(EngineRig.Spec.Templates["deesser"].Parameters) { ["model"] = "mda", ["threshold"] = "-40 dB", ["frequency"] = "5000 Hz", ["drive"] = "6 dB" };
        foreach (int rate in Rates)
        {
            int[] input = Signal(rate, rate * Seconds);
            (double[] per, double p99, double bytes) = Measure(() => Make("deesser", values, rate)!, input, rate, 480);
            Row("effect", "mda-deess", $"{rate} Hz, buffer 480, stereo", per, p99, bytes, "exact");
        }
    }

    [TwinBenchFact("talkbox-twin")]
    [Trait("Category", "Benchmark")]
    public void Talkbox_twin_stereo_measured_and_estimated()
    {
        Dictionary<string, string> values = new(EngineRig.Spec.Templates["talkbox"].Parameters);
        foreach (int rate in Rates)
        {
            int[] carrier = Signal(rate, rate * Seconds), voice = Signal(rate, rate * Seconds);
            for (int i = 0; i < voice.Length; i++) voice[i] = (int)(voice[i] * (0.5 + (0.5 * Math.Sin(i * 3.0 / rate))));   // a voice that moves
            foreach (bool estimate in new[] { false, true })
            {
                IKeyedStreamingEffect Make() => (IKeyedStreamingEffect)(estimate
                    ? StreamingEffects.Create("talkbox", n => values.GetValueOrDefault(n) ?? string.Empty, rate, 2, keyed: true, approximate: true)!
                    : StreamingEffects.TalkBoxMeasured(n => values.GetValueOrDefault(n) ?? string.Empty, rate, 2, 1.7f)!);
                List<double> per = [];
                long bytes = 0;
                int[] work = new int[480 * 2];
                for (int run = -1; run < Runs; run++)
                {
                    IKeyedStreamingEffect fx = Make();
                    long ticks = 0, allocated0 = GC.GetAllocatedBytesForCurrentThread();
                    int frames = run < 0 ? rate * WarmSeconds : carrier.Length / 2;
                    for (int at = 0; at + 480 <= frames; at += 480)
                    {
                        Array.Copy(carrier, at * 2, work, 0, 480 * 2);
                        long start = Stopwatch.GetTimestamp();
                        fx.Process(work, voice.AsSpan(at * 2, 480 * 2), 480, at);
                        ticks += Stopwatch.GetTimestamp() - start;
                    }

                    if (run < 0) continue;
                    per.Add(ticks / (double)Stopwatch.Frequency / (frames / (double)rate));
                    bytes = (GC.GetAllocatedBytesForCurrentThread() - allocated0) * rate / frames;
                }

                Row("effect", "talkbox-twin", $"{rate} Hz, buffer 480, stereo, {(estimate ? "level estimated" : "level measured")}", [.. per], null, bytes,
                    estimate ? "approximate" : "exact");
            }
        }
    }

    [TwinBenchFact("moving")]
    [Trait("Category", "Benchmark")]
    public void Effect_twins_with_a_value_that_stands_still_and_the_same_with_values_that_move()
    {
        (string Type, string Moving)[] rows =
        [
            ("vocoder", ""), ("vocoder", "low=auto(1:80, 5:900);shift=auto(1:-5, 5:5);mix=auto(1:20, 5:90)"),
            ("convolution", ""), ("convolution", "mix=auto(1:20, 5:80);level=auto(1:-16, 5:4)"),
            ("ringmod", ""), ("ringmod", "frequency=auto(1:80, 5:900)"),
            ("compressor", ""), ("compressor", "threshold=auto(1:-30, 5:-6);ratio=auto(1:2, 5:10);attack=auto(1:1, 5:60)"),
            ("reverb", ""), ("reverb", "size=auto(1:20, 5:90);mix=auto(1:10, 5:60)"),
            ("delay", ""), ("delay", "time=auto(1:120, 5:480);feedback=auto(1:10, 5:70)"),
            ("chorus", ""), ("chorus", "rate=auto(1:0.2, 5:4);depth=auto(1:2, 5:9)"),
            ("phaser", ""), ("phaser", "rate=auto(1:0.2, 5:4);feedback=auto(1:10, 5:70)"),
            ("distortion", ""), ("distortion", "drive=auto(1:0, 5:24);mix=auto(1:20, 5:90)"),
        ];
        const int Rate = 44100;
        StreamTiming timing = new(1, 2 * Rate, Rate, Rate, 4, 4, true, true);
        int[] input = Signal(Rate, Rate * Seconds), voice = Signal(Rate, Rate * Seconds);
        foreach ((string type, string moving) in rows)
        {
            Dictionary<string, string> values = new(EngineRig.Spec.Templates[type].Parameters);
            foreach (string v in moving.Split(';', StringSplitOptions.RemoveEmptyEntries)) values[v[..v.IndexOf('=')]] = v[(v.IndexOf('=') + 1)..];
            string Text(string name) => values.GetValueOrDefault(name) ?? string.Empty;
            double[] left = [.. Enumerable.Range(0, input.Length / 2).Select(i => (double)input[2 * i])];
            float[] single = [.. left.Select(v => (float)(v / 32768))];
            VocoderInput? measured = type == "vocoder" ? VocoderInput.Measure([single, single], [single, single], Rate, Text, 0, timing) : null;
            ConvolutionImpulse? impulse = type == "convolution"
                ? ConvolutionImpulse.Of([.. left.Take(Rate).Select((v, i) => v / 32768 * Math.Exp(-5.0 * i / Rate))], 0.3, 1, 0, SampleMath.Of(Text))
                : null;
            IStreamingEffect? New() => measured is not null ? StreamingEffects.Vocoder(Text, measured, 2, timing)
                : impulse is not null ? StreamingEffects.Convolution(Text, impulse, 2, timing, worker: false, anyBlock: true)
                : StreamingEffects.Create(type, Text, Rate, 2, timing: timing);
            string name = type + (moving.Length > 0 ? " moving" : " still");
            if (New() is null)
            {
                Row("effect", name, "44100 Hz, buffer 480, stereo", [0], null, 0, "no twin");
                continue;
            }

            List<double> per = [], shares = [];
            long bytes = 0;
            float[] work = new float[480 * 2], key = [.. voice.Select(v => v / 32768f)], sound = [.. input.Select(v => v / 32768f)];
            for (int run = -1; run < Runs; run++)
            {
                IFloatStreamingEffect fx = (IFloatStreamingEffect)New()!;
                long ticks = 0, allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int at = 0; at + 480 <= sound.Length / 2; at += 480)
                {
                    sound.AsSpan(at * 2, 960).CopyTo(work);
                    long start = Stopwatch.GetTimestamp();
                    if (fx is IFloatKeyedStreamingEffect keyed && type == "vocoder") keyed.ProcessFloat(work, key.AsSpan(at * 2, 960), 480, at);
                    else fx.ProcessFloat(work, 480, at);
                    long took = Stopwatch.GetTimestamp() - start;
                    ticks += took;
                    if (run >= 0) shares.Add(took / (Stopwatch.Frequency * 480.0 / Rate));
                }

                if (run < 0) continue;
                per.Add(ticks / (double)Stopwatch.Frequency / Seconds);
                bytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / Seconds;
            }

            shares.Sort();
            Row("effect", name, "44100 Hz, buffer 480, stereo", [.. per], shares[(int)(shares.Count * 0.99)], bytes, "slowest buffer " + F(shares[^1]));
        }
    }

    private static IStreamingEffect? Make(string type, Dictionary<string, string> defaults, int rate)
    {
        try
        {
            return StreamingEffects.Create(type, n => defaults.GetValueOrDefault(n) ?? string.Empty, rate, 2);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    // runs of Seconds of audio through a new twin: the time of Process only (the input is made before), the per-buffer time as a share of the buffer, the bytes allocated
    private static (double[] PerSecond, double P99, double BytesPerSecond) Measure(Func<IStreamingEffect> make, int[] input, int rate, int buffer)
    {
        int frames = input.Length / 2;
        int[] work = new int[buffer * 2];
        double Run(bool warm, List<double>? shares, out long bytes)
        {
            IStreamingEffect effect = make();
            int limit = warm ? Math.Min(frames, rate * WarmSeconds) : frames;
            long ticks = 0, allocated0 = GC.GetAllocatedBytesForCurrentThread();
            double bufferTicks = Stopwatch.Frequency * (double)buffer / rate;
            for (int at = 0; at + buffer <= limit; at += buffer)
            {
                Array.Copy(input, at * 2, work, 0, buffer * 2);
                long start = Stopwatch.GetTimestamp();
                effect.Process(work, buffer, at);
                long took = Stopwatch.GetTimestamp() - start;
                ticks += took;
                shares?.Add(took / bufferTicks);
            }

            bytes = GC.GetAllocatedBytesForCurrentThread() - allocated0;
            return ticks / (double)Stopwatch.Frequency / (limit / (double)rate);
        }

        for (int w = 0; w < 3; w++) Run(true, null, out _);
        List<double> shares = [];
        double[] per = new double[Runs];
        long bytesLast = 0;
        for (int r = 0; r < Runs; r++) per[r] = Run(false, shares, out bytesLast);
        shares.Sort();
        return (per, shares[(int)(shares.Count * 0.99)], bytesLast / (double)Seconds);
    }

    private const string Header = "composition \"bench\" { ample 1  tempo 120  master-seed 7 }\n";

    // notes: `voices` notes of 20 beats from the first beat (held: the steady cost of the voices), or an arpeggio of sixteenths of one beat each
    private static byte[] Notes(int voices, bool arpeggio)
    {
        StringBuilder s = new("{\"notes\":[");
        string comma = string.Empty;
        if (!arpeggio)
        {
            for (int v = 0; v < voices; v++)
            {
                s.Append(CultureInfo.InvariantCulture, $"{comma}{{\"bar\":1,\"beat\":0,\"beats\":19,\"pitch\":{36 + (v * 3)},\"velocity\":100}}");
                comma = ",";
            }
        }
        else
        {
            for (int i = 0; i < 70; i++)
            {
                s.Append(CultureInfo.InvariantCulture, $"{comma}{{\"bar\":{1 + (i / 16)},\"beat\":{i % 16 * 0.25m},\"beats\":1,\"pitch\":{48 + (i * 5 % 17)},\"velocity\":{80 + (i % 40)}}}");
                comma = ",";
            }
        }

        return Encoding.UTF8.GetBytes(s.Append("]}").ToString());
    }

    [TwinBenchFact("instruments")]
    [Trait("Category", "Benchmark")]
    public async Task Instrument_twins_held_notes_and_an_arpeggio()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        const string Pattern = "pattern \"kick:X..x..x. snare:....X..o hat:xxxxxxxxxxxxxxxx\"\n  bars 6";
        foreach (string type in new[] { "synth", "bass", "piano", "drums" })
        {
            string body = type == "drums" ? Pattern : string.Empty;
            BlockNode block = EngineRig.Parse(Header + $"{type} inst at 1 for 6 {{\n  {body}\n}}\n").Blocks.Single(b => b.Name == "inst");
            foreach (int rate in Rates)
            {
                int bar = rate * 2;   // 120 bpm, 4 beats
                foreach ((string label, byte[] notes) in type == "drums"
                    ? [("pattern", Notes(1, false))]
                    : HeldCounts.Select(v => ($"{v} held", Notes(v, false))).Append(("arpeggio", Notes(1, true))))
                {
                    foreach (int buffer in Buffers)
                    {
                        Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                            block, EngineRig.Spec.Templates[type], notes, Ample.Testing.TwinTimings.Sixteen(1, bar, rate, rate), 6, 1, rig.ProjectRoot);
                        Stopwatch building = Stopwatch.StartNew();
                        IStreamingInstrument? twin = make();
                        if (twin is null)
                        {
                            Row("instrument", type, $"{rate} Hz, {label}", [0], null, 0, "no twin");
                            break;
                        }

                        double buildMs = building.Elapsed.TotalMilliseconds;
                        (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, rate, buffer);
                        Assert.True(loud, $"{type} {label}: silent");
                        Row("instrument", type, $"{rate} Hz, buffer {buffer}, {label}", per, p99, bytes, $"twin made in {buildMs:0} ms");
                    }
                }
            }
        }
    }

    [TwinBenchFact("physical")]
    [Trait("Category", "Benchmark")]
    public async Task Physical_twins_one_and_eight_held()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        foreach (string model in Ample.Audio.Engine.PhysicalModels.All.Keys.Order())
        {
            BlockNode block = EngineRig.Parse(Header + $"physical inst at 1 for 6 {{\n  model {model}\n  voices 8\n}}\n").Blocks.Single(b => b.Name == "inst");
            foreach (int rate in Rates)
            {
                int bar = rate * 2;   // 120 bpm, 4 beats
                foreach (int held in HeldTwo)
                {
                    byte[] notes = Notes(held, false);
                    Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                        block, EngineRig.Spec.Templates["physical"], notes, Ample.Testing.TwinTimings.Sixteen(1, bar, rate, rate), 6, 1, rig.ProjectRoot);
                    Stopwatch building = Stopwatch.StartNew();
                    Assert.NotNull(make());
                    double buildMs = building.Elapsed.TotalMilliseconds;
                    (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, rate, 480);
                    Assert.True(loud, $"{model} {held} held: silent");
                    Row("physical", model, $"{rate} Hz, buffer 480, {held} held", per, p99, bytes, $"twin made in {buildMs:0} ms");
                    double median = per.Order().ElementAt(per.Length / 2);
                    Assert.True(median < 0.5, $"{model} {held} held at {rate} Hz: {median:0.000} s per s of audio, not twice as fast as realtime");
                    Assert.True(bytes == 0, $"{model} {held} held at {rate} Hz: {bytes:0} bytes per second");
                }
            }
        }
    }

    [TwinBenchFact("effects")]
    [Trait("Category", "Benchmark")]
    public void Pan_model_roundpan_the_mda_roundpan_twin()
    {
        // the mda RoundPan as a pan block (model mda-roundpan, angle 0 deg, turn 80 %): a row of its own beside the AMPLE pan
        Dictionary<string, string> defaults = new(EngineRig.Spec.Templates["pan"].Parameters) { ["model"] = "mda-roundpan" };
        foreach (int rate in Rates)
        {
            foreach (int buffer in Buffers)
            {
                IStreamingEffect probe = Make("pan", defaults, rate) ?? throw new InvalidOperationException("no roundpan twin");
                int[] input = Signal(rate, rate * Seconds);
                (double[] per, double p99, double bytes) = Measure(() => Make("pan", defaults, rate)!, input, rate, buffer);
                Row("effect", "pan model mda-roundpan", $"{rate} Hz, buffer {buffer}", per, p99, bytes, probe.Exact ? "exact" : "approximate");
            }
        }
    }

    [TwinBenchFact("effects")]
    [Trait("Category", "Benchmark")]
    public void Pan_model_roundpan_offline_render()
    {
        // the offline renderer the build runs over a whole take (MdaRoundPanCore.Render, knobs 0 deg and 80 %): one run per rate, the output arrays are its allocation
        foreach (int rate in Rates)
        {
            short[] left = new short[rate * Seconds], right = new short[rate * Seconds];
            for (int i = 0; i < left.Length; i++)
            {
                left[i] = (short)((i % 200) * 300 - 30000);
                right[i] = (short)(-left[i] / 2);
            }

            Offline("effect", "pan model mda-roundpan offline", $"{rate} Hz", () => MdaRoundPanCore.Render(0.5f, 0.8f, rate, left, right));
        }
    }

    [TwinBenchFact("macro-twin")]
    [Trait("Category", "Benchmark")]
    public async Task Macro_twin_with_one_four_and_eight_held_voices()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        foreach (string engine in new[] { "analog", "fm", "chords", "swarm", "wavetable" })
        {
            foreach (int voices in new[] { 1, 4, 8 })
            {
                BlockNode block = EngineRig.Parse(Header + $"macro inst at 1 for 6 {{\n  engine {engine}\n  mode gate\n  voices {voices}\n}}\n").Blocks.Single(b => b.Name == "inst");
                byte[] notes = Notes(voices, false);
                foreach (int rate in Rates)
                {
                    Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                        block, EngineRig.Spec.Templates["macro"], notes, Ample.Testing.TwinTimings.Sixteen(1, rate * 2, rate, rate), 6, 1, rig.ProjectRoot);
                    (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, rate, 480);
                    Assert.True(loud, $"{engine} {voices}: silent");
                    Row("instrument", "macro-twin:" + engine, $"{rate} Hz, buffer 480, {voices} held", per, p99, bytes, "exact");
                }
            }
        }
    }

    [TwinBenchFact("mda")]
    [Trait("Category", "Benchmark")]
    public async Task Mda_twins_one_four_and_eight_voices()
    {
        // the performance gate of the mda ports (2026-12-10): 1, 4 and 8 held voices and the arpeggio, the realtime factor and the bytes per second
        using EngineRig rig = await EngineRig.CreateAsync();
        foreach (string type in StreamingInstruments.Mda.Order(StringComparer.Ordinal))
        {
            BlockNode block = EngineRig.Parse(Header + $"{type} inst at 1 for 6 {{\n  decay 100 %\n}}\n").Blocks.Single(b => b.Name == "inst");
            foreach (int rate in Rates)
            {
                int bar = rate * 2;
                foreach ((string label, byte[] notes) in HeldMda.Select(v => ($"{v} held", Notes(v, false))).Append(("arpeggio", Notes(1, true))))
                {
                    foreach (int buffer in Buffers)
                    {
                        Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                            block, EngineRig.Spec.Templates[type], notes, Ample.Testing.TwinTimings.Sixteen(1, bar, rate, rate), 6, 1, rig.ProjectRoot);
                        Assert.NotNull(make());
                        (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, rate, buffer);
                        Assert.True(loud, $"{type} {label}: silent");
                        Row("mda", type, $"{rate} Hz, buffer {buffer}, {label}", per, p99, bytes);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The SoundFont player live (SoundFontStream, the gm block in Pulse) on a small font made in code (Sf2Songs.Rich: a looped tone with an envelope,
    /// the filter, both LFOs and modulators; no font file is needed), held notes and an arpeggio, as the other instruments. Group "sf2".
    /// </summary>
    [TwinBenchFact("sf2")]
    [Trait("Category", "Benchmark")]
    public async Task Sf2_twin_held_notes_and_an_arpeggio()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "fonts"));
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "fonts", "rich.sf2"), Sf2Songs.Rich());
        BlockNode block = EngineRig.Parse(Header + "gm inst at 1 for 6 {\n  file fonts/rich.sf2\n  program 5\n}\n").Blocks.Single(b => b.Name == "inst");
        const int Rate = 44100, Bar = Rate * 2;
        foreach ((string label, byte[] notes) in HeldCounts.Select(v => ($"{v} held", Notes(v, false))).Append(("arpeggio", Notes(1, true))))
        {
            foreach (int buffer in Buffers)
            {
                Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                    block, EngineRig.Spec.Templates["gm"], notes, Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate), 6, 1, rig.ProjectRoot);
                Stopwatch building = Stopwatch.StartNew();
                if (make() is null)
                {
                    Row("sf2", "gm", $"{Rate} Hz, {label}", [0], null, 0, "no twin");
                    break;
                }

                double buildMs = building.Elapsed.TotalMilliseconds;
                (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, Rate, buffer);
                Assert.True(loud, $"gm {label}: silent");
                Row("sf2", "gm", $"{Rate} Hz, buffer {buffer}, {label}", per, p99, bytes, $"twin made in {buildMs:0} ms");
            }
        }
    }

    // the twin of a tracker with 64 channels (TrackerStream), without and with its eight lanes: the realtime share and the bytes per second of the audio thread
    [TwinBenchFact("tracker")]
    [Trait("Category", "Benchmark")]
    public async Task Tracker_twin_of_64_channels()
    {
        const int rate = 44100, buffer = 480;
        const string lanes = "  lanes lane1=1..8 lane2=9..16 lane3=17..24 lane4=25..32 lane5=33..40 lane6=41..48 lane7=49..56 lane8=57..64\n";
        using TrackerRig rig = await TrackerRig.CreateAsync("big");
        foreach (string lines in new[] { string.Empty, lanes })
        {
            AmpleDocument doc = TrackerRig.Parse(TrackerRig.Song("big", lines));
            BlockNode block = doc.Blocks.Single(b => b.Name == "t");
            StreamTiming timing = new(1, Ample.Testing.TrackerSongs.Bar, rate, rate, 4, AmpleVersions.Of(doc), doc.Project!.FloatTakes, doc.Project.FloatAll) { TempoMilli = 125_000 };
            Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                block, EngineRig.Spec.Templates["tracker"], null, timing, 64, 0, rig.Root, trackers: new TrackerTileTable());
            (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, rate, buffer, 3, 4);
            Assert.True(loud, "tracker: silent");
            Row("instrument", "tracker", $"{rate} Hz, buffer {buffer}, 64 channels, {(lines.Length == 0 ? "the mix" : "eight lanes")}", per, p99, bytes, "TrackerStream");
        }
    }

    // the mda Piano twin (MdaPianoStream) at 1, 4, 8 and 16 held voices: the realtime share and the bytes per second of the audio thread
    [TwinBenchFact("mda-piano")]
    [Trait("Category", "Benchmark")]
    public async Task Mda_piano_twin_held_voices()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        const int rate = 44100, buffer = 480;
        BlockNode block = EngineRig.Parse(Header + "mda-piano inst at 1 for 6 {\n}\n").Blocks.Single(b => b.Name == "inst");
        foreach (int voices in new[] { 1, 4, 8, 16 })
        {
            byte[] notes = Notes(voices, false);
            Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                block, EngineRig.Spec.Templates["mda-piano"], notes, Ample.Testing.TwinTimings.Sixteen(1, rate * 2, rate, rate), 6, 1, rig.ProjectRoot);
            (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, rate, buffer, 3, 4);
            Assert.True(loud, $"mda-piano {voices}: silent");
            Row("instrument", "mda-piano", $"{rate} Hz, buffer {buffer}, {voices} held", per, p99, bytes, "MdaPianoStream");
        }
    }

    private static (double[] PerSecond, double P99, double BytesPerSecond, bool Loud) MeasureInstrument(
        Func<IStreamingInstrument?> make, int rate, int buffer, int runs = Runs, int seconds = Seconds)
    {
        int[] work = new int[buffer * 2];
        bool loud = false;
        double Run(int seconds, List<double>? shares, out long bytes)
        {
            IStreamingInstrument twin = make()!;
            long frames = 0, ticks = 0, allocated0 = GC.GetAllocatedBytesForCurrentThread();
            double bufferTicks = Stopwatch.Frequency * (double)buffer / rate;
            while (frames + buffer <= (long)rate * seconds && frames + buffer <= twin.LengthFrames)
            {
                long start = Stopwatch.GetTimestamp();
                twin.Render(work, buffer, 2);
                long took = Stopwatch.GetTimestamp() - start;
                ticks += took;
                shares?.Add(took / bufferTicks);
                frames += buffer;
                if (!loud) loud = work.Any(v => Math.Abs(v) > 100);
            }

            bytes = GC.GetAllocatedBytesForCurrentThread() - allocated0;
            return ticks / (double)Stopwatch.Frequency / (frames / (double)rate);
        }

        for (int w = 0; w < 3; w++) Run(WarmSeconds, null, out _);
        List<double> shares = [];
        double[] per = new double[runs];
        long last = 0;
        for (int r = 0; r < runs; r++) per[r] = Run(seconds, shares, out last);
        shares.Sort();
        return (per, shares[(int)(shares.Count * 0.99)], last / (double)seconds, loud);
    }

    // an offline renderer called for Seconds of audio: one number per run (no buffers)
    private void Offline(string group, string name, string config, Action run, string note = "")
    {
        // one warm-up run, which also says how long a run takes: a slow row gets fewer runs (3 at least, 7 at most, about 60 s in all)
        Stopwatch warm = Stopwatch.StartNew();
        run();
        int runs = Math.Clamp((int)(60 / Math.Max(0.01, warm.Elapsed.TotalSeconds)), 3, Runs);
        double[] per = new double[runs];
        long bytes = 0;
        for (int r = 0; r < runs; r++)
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            run();
            per[r] = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency / Seconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        }

        Row(group, name, config, per, null, bytes / (double)Seconds, $"{runs} runs{(note.Length > 0 ? ", " + note : string.Empty)}");
    }

    [TwinBenchFact("macro")]
    [Trait("Category", "Benchmark")]
    public void Macro_engines_offline_one_and_eight_voices()
    {
        foreach (int rate in Rates)
        {
            for (int engine = 0; engine < MacroRenderer.EngineNames.Length; engine++)
            {
                if (!Ample.Audio.Mutable.Plaits.Voice.IsPorted(engine)) continue;
                foreach (int voices in HeldTwo)
                {
                    MacroRenderer.Note[] notes = [.. Enumerable.Range(0, voices).Select(v => new MacroRenderer.Note(0, (long)rate * (Seconds - 1), 48 + (v * 3), 100))];
                    float[] l = new float[rate * Seconds], r = new float[rate * Seconds];
                    MacroRenderer.Knobs knobs = MacroRenderer.Knobs.Default with { Engine = engine };
                    Offline("macro", MacroRenderer.EngineNames[engine], $"{rate} Hz, {voices} held", () => MacroRenderer.Render(knobs, notes, rate, 0, l, r));
                }
            }
        }
    }

    [TwinBenchFact("modal")]
    [Trait("Category", "Benchmark")]
    public void Modal_models_offline_one_and_eight_voices()
    {
        foreach (int rate in Rates)
        {
            foreach (ResonatorModel model in Enum.GetValues<ResonatorModel>())
            {
                foreach (int voices in HeldTwo)
                {
                    ModalRenderer.Note[] notes = [.. Enumerable.Range(0, voices).Select(v => new ModalRenderer.Note(0, (long)rate * (Seconds - 1), 48 + (v * 3), 100))];
                    float[] l = new float[rate * Seconds], r = new float[rate * Seconds];
                    ModalRenderer.Knobs knobs = ModalRenderer.Knobs.Default with { Model = model, Voices = voices };
                    Offline("modal", model.ToString(), $"{rate} Hz, {voices} held", () => ModalRenderer.Render(knobs, notes, rate, 0, l, r));
                }
            }
        }
    }

    // the modal twin (ModalStream) of every model at 1, 2, 4 and 8 held voices: the realtime share and the bytes per second of the audio thread
    // (3 runs of 4 s: model modal at 8 voices costs about 4 s per second of sound)
    [TwinBenchFact("modal-twin")]
    [Trait("Category", "Benchmark")]
    public async Task Modal_twin_held_voices()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        const int rate = 44100, buffer = 480;
        foreach (string model in new[] { "modal", "string", "strings", "ominous" })
        {
            foreach (int voices in new[] { 1, 2, 4, 8 })
            {
                BlockNode block = EngineRig.Parse(Header + $"modal inst at 1 for 6 {{\n  model {model}\n  voices {voices}\n}}\n").Blocks.Single(b => b.Name == "inst");
                byte[] notes = Notes(voices, false);
                Func<IStreamingInstrument?> make = () => StreamingInstruments.Create(
                    block, EngineRig.Spec.Templates["modal"], notes, Ample.Testing.TwinTimings.Sixteen(1, rate * 2, rate, rate), 6, 1, rig.ProjectRoot);
                (double[] per, double p99, double bytes, bool loud) = MeasureInstrument(make, rate, buffer, 3, 4);
                Assert.True(loud, $"modal {model} {voices}: silent");
                Row("modal-twin", model, $"{rate} Hz, buffer {buffer}, {voices} held", per, p99, bytes, "ModalStream");
            }
        }
    }

    [TwinBenchFact("basskit")]
    [Trait("Category", "Benchmark")]
    public void Basskit_twin_with_the_defaults_of_its_template()
    {
        Dictionary<string, string> defaults = new(EngineRig.Spec.Templates["basskit"].Parameters);
        foreach (int rate in Rates)
        {
            foreach (int buffer in Buffers)
            {
                int[] input = Signal(rate, rate * Seconds);
                (double[] per, double p99, double bytes) = Measure(() => Make("basskit", defaults, rate)!, input, rate, buffer);
                Row("effect", "basskit", $"{rate} Hz, buffer {buffer}", per, p99, bytes, "exact");
            }
        }
    }

    [TwinBenchFact("orbitkick")]
    [Trait("Category", "Benchmark")]
    public void Orbitkick_twin_with_the_defaults_of_its_template()
    {
        Dictionary<string, string> defaults = new(EngineRig.Spec.Templates["orbitkick"].Parameters);
        foreach (int rate in Rates)
        {
            foreach (int buffer in Buffers)
            {
                int[] input = Signal(rate, rate * Seconds);
                (double[] per, double p99, double bytes) = Measure(() => Make("orbitkick", defaults, rate)!, input, rate, buffer);
                Row("effect", "orbitkick", $"{rate} Hz, buffer {buffer}", per, p99, bytes, "exact");
            }
        }
    }

    [TwinBenchFact("nectar")]
    [Trait("Category", "Benchmark")]
    public void Nectar_room_twin_lines_and_tank()
    {
        foreach ((string shape, string body) in new[] { ("lines", PulseNectarTwinTests.Lines), ("tank", PulseNectarTwinTests.Tank) })
        {
            // the room of the song's rate (the twin of a take at 44.1 kHz and 48 kHz)
            foreach (int rate in Rates)
            {
                foreach (int buffer in Buffers)
                {
                    int[] input = Signal(rate, rate * Seconds);
                    (double[] per, double p99, double bytes) = Measure(() => PulseNectarTwinTests.Twin(body, rate: rate), input, rate, buffer);
                    Row("effect", $"reverb nectar {shape}", $"{rate} Hz, buffer {buffer}", per, p99, bytes, "exact");
                }
            }
        }
    }

    [TwinBenchFact("galactic")]
    [Trait("Category", "Benchmark")]
    public void Galactic_twin_with_the_defaults_of_its_template()
    {
        Dictionary<string, string> defaults = new(EngineRig.Spec.Templates["galactic"].Parameters);
        foreach (int rate in Rates)
        {
            foreach (int buffer in Buffers)
            {
                int[] input = Signal(rate, rate * Seconds);
                (double[] per, double p99, double bytes) = Measure(() => Make("galactic", defaults, rate)!, input, rate, buffer);
                Row("effect", "galactic", $"{rate} Hz, buffer {buffer}", per, p99, bytes, "exact");
            }
        }
    }

    [TwinBenchFact("tape")]
    [Trait("Category", "Benchmark")]
    public void Tape_twin_with_the_defaults_and_with_dust()
    {
        Dictionary<string, string> defaults = new(EngineRig.Spec.Templates["tape"].Parameters);
        Dictionary<string, string> dusty = new(defaults) { ["dust"] = "40 %", ["flutter"] = "80 %" };
        foreach ((string label, Dictionary<string, string> values) in new[] { ("defaults", defaults), ("dust 40, flutter 80", dusty) })
        {
            foreach (int rate in Rates)
            {
                foreach (int buffer in Buffers)
                {
                    int[] input = Signal(rate, rate * Seconds);
                    (double[] per, double p99, double bytes) = Measure(() => Make("tape", values, rate)!, input, rate, buffer);
                    Row("effect", $"tape {label}", $"{rate} Hz, buffer {buffer}", per, p99, bytes, "exact");
                }
            }
        }
    }

    [TwinBenchFact("ensemble")]
    [Trait("Category", "Benchmark")]
    public void Sectioned_chorus_stereo_ensemble()
    {
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented))
        {
            string song = Header + "\nchorus e {\n  voices { model stereo-ensemble }\n}\n\nmaster out {\n  from e.audio -> audio\n}\n";
            block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "e");
        }

        TemplateSpec template = EngineRig.Spec.Templates["chorus"];
        EffectSections sections = new(block.Sections, template.Sections);
        string Flat(string n) => block.Parameters.LastOrDefault(p => p.Name == n)?.Value ?? template.Parameters.GetValueOrDefault(n) ?? string.Empty;
        foreach (int rate in Rates)
        {
            foreach (int buffer in Buffers)
            {
                IStreamingEffect Make() => StreamingEffects.Create("chorus", Flat, rate, 2, timing: Ample.Testing.TwinTimings.Sixteen(1, rate * 2, rate, rate), sections: sections)!;
                (double[] per, double p99, double bytes) = Measure(Make, Signal(rate, rate * Seconds), rate, buffer);
                Row("effect", "chorus stereo-ensemble", $"{rate} Hz, buffer {buffer}", per, p99, bytes, Make().Exact ? "exact" : "approximate");
            }
        }
    }

    [TwinBenchFact("galactic", "talkbox")]
    [Trait("Category", "Benchmark")]
    public void Galactic_and_talkbox_offline()
    {
        foreach (int rate in Rates)
        {
            int frames = rate * Seconds;
            int[] input = Signal(rate, frames);
            if (Wanted("galactic"))
            {
                Offline("galactic", "galactic", $"{rate} Hz, stereo defaults", () =>
                {
                    GalacticCore core = new(rate, 0.5, 0.5, 0.5, 1.0, 1.0);
                    double sum = 0;
                    for (int i = 0; i < frames; i++) sum += core.Next(input[2 * i] / 32768.0, input[(2 * i) + 1] / 32768.0).Left;
                    Assert.False(double.IsNaN(sum));
                }, "the core loop only: no wav decode or encode");
            }

            if (Wanted("talkbox"))
            {
                float[] voice = [.. Enumerable.Range(0, frames).Select(i => input[2 * i] / 32768f)];
                float[] carrier = [.. Enumerable.Range(0, frames).Select(i => (float)Math.Sin(2 * Math.PI * 110 * i / rate) * 0.3f)];
                TalkBox.Settings settings = TalkBox.Settings.Of(_ => string.Empty);
                Offline("talkbox", "talkbox", $"{rate} Hz, one channel", () => Assert.NotEmpty(TalkBox.Process(voice, carrier, rate, settings)),
                    "TalkBox.Process for one carrier channel; a stereo carrier runs it twice");
            }
        }
    }

    // the 2.0 rooms whose twin needs the sections (the effect row above reads only the flat defaults): Freeverb in both flavours and the AlienSpaceship, stereo
    [TwinBenchFact("rooms")]
    [Trait("Category", "Benchmark")]
    public void Sectioned_reverb_rooms()
    {
        (string Name, string Body)[] rooms =
        [
            ("freeverb jezar", "  room { model freeverb }\n"),
            ("freeverb stk", "  room { model freeverb }\n  freeverb { flavour stk }\n"),
            ("kcybercity", "  room { model kcybercity }\n"),
            ("alien-spaceship", "  room { model alien-spaceship }\n"),
        ];
        foreach ((string name, string body) in rooms)
        {
            BlockNode block;
            using (SyntaxGate.Use(SyntaxGate.Implemented))
            {
                string song = Header + "\nreverb e {\n" + body + "}\n\nmaster out {\n  from e.audio -> audio\n}\n";
                block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "e");
            }

            TemplateSpec template = EngineRig.Spec.Templates["reverb"];
            EffectSections sections = new(block.Sections, template.Sections);
            string Flat(string n) => block.Parameters.LastOrDefault(p => p.Name == n)?.Value ?? template.Parameters.GetValueOrDefault(n) ?? string.Empty;
            foreach (int rate in Rates)
            {
                foreach (int buffer in Buffers)
                {
                    IStreamingEffect Make() => StreamingEffects.Create("reverb", Flat, rate, 2, timing: Ample.Testing.TwinTimings.Sixteen(1, rate * 2, rate, rate), sections: sections)!;
                    (double[] per, double p99, double bytes) = Measure(Make, Signal(rate, rate * Seconds), rate, buffer);
                    Row("rooms", name, $"{rate} Hz, buffer {buffer}", per, p99, bytes, Make().Exact ? "exact" : "approximate");
                }
            }
        }
    }
}
