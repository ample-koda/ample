using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The FM operators basis (plan instrument-depth M7): every option with exact values, and the synth block that carries them.</summary>
public sealed class FmOperatorTests
{
    private const int Rate = 16000;
    private const int Frames = 400;

    private static readonly EnvelopeSpec Flat = new(Delay: 0, Attack: 0, Hold: 0, Decay: 0, Sustain: 1, Release: 0);

    private static FmOperator Op(double ratio = 1, double hz = 0, double output = 0, double feedback = 0, EnvelopeSpec? env = null, double level = 1) =>
        new(ratio, hz, level, feedback, env ?? Flat, output);

    private static double[] Render(FmOperator[] ops, params FmLink[] links)
    {
        double[] left = new double[Frames], right = new double[Frames];
        FmOperators.AddInto(new FmSpec(ops, links), i => new FmFrame(69, i, long.MaxValue, 127, 69), Frames, Rate, left, right);
        Assert.Equal(left, right);
        return left;
    }

    // the phase as the engine keeps it, in turns: summed per frame and wrapped
    private static double[] Turns(double hz)
    {
        double[] turns = new double[Frames];
        double p = 0;
        for (int i = 0; i < Frames; i++)
        {
            turns[i] = p;
            p += hz / Rate;
            p -= Math.Floor(p);
        }

        return turns;
    }

    private static double[] Phase(double hz) => [.. Turns(hz).Select(p => 2 * Math.PI * p)];

    private static double[] Wave(double[] phase, Func<int, double>? modulation = null) =>
        [.. phase.Select((p, i) => EngineMath.Sin(p + (modulation?.Invoke(i) ?? 0)))];

    [Fact]
    public void Ratio_fixed_frequency_and_output()
    {
        Assert.Equal(Wave(Phase(440)), Render([Op(output: 1), Op()]));
        Assert.Equal(Wave(Phase(1320)), Render([Op(ratio: 3, output: 1), Op()]));
        Assert.Equal(Wave(Phase(100)), Render([Op(ratio: 3, hz: 100, output: 1), Op()]));
        Assert.Equal(Wave(Phase(440)).Select(x => 0.25 * x), Render([Op(output: 0.25), Op()]));
    }

    [Fact]
    public void A_connection_from_a_higher_operator_arrives_in_the_same_frame_and_one_from_a_lower_a_frame_later()
    {
        double[] modulator = Wave(Phase(880));
        Assert.Equal(Wave(Phase(440), i => 2 * modulator[i]), Render([Op(output: 1), Op(ratio: 2)], new FmLink(1, 0, 2)));
        Assert.Equal(Wave(Phase(440), i => i == 0 ? 0 : 2 * modulator[i - 1]), Render([Op(ratio: 2), Op(output: 1)], new FmLink(0, 1, 2)));
    }

    [Fact]
    public void A_matrix_takes_a_chain_and_two_modulators()
    {
        FmOperator[] ops = [Op(output: 1), Op(ratio: 2), Op(ratio: 3)];
        double[] third = Wave(Phase(1320));
        double[] second = Wave(Phase(880), i => 1.5 * third[i]);
        Assert.Equal(Wave(Phase(440), i => second[i]), Render(ops, new FmLink(2, 1, 1.5), new FmLink(1, 0, 1)));
        double[] plain = Wave(Phase(880));
        Assert.Equal(Wave(Phase(440), i => plain[i] + (0.5 * third[i])), Render(ops, new FmLink(1, 0, 1), new FmLink(2, 0, 0.5)));
    }

    [Fact]
    public void Feedback_is_the_mean_of_the_last_two_samples()
    {
        double[] phase = Phase(440), expected = new double[Frames];
        for (int i = 0; i < Frames; i++)
            expected[i] = EngineMath.Sin(phase[i] + (1.2 * ((i > 0 ? expected[i - 1] : 0) + (i > 1 ? expected[i - 2] : 0)) / 2));
        Assert.Equal(expected, Render([Op(output: 1, feedback: 1.2), Op()]));
    }

    [Fact]
    public void The_level_scales_what_is_heard_and_what_modulates()
    {
        Assert.Equal(Wave(Phase(440)).Select(x => x * 0.5), Render([Op(output: 1, level: 0.5), Op()]));
        double[] modulator = [.. Wave(Phase(880)).Select(x => x * 0.5)];
        Assert.Equal(Wave(Phase(440), i => 2 * modulator[i]), Render([Op(output: 1), Op(ratio: 2, level: 0.5)], new FmLink(1, 0, 2)));
    }

