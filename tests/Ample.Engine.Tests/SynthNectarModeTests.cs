using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The nectar options of the synth 2.0: each option against its formula on synthetic signals.</summary>
public sealed class SynthNectarModeTests
{
    private const int Rate = 44100;

    private static SynthPatch Patch(string text)
    {
        List<SectionProblem> problems = [];
        List<SectionNode> sections = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (Sections.StartOf(trimmed) is null) continue;
            (SectionNode node, int end) = Sections.Read(lines, i, lines[i].Length - trimmed.Length, problems);
            sections.Add(node);
            i = end;
        }

        Assert.Empty(problems);
        return SynthPatchReader.Read("synth", sections, EngineRig.Spec.Templates["synth"].Sections, Rate, 0, out _, SampleMath.Legacy, true);
    }

    private static (double[] Left, double[] Right) One(OscillatorSpec o, double pitch = 57, int frames = 2000, ulong seed = 7) =>
        Oscillators.Render([o], _ => pitch, frames, Rate, seed);

    private static void Near(double expected, double actual, double tol, string what) =>
        Assert.True(Math.Abs(expected - actual) <= tol, $"{what}: {actual} against {expected}");

    [Fact]
    public void Tune_covers_the_root_note_of_the_mode()
    {
        // nectar: f = 440 x 2^((key + 72 - root - 69) / 12); root 76 is tune -4, root 72 is tune 0
        foreach ((int root, int key) in new[] { (76, 33), (76, 57), (72, 57), (60, 33), (77, 33) })
        {
            OscillatorSpec o = new("sine", Semitones: 72 - root);
            Near(440 * Math.Pow(2, (key + 72 - root - 69) / 12.0), Oscillators.Frequency(o, key), 1e-9, $"root {root} key {key}");
        }
    }

    [Fact]
    public void Velocity_curve_nectar_follows_its_formula()
    {
        foreach (int v in new[] { 1, 32, 64, 100, 127 })
        {
            double x = v / 127.0, expected = (Math.Exp(3.072 * x) - 1) / (Math.Exp(3.072) - 1);
            EnvelopeSpec e = new(Attack: 0, Decay: 0, Sustain: 1, VelocityAmount: 1, VelocityCurve: "nectar");
            Near(expected, Envelope.Level(e, 100, long.MaxValue, Rate, v), 1e-12, $"velocity {v}");
        }

        Assert.Equal("nectar", Patch("amp { velocity-curve nectar }").Amp.VelocityCurve);
    }

    [Fact]
    public void Volume_curve_nectar_follows_its_formula()
    {
        Near((Math.Pow(11, 0.5) - 1) / 10, Patch("amp { volume 50 %  volume-curve nectar }").Volume, 1e-12, "nectar 50 %");
        Near(0.5, Patch("amp { volume 50 % }").Volume, 1e-15, "linear 50 %");
        Near(1, Patch("amp { volume-curve nectar }").Volume, 1e-12, "nectar 100 %");
    }

    [Fact]
    public void Right_phase_moves_only_the_right_channel()
    {
        (double[] l, double[] r) = One(new OscillatorSpec("sine", RightPhase: 90));
        (double[] l0, _) = One(new OscillatorSpec("sine"));
        double hz = 440 * Math.Pow(2, (57 - 69) / 12.0), g = Math.Cos(Math.PI / 4) * Math.Sqrt(2);
        for (int f = 0; f < 2000; f += 97)
        {
            Assert.Equal(l0[f], l[f]);
            Near(Math.Cos(2 * Math.PI * hz * f / Rate) * g, r[f], 1e-9, $"right at {f}");
        }
    }

    [Fact]
    public void Right_detune_changes_only_the_right_pitch()
    {
        (double[] l, double[] r) = One(new OscillatorSpec("sine", RightDetune: 25));
        double hz = 440 * Math.Pow(2, (57 - 69) / 12.0), g = Math.Cos(Math.PI / 4) * Math.Sqrt(2);
        for (int f = 0; f < 2000; f += 97)
        {
            Near(Math.Sin(2 * Math.PI * hz * f / Rate) * g, l[f], 1e-9, $"left at {f}");
            Near(Math.Sin(2 * Math.PI * hz * Math.Pow(2, 25 / 1200.0) * f / Rate) * g, r[f], 1e-9, $"right at {f}");
        }
    }

    [Fact]
    public void Right_random_is_a_seeded_right_only_offset_within_its_range()
    {
        (double[] l, double[] r) = One(new OscillatorSpec("sine", RightRandom: 25), seed: 11);
        (double[] l2, double[] r2) = One(new OscillatorSpec("sine", RightRandom: 25), seed: 11);
        (double[] l0, _) = One(new OscillatorSpec("sine"), seed: 11);
        Assert.Equal(l0, l);
        Assert.Equal(r2, r);
        Assert.Equal(l2, l);
        double g = Math.Cos(Math.PI / 4) * Math.Sqrt(2);
        double offset = Math.Asin(Math.Clamp(r[0] / g, -1, 1)) / (2 * Math.PI);   // a quarter cycle at most: inside asin's range
        Assert.InRange(offset, 0, 0.25);
        Assert.NotEqual(l[0], r[0]);
        (_, double[] r3) = One(new OscillatorSpec("sine", RightRandom: 25), seed: 12);
        Assert.NotEqual(r[0], r3[0]);
    }

    [Fact]
    public void Quality_nectar_points_follow_the_rule()
    {
        Assert.Equal(1, Oscillators.NectarPoints(43.65));
        Assert.Equal(1, Oscillators.NectarPoints(86));
        Assert.Equal(2, Oscillators.NectarPoints(87.3));
        Assert.Equal(4, Oscillators.NectarPoints(174.61));
        Assert.Equal(464, Oscillators.NectarPoints(20000));
    }

    [Fact]
    public void Quality_nectar_is_the_average_of_plain_points_within_the_sample()
    {
        // saw, 4 points: phase 0.1 step 0.02 -> points 0.1, 0.105, 0.11, 0.115
        Near(((2 * 0.1) - 1 + (2 * 0.105) - 1 + (2 * 0.11) - 1 + (2 * 0.115) - 1) / 4, Oscillators.NectarShape("saw", 0.1, 0.02, 4), 1e-15, "saw");
        // square across its edge: 0.49, 0.495 are +1, 0.5, 0.505 are -1
        Near(0, Oscillators.NectarShape("square", 0.49, 0.02, 4), 1e-15, "square");
        // triangle 0.7 (2 - 2.8) and 0.8 (3.2 - 4)
        Near((-0.8 - 0.8) / 2, Oscillators.NectarShape("triangle", 0.7, 0.2, 2), 1e-12, "triangle");
        // a point exactly on a cycle end takes the end value; the note's first point is a start
        Assert.Equal(1, Oscillators.NectarShape("saw", 0, 0.01, 1));
        Assert.Equal(-1, Oscillators.NectarShape("saw", 0, 0.01, 1, first: true));
    }

    [Fact]
    public void Quality_nectar_triangle_starts_at_zero_going_up()
    {
        (double[] l, _) = One(new OscillatorSpec("triangle", Quality: "nectar"), pitch: 33);
        double g = Math.Cos(Math.PI / 4) * Math.Sqrt(2), hz = 440 * Math.Pow(2, (33 - 69) / 12.0);
        Assert.Equal(0, l[0]);
        Near(4 * hz / Rate * g, l[1], 1e-12, "the first step up");
    }

    [Fact]
    public void Am_bipolar_with_a_muted_inverted_modulator()
    {
        OscillatorSpec mod = new("sine", Octave: -1, Invert: true, Mute: true);
        OscillatorSpec carrier = new("sine", AmWith: 0, AmDepth: 70.68, AmMode: "bipolar");
        (double[] l, _) = Oscillators.Render([mod, carrier], _ => 57, 2000, Rate, 7);
        (double[] m, _) = One(new OscillatorSpec("sine", Octave: -1));
        (double[] c, _) = One(new OscillatorSpec("sine"));
        double g = Math.Cos(Math.PI / 4) * Math.Sqrt(2);
        for (int f = 0; f < 2000; f += 53) Near(c[f] * (1 - (0.7068 * m[f] / g)), l[f], 1e-12, $"frame {f}");
    }

    [Fact]
    public void Dc_block_is_a_one_pole_high_pass_after_the_oscillators()
    {
        const string Body = "osc 1 { wave square  quality draft }\namp { attack 0 ms  decay 0 ms  sustain 100 %  velocity 0 %  release 0 ms }";
        List<SynthNoteIn> notes = [new(0, 4000, 45, 100)];
        (double[] plain, _) = SynthEngine.Render(Patch(Body), notes, 3000, Rate, 7);
        (double[] blocked, _) = SynthEngine.Render(Patch(Body + "\nvoice { dc-block 3 Hz }"), notes, 3000, Rate, 7);
        double pole = Math.Exp(-2 * Math.PI * 3 / Rate), x1 = 0, y1 = 0;
        for (int i = 0; i < 3000; i++)
        {
            double y = plain[i] - x1 + (pole * y1);
            x1 = plain[i];
            y1 = y;
            Near(y, blocked[i], 1e-9, $"frame {i}");
        }
    }

    [Fact]
    public void Note_start_rounds_to_the_nearest_frame_and_moves_by_the_offset()
    {
        byte[] json = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0.75,\"beats\":1,\"pitch\":60,\"velocity\":100}]}");
        // 0.75 beat of a 1001-frame bar of 4 beats = frame 187.6875
        Assert.Equal(187, SynthRenderer.VoicesOf(json, 1, 1, 1001, 4m, Rate, TieJoin.Frames).Voices[0].Start);
        Assert.Equal(188 + 64, SynthRenderer.VoicesOf(json, 1, 1, 1001, 4m, Rate, TieJoin.Frames, nearest: true, offset: 64).Voices[0].Start);
        // with the exact bar length there is no rounding per bar: bar 2 at 136 BPM is 77823.53 frames, so frame 77824, after a take that starts at bar 2
        byte[] bar2 = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":2,\"beat\":0,\"beats\":1,\"pitch\":60,\"velocity\":100}]}");
        double exact = 4 * 60.0 * Rate / 136;
        Assert.Equal(77824 + 64, SynthRenderer.VoicesOf(bar2, 1, 2, 77823, 4m, Rate, TieJoin.Frames, true, 64, exact).Voices[0].Start);
        Assert.Equal(77824 - 77823 + 64, SynthRenderer.VoicesOf(bar2, 2, 1, 77823, 4m, Rate, TieJoin.Frames, true, 64, exact).Voices[0].Start);
        Assert.Equal(77823, SynthRenderer.VoicesOf(bar2, 1, 2, 77823, 4m, Rate, TieJoin.Frames, false, 0, exact).Voices[0].Start);
        SynthPatch p = Patch("voice { start-offset 64  start-rounding nearest }");
        Assert.Equal(64, p.StartOffset);
        Assert.True(p.StartNearest);
    }

    [Fact]
    public void Nectar_svf_is_the_chamberlin_filter()
    {
        double c = 160, nectar = (Math.Pow(26, c / 256) - 1) / 25;
        double fc = Rate / Math.PI * Math.Asin(nectar / 2);
        Near(nectar, Filters.NectarSvfCoefficient(fc, Rate), 1e-12, "f from the cutoff");
        Filters filter = new(new FilterSpec("lowpass", "nectar-svf", Cutoff: fc, Resonance: 50), Rate);
        double q = 1 - (128 / 320.0), low = 0, band = 0;
        for (int i = 0; i < 500; i++)
        {
            double x = i == 0 ? 1 : (i % 7) * 0.1 - 0.3;
            low += nectar * band;
            band += nectar * (x - low - (q * band));
            Near(low, filter.Process(x, fc, 50), 1e-12, $"frame {i}");
        }
    }

    // the Chamberlin recurrence is stable only while f^2 + 2 q f < 4 (f 1.24 at q 1, above 9.35 kHz at 44.1 kHz); f stays within the nectar knob (f <= 1),
    // which also holds when the cutoff and the resonance move every sample
    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Nectar_svf_stays_finite_and_bounded_at_any_cutoff(int rate)
    {
        foreach (double res in new[] { 0.0, 50.0, 100.0 })
        {
            foreach (double fc in new[] { rate * 0.2, rate * 0.3, rate * 0.45 })
            {
                Filters filter = new(new FilterSpec("lowpass", "nectar-svf", Cutoff: fc, Resonance: res), rate);
                double peak = 0;
                for (int i = 0; i < rate; i++) peak = Math.Max(peak, Math.Abs(filter.Process(i % 3 == 0 ? 1 : -1, fc, res)));
                Assert.True(peak < 4, $"{rate} Hz, cutoff {fc} Hz, resonance {res} %: peak {peak}");
            }
        }

        Filters swept = new(new FilterSpec("lowpass", "nectar-svf", Cutoff: 1000), rate);
        double top = 0;
        for (int i = 0; i < rate; i++) top = Math.Max(top, Math.Abs(swept.Process((i & 1) == 0 ? 1 : -1, i % 2 == 0 ? rate * 0.45 : 300, i % 3 == 0 ? 100 : 0)));
        Assert.True(top < 8, $"{rate} Hz, cutoff and resonance moved every sample: peak {top}");
    }

    [Fact]
    public void Nectar_svf_keeps_the_knob_range_as_it_is()
    {
        // f at most 1 (knob 256): the filter below that cutoff is the formula itself
        double fc = Rate / 6.0 * 0.999, f = Filters.NectarSvfCoefficient(fc, Rate), q = 1 - 0.8, low = 0, band = 0;
        Filters filter = new(new FilterSpec("lowpass", "nectar-svf", Cutoff: fc, Resonance: 100), Rate);
        for (int i = 0; i < 300; i++)
        {
            double x = i == 0 ? 1 : (i % 5) * 0.2 - 0.4;
            low += f * band;
            band += f * (x - low - (q * band));
            Near(low, filter.Process(x, fc, 100), 1e-12, $"frame {i}");
        }
    }

    [Fact]
    public void Nectar_fast_is_a_one_pole_with_a_resonance_term()
    {
        double g = (Math.Exp(6.399 * 128 / 256) - 1) / (Math.Exp(6.399) - 1);
        double fc = -Math.Log(1 - g) * Rate / (2 * Math.PI);
        Near(g, Filters.NectarFastCoefficient(fc, Rate), 1e-12, "g from the cutoff");
        foreach (double res in new[] { 0.0, 50.0 })
        {
            Filters filter = new(new FilterSpec("lowpass", "nectar-fast", Cutoff: fc, Resonance: res), Rate);
            double m = res == 0 ? 0 : 0.866043, y1 = 0, y2 = 0;
            for (int i = 0; i < 500; i++)
            {
                double x = i == 0 ? 1 : (i % 5) * 0.2 - 0.4;
                double y = (g * x) + ((1 - g + m) * y1) - (m * y2);
                y2 = y1;
                y1 = y;
                Near(y, filter.Process(x, fc, res), 1e-12, $"resonance {res} frame {i}");
            }
        }
    }

    [Fact]
    public void Env_law_nectar_moves_the_knob_linearly()
    {
        // cutoff 48 on the nectar knob, amount 49 (38.28 %): the top of the envelope is knob 146, half of it knob 97
        double Knob(double c) => (Math.Pow(26, c / 256) - 1) / 25;
        double hz48 = Rate / Math.PI * Math.Asin(Knob(48) / 2);
        Near(48, Filters.HzToNectarKnob(hz48, Rate), 1e-9, "knob of the cutoff");
        FilterSpec spec = new("lowpass", "nectar-svf", Cutoff: hz48, EnvelopeAmount: 49 / 1.28, EnvelopeLaw: "nectar");
        foreach ((double env, double knob) in new[] { (1.0, 146.0), (0.5, 97.0), (0.0, 48.0) })
        {
            double expected = Rate / Math.PI * Math.Asin(Knob(knob) / 2);
            Near(expected, Filters.CutoffFor(spec, 60, 100, env, Rate), 1e-6, $"envelope {env}");
        }

        Near(Rate / Math.PI * Math.Asin(Knob(256) / 2 > 1 ? 1 : Knob(256) / 2), Filters.NectarKnobToHz(300 > 256 ? 256 : 300, Rate), 1e-6, "clipped at 256");
        Assert.Equal("nectar", Patch("filter 1 { model nectar-svf  env-law nectar }").Filters[0].Spec.EnvelopeLaw);
    }

    [Fact]
    public void Note_end_nectar_is_a_fade_and_a_tail()
    {
        EnvelopeSpec e = new(Attack: 0, Decay: 0, Sustain: 1, Release: 9, NoteEnd: "nectar");
        long off = 1000;
        foreach (double ms in new[] { 0.0, 4.5, 8.5, 20, 85 })
        {
            long frame = off + (long)Math.Round(ms * Rate / 1000);
            double t = (frame - off) * 1000.0 / Rate, fade = Math.Max(0, 1 - (t / 9));
            double expected = (0.9515 * fade) + (0.0485 * Math.Exp(-t / 53.8));
            Near(expected, Envelope.Level(e, frame, off, Rate), 1e-9, $"{ms} ms");
        }

        Near(-40, 20 * Math.Log10(Envelope.Level(e, off + (85 * Rate / 1000), off, Rate)), 0.5, "-40 dB at 85 ms");
        Assert.Equal("nectar", Patch("amp { note-end nectar }").Amp.NoteEnd);
    }

    [Fact]
    public void Nectar_fast_momentum_follows_the_measured_table()
    {
        Assert.Equal(0, Filters.NectarFastMomentum(0));
        Near(0.929061, Filters.NectarFastMomentum(168 / 256.0), 1e-12, "168");
        Near(0.983304, Filters.NectarFastMomentum(1), 1e-12, "256");
        // halfway between 128 and 168, ln(1 - m) halfway
        double expected = 1 - Math.Exp((Math.Log(1 - 0.866043) + Math.Log(1 - 0.929061)) / 2);
        Near(expected, Filters.NectarFastMomentum(148 / 256.0), 1e-12, "148");
    }

    [Fact]
    public void Reduction_db_with_a_soft_knee()
    {
        Assert.Equal(0, AudioEffects.ReductionDb(-5, 4, 0));
        Near(0.75 * 6, AudioEffects.ReductionDb(6, 4, 0), 1e-12, "hard");
        Near(0.75 * 6, AudioEffects.ReductionDb(6, 4, 3), 1e-12, "past the knee");
        Near(0.75 * 1.5 * 1.5 / 6, AudioEffects.ReductionDb(0, 4, 3), 1e-12, "at the threshold inside the knee");
        Assert.Equal(0, AudioEffects.ReductionDb(-1.5, 4, 3));
    }

    [Fact]
    public void Compressor_follow_coefficient_is_a_one_pole_and_nectar_attack_is_half_way_at_half_the_time()
    {
        Near(1 - Math.Exp(-1000 / (16.0 * 44100)), AudioEffects.FollowCoefficient(16, 44100), 1e-15, "16 ms");
        double tau = 40 / (2 * Math.Log(2)), c = AudioEffects.FollowCoefficient(tau, 44100);
        Near(0.5, 1 - Math.Pow(1 - c, 20 * 44.1), 1e-6, "half way at 20 ms of a 40 ms attack");
    }

    [Fact]
    public async Task Compressor_mode_nectar_reduces_in_db_from_the_rms()
    {
        string folder = Directory.CreateTempSubdirectory("nectar-comp").FullName;
        try
        {
            short[] dc = new short[16000];
            Array.Fill(dc, (short)16384);
            BlockNode block = new() { Type = "compressor", Name = "fx" };
            foreach ((string name, string value) in new[] { ("threshold", "-15 dB"), ("ratio", "4"), ("attack", "1 ms"), ("release", "10 ms"), ("mode", "nectar") })
                block.Parameters.Add(new Parameter(name, value, 0));
            RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], 16000, 16000, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = Wav.Encode(dc, 16000) }, 1, folder);
            IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None);
            short[] y = Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
            // the power of the DC settles to 0.25 (-6.02 dB); threshold -15 read as -16.25 (CompressorNectar): 10.23 dB over, past the 5.5 dB knee, 3/4 of it taken
            double over = (10 * Math.Log10(0.25)) + 16.25;
            Near(16384 * Math.Pow(10, -0.75 * over / 20), y[^1], 1, "the settled sample");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_wrong_word_is_refused()
    {
        Assert.Throws<AmpleException>(() => Patch("osc 1 { am-mode both }"));
        Assert.Throws<AmpleException>(() => Patch("filter 1 { type highpass  model nectar-svf }"));
        Assert.Throws<AmpleException>(() => Patch("osc 1 { right-detune 200 cents }"));
    }

    // the peak of the response (frequency and level in dB) of the nectar Fast LP at a rate, measured with sines of steady state
    private static (double Hz, double Db) FastPeak(int rate, double fc, double res)
    {
        (double Hz, double Db) best = (0, double.NegativeInfinity);
        for (double hz = 400; hz < 9000; hz += 100)
        {
            Filters filter = new(new FilterSpec("lowpass", "nectar-fast", Cutoff: fc, Resonance: res), rate);
            double peak = 0;
            for (int i = 0; i < 6000; i++)
            {
                double y = filter.Process(Math.Sin(2 * Math.PI * hz * i / rate), fc, res);
                if (i > 3000) peak = Math.Max(peak, Math.Abs(y));
            }

            double db = 20 * Math.Log10(peak);
            if (db > best.Db) best = (hz, db);
        }

        return best;
    }

    [Theory]
    [InlineData(22050)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Nectar_fast_has_the_response_of_44100_at_another_rate(int rate)
    {
        (double hz, double db) reference = FastPeak(44100, 2000, 60);
        Assert.InRange(reference.hz, 3500, 3700);    // measured: 15.1 dB at 3600 Hz
        Assert.InRange(reference.db, 14.5, 15.5);
        (double hz, double db) other = FastPeak(rate, 2000, 60);
        Assert.InRange(other.hz, reference.hz * 0.95, reference.hz * 1.05);
        Assert.InRange(other.db, reference.db - 1, reference.db + 1);
    }

    [Fact]
    public void Nectar_fast_coefficients_at_44100_are_the_measured_ones()
    {
        foreach (double res in new[] { 0.0, 0.2, 0.5, 0.6, 1.0 })
        {
            (double g, double a1, double a2) = Filters.NectarFastCoefficients(1500, res, 44100, SampleMath.Legacy);
            double g0 = Filters.NectarFastCoefficient(1500, 44100), m = Filters.NectarFastMomentum(res);
            Assert.Equal(g0, g);
            Assert.Equal(1 - g0 + m, a1);
            Assert.Equal(-m, a2);
        }
    }
}