    [Fact]
    public void Ring_and_amplitude_connections_are_the_rules_of_the_oscillators()
    {
        double[] carrier = Wave(Phase(440)), modulator = Wave(Phase(880));
        Assert.Equal(carrier.Select((x, i) => x * RingMod.Gain(modulator[i], 0.75)), Render([Op(output: 1), Op(ratio: 2)], new FmLink(1, 0, 0.75, "ring")));
        Assert.Equal(
            carrier.Select((x, i) => x * RingMod.Gain((modulator[i] + 1) / 2, 0.75)),
            Render([Op(output: 1), Op(ratio: 2)], new FmLink(1, 0, 0.75, "amplitude")));
    }

    [Fact]
    public void A_frequency_connection_moves_the_frequency_by_the_index_times_the_modulator_frequency()
    {
        double[] modulator = Wave(Phase(880)), expected = new double[Frames];
        double p = 0;
        for (int i = 0; i < Frames; i++)
        {
            expected[i] = EngineMath.Sin(2 * Math.PI * p);
            p += (440 + (1.5 * 880 * modulator[i])) / Rate;
            p -= Math.Floor(p);
        }

        Assert.Equal(expected, Render([Op(output: 1), Op(ratio: 2)], new FmLink(1, 0, 1.5, "frequency")));
    }

    [Fact]
    public void An_operator_goes_to_the_buffers_of_its_filter_or_past_the_filters()
    {
        FmSpec fm = new([Op(output: 1) with { Filter = "2" }, Op(ratio: 2, output: 0.5) with { Filter = "off" }], []);
        double[] l = new double[Frames], r = new double[Frames], l2 = new double[Frames], r2 = new double[Frames], dl = new double[Frames], dr = new double[Frames];
        FmOperators.AddInto(fm, i => new FmFrame(69, i, long.MaxValue, 127, 69), Frames, Rate, l, r, l2, r2, dl, dr);
        Assert.All(l, x => Assert.Equal(0, x));
        Assert.Equal(Wave(Phase(440)), l2);
        Assert.Equal(Wave(Phase(880)).Select(x => 0.5 * x), dl);
        Assert.Equal(l2, r2);
        Assert.Equal(dl, dr);
    }

    [Fact]
    public async Task In_the_synth_an_operator_can_feed_either_filter_or_none()
    {
        const string Ops = "  op 1 { output 100 % }\n  op 2 { ratio 2 }\n  link 1 { from 2  to 1 }\n";
        const string Split = "  filters { routing split }\n  filter 1 { type lowpass  cutoff 200 Hz }\n  filter 2 { type highpass  cutoff 3000 Hz }\n";
        byte[] bare = await Build(Ops);
        byte[] one = await Build(Ops + Split);
        byte[] two = await Build(Ops.Replace("output 100 %", "output 100 %  filter 2", StringComparison.Ordinal) + Split);
        byte[] off = await Build(Ops.Replace("output 100 %", "output 100 %  filter off", StringComparison.Ordinal) + Split);
        Assert.Equal(bare, off);
        Assert.NotEqual(bare, one);
        Assert.NotEqual(one, two);
        await Assert.ThrowsAsync<AmpleException>(() => Build("  op 1 { output 100 % }\n  op 2 { filter 2 }\n"));
    }

    [Theory]
    [InlineData("triangle")]
    [InlineData("saw")]
    [InlineData("saw-down")]
    [InlineData("square")]
    [InlineData("pulse")]
    [InlineData("wavetable")]
    public void A_periodic_wave_is_the_wave_of_the_oscillators_and_takes_phase_modulation(string wave)
    {
        Wavetable? table = wave == "wavetable" ? Wavetable.Named("basic") : null;
        double[] turns = Turns(440), modulator = Wave(Phase(880));
        double At(double p) => Oscillators.Shape(wave, p - Math.Floor(p), 440.0 / Rate, table, true, 30, 0);
        FmOperator op = Op(output: 1) with { Wave = wave, PulseWidth = 30 };
        Assert.Equal(turns.Select(At).ToArray(), Render([op]));
        double[] moved = [.. turns.Select((p, i) => At(p + (modulator[i] / (2 * Math.PI))))];
        Assert.Equal(moved, Render([op, Op(ratio: 2)], new FmLink(1, 0, 1)));
    }

    [Fact]
    public void A_sample_operator_plays_the_recording_and_noise_is_seeded()
    {
        double[] data = [.. Enumerable.Range(0, 1000).Select(i => i % 100 / 100.0)];
        double[] l = new double[Frames], r = new double[Frames];
        FmOperators.AddInto(
            new FmSpec([Op(output: 1) with { Wave = "sample", RootNote = 69 }], []), i => new FmFrame(69, i, long.MaxValue, 127, 69), Frames, Rate, l, r,
            samples: new Dictionary<int, SampleRecording> { [0] = new(data, Rate) });
        Assert.Equal(data.Take(Frames), l);
        FmOperator noise = Op(output: 1) with { Wave = "white" };
        Assert.Equal(Render([noise]), Render([noise]));
        Assert.Contains(Render([noise]), x => x > 0.5);
    }

    [Fact]
    public void A_start_phase_moves_the_wave_and_one_operator_is_enough()
    {
        Assert.Equal(EngineMath.Sin(2 * Math.PI * 0.25), Render([Op(output: 1) with { Phase = 90 }])[0]);
        Assert.Equal(8, FmOperators.MaxOperators);
        Assert.Equal(Wave(Phase(440)), Render([Op(output: 1)]));
    }

    [Fact]
    public void The_files_a_synth_names_are_listed_once()
    {
        BlockNode block = Parse(Song("  osc 1 { wave sample  sample b.wav }\n  op 1 { wave wavetable  table a.wav }\n  op 2 { wave sample  sample b.wav }\n"))
            .Blocks.Single(b => b.Name == "lead");
        Assert.Equal(["a.wav", "b.wav"], SynthFiles.Of(block));
    }

    [Theory]
    [InlineData(60, -6, 6, "exponential", 0)]
    [InlineData(48, -6, 6, "exponential", -6)]
    [InlineData(36, -6, 6, "exponential", -12)]
    [InlineData(72, -6, 6, "exponential", 6)]
    [InlineData(66, 0, -12, "exponential", -6)]
    public void Keyboard_scaling_changes_the_level_per_octave_from_the_break(int note, double low, double high, string curve, double db)
    {
        FmOperator op = Op() with { KeyLow = low, KeyHigh = high, KeyLowCurve = curve, KeyHighCurve = curve };
        Assert.Equal(EngineMath.Exp10(db / 20), FmOperators.KeyGain(op, note), 12);
    }

    [Fact]
    public void Linear_keyboard_scaling_takes_the_same_step_every_octave_and_stays_in_its_bounds()
    {
        FmOperator op = Op() with { KeyHigh = -6, KeyHighCurve = "linear", KeyBreak = 48 };
        double step = EngineMath.Exp10(-6 / 20.0) - 1;
        Assert.Equal(1 + step, FmOperators.KeyGain(op, 60));
        Assert.Equal(0, FmOperators.KeyGain(op, 96));
        Assert.Equal(1, FmOperators.KeyGain(op, 36));
        Assert.Equal(FmOperators.MaxKeyGain, FmOperators.KeyGain(Op() with { KeyHigh = 24 }, 127));
    }

    [Fact]
    public void Keyboard_scaling_and_velocity_scale_what_is_heard_and_what_modulates()
    {
        double half = EngineMath.Exp10(-6 / 20.0);   // the voice plays note 69, an octave above the break
        FmOperator scaled = Op(ratio: 2) with { KeyBreak = 57, KeyHigh = -6 };
        double[] modulator = [.. Wave(Phase(880)).Select(x => x * half)];
        Assert.Equal(Wave(Phase(440), i => 2 * modulator[i]), Render([Op(output: 1), scaled], new FmLink(1, 0, 2)));
        double[] l = new double[Frames], r = new double[Frames];
        FmOperators.AddInto(
            new FmSpec([Op(output: 1, env: Flat with { VelocityAmount = 1 })], []), i => new FmFrame(69, i, long.MaxValue, 64, 69), Frames, Rate, l, r);
        double peak = 1 - (1 - (64 / 127.0));   // the envelope's own sum for a full velocity amount
        Assert.Equal(Wave(Phase(440)).Select(x => x * peak).ToArray(), l);
    }

    [Fact]
    public async Task The_synth_reads_the_keyboard_scaling_and_velocity_of_an_operator()
    {
        const string One = "  op 1 { output 100 % }\n";
        byte[] plain = await Build(One);
        Assert.NotEqual(plain, await Build("  op 1 { output 100 %  key-break 36  key-high -12 dB }\n"));
        Assert.NotEqual(plain, await Build("  op 1 { output 100 %  key-break 96  key-low -12 dB  key-low-curve linear }\n"));
        Assert.NotEqual(plain, await Build("  op 1 { output 100 %  velocity 100 % }\n"));
    }

    [Fact]
    public void Each_operator_has_its_own_envelope()
    {
        EnvelopeSpec rise = Flat with { Attack = 10, AttackCurve = "linear" };   // 160 frames
        double[] carrier = Wave(Phase(440));
        Assert.Equal(carrier.Select((x, i) => x * Math.Min(1, i / 160.0)), Render([Op(output: 1, env: rise), Op()]));
        double[] modulator = [.. Wave(Phase(880)).Select((x, i) => x * Math.Min(1, i / 160.0))];
        Assert.Equal(Wave(Phase(440), i => 2 * modulator[i]), Render([Op(output: 1), Op(ratio: 2, env: rise)], new FmLink(1, 0, 2)));
    }

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\nsynth lead {\n  from m.notes -> notes\n"
        + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private const string Two = "  op 1 { output 100 % }\n  op 2 { ratio 2  feedback 0.5  decay 200 ms  sustain 20 % }\n  link 1 { from 2  to 1  index 3 }\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static async Task<byte[]> Build(string body)
    {
        AmpleDocument doc = Parse(Song(body));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":60,\"velocity\":100},{\"bar\":1,\"beat\":2,\"beats\":1,\"pitch\":67,\"velocity\":90}]}");
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = notes }, 1, Path.GetTempPath());
        return (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data;
    }

    [Fact]
    public async Task The_synth_builds_operators_to_the_same_bytes_and_they_pass_its_filters()
    {
        byte[] a = await Build(Two);
        Assert.Equal(a, await Build(Two));
        Assert.Contains(StereoWav.Decode(a).Buffer.Left, s => Math.Abs(s) > 1000);
        Assert.NotEqual(a, await Build(Two.Replace("index 3", "index 1", StringComparison.Ordinal)));
        Assert.NotEqual(a, await Build(Two + "  filter 1 { type lowpass  model clean  cutoff 300 Hz }\n"));
        Assert.NotEqual(a, await Build(Two + "  osc 1 { wave saw }\n"));
    }

    [Theory]
    [InlineData("  op 1 { output 100 % }\n  op 9 { }\n", "1 to 2")]
    [InlineData("  op 1 { output 100 %  wave sample }\n", "needs a sample")]
    [InlineData("  op 1 { output 100 %  wave white  ratio 2 }\n", "noise has no ratio")]
    [InlineData("  op 1 { output 100 %  wave pink }\n  op 2 { }\n  link 1 { from 2  to 1 }\n", "noise has no phase")]
    [InlineData("  link 1 { from 2  to 1 }\n", "1 to 8 operators")]
    [InlineData("  op 1 { }\n  op 2 { }\n", "no operator is heard")]
    [InlineData("  op 1 { output 100 % }\n  op 3 { }\n", "1 to 2")]
    [InlineData("  op 1 { output 100 % }\n  op 2 { }\n  link 1 { from 3  to 1 }\n", "number of an operator")]
    [InlineData("  op 1 { output 100 % }\n  op 2 { }\n  link 1 { from 2  to 2 }\n", "feedback")]
    [InlineData("  op 1 { output 100 % }\n  op 2 { }\n  link 1 { from 2  to 1 }\n  link 2 { from 2  to 1 }\n", "written twice")]
    [InlineData("  op 1 { output 200 % }\n  op 2 { }\n", "outside")]
    [InlineData("  op 1 { output 100 % }\n  op 2 { }\n  link 1 { from 2  to 1  type ring  index 2 }\n", "takes depth")]
    [InlineData("  op 1 { output 100 % }\n  op 2 { }\n  link 1 { from 2  to 1  depth 50 % }\n", "takes index")]
    public async Task What_cannot_be_played_is_a_build_error(string body, string message)
    {
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => Build(body));
        Assert.Equal("AMP5351", e.DiagnosticCode);
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_language_knows_the_sections()
    {
        Assert.Contains(Parse(Song("  op 1 { ration 2 }\n")).Diagnostics, d => d.Code == "AMP1125");
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string text = Song("  op 1 { output 100 %  }\n");
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec);
        string[] lines = text.Split('\n');
        int line = Array.FindIndex(lines, l => l.Contains("op 1 {", StringComparison.Ordinal)) + 1;
        Assert.Contains(Queries.CompletionAt(doc, EngineRig.Spec, line, lines[line - 1].IndexOf('}', StringComparison.Ordinal) + 1), c => c.Label == "ratio");
        Assert.Contains("op1.output", Queries.HoverAt(doc, EngineRig.Spec, line, lines[line - 1].IndexOf("output", StringComparison.Ordinal) + 2) ?? string.Empty, StringComparison.Ordinal);
    }
}
