using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>FM operators: coarse, fine and detune, and the DX7 algorithms, read from a synth block with exact values.</summary>
public sealed class FmFrequencyTests
{
    internal static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\nsynth lead {\n  from m.notes -> notes\n"
        + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    internal static FmSpec Fm(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "lead");
        return SynthPatchReader.Read("lead", block.Sections, EngineRig.Spec.Templates["synth"].Sections, 44100, -6, out _, SampleMath.Legacy).Fm!;
    }

    [Fact]
    public void Coarse_and_fine_make_the_ratio_the_way_a_dx7_does()
    {
        Assert.Equal(3, Fm("  op 1 { output 100 %  coarse 3 }\n").Operators[0].Ratio);
        Assert.Equal(0.5, Fm("  op 1 { output 100 %  coarse 0 }\n").Operators[0].Ratio);
        Assert.Equal(4.5, Fm("  op 1 { output 100 %  coarse 3  fine 50 }\n").Operators[0].Ratio, 12);
        Assert.Equal(1.99, Fm("  op 1 { output 100 %  coarse 1  fine 99 }\n").Operators[0].Ratio, 12);
        Assert.Equal(1, Fm("  op 1 { output 100 % }\n").Operators[0].Ratio);
    }

    [Fact]
    public void Detune_moves_the_ratio_and_a_fixed_frequency_by_cents()
    {
        Assert.Equal(2 * EngineMath.Exp2(1200 / 1200.0), Fm("  op 1 { output 100 %  ratio 2  detune 1200 cents }\n").Operators[0].Ratio, 12);
        Assert.Equal(4, Fm("  op 1 { output 100 %  ratio 2  detune 1200 cents }\n").Operators[0].Ratio, 12);
        Assert.Equal(220, Fm("  op 1 { output 100 %  fixed 440 Hz  detune -1200 cents }\n").Operators[0].FixedHz, 12);
        Assert.Equal(3 * EngineMath.Exp2(-50 / 1200.0), Fm("  op 1 { output 100 %  coarse 3  detune -50 cents }\n").Operators[0].Ratio, 12);
    }

    private const string SixOps = "  op 1 { }\n  op 2 { }\n  op 3 { }\n  op 4 { }\n  op 5 { }\n  op 6 { }\n";

    // the flags of the 32 algorithms as the original firmware keeps them, one byte per operator, operator 6 first:
    // 0x01 and 0x02 write bus 1 or 2, 0x04 adds (0x04 alone: heard), 0x10 and 0x20 read bus 1 or 2, 0x40 takes feedback, 0x80 gives it
    private static readonly int[][] Flags =
    [
        [0xc1, 0x11, 0x11, 0x14, 0x01, 0x14],
        [0x01, 0x11, 0x11, 0x14, 0xc1, 0x14],
        [0xc1, 0x11, 0x14, 0x01, 0x11, 0x14],
        [0x41, 0x11, 0x94, 0x01, 0x11, 0x14],
        [0xc1, 0x14, 0x01, 0x14, 0x01, 0x14],
        [0x41, 0x94, 0x01, 0x14, 0x01, 0x14],
        [0xc1, 0x11, 0x05, 0x14, 0x01, 0x14],
        [0x01, 0x11, 0xc5, 0x14, 0x01, 0x14],
        [0x01, 0x11, 0x05, 0x14, 0xc1, 0x14],
        [0x01, 0x05, 0x14, 0xc1, 0x11, 0x14],
        [0xc1, 0x05, 0x14, 0x01, 0x11, 0x14],
        [0x01, 0x05, 0x05, 0x14, 0xc1, 0x14],
        [0xc1, 0x05, 0x05, 0x14, 0x01, 0x14],
        [0xc1, 0x05, 0x11, 0x14, 0x01, 0x14],
        [0x01, 0x05, 0x11, 0x14, 0xc1, 0x14],
        [0xc1, 0x11, 0x02, 0x25, 0x05, 0x14],
        [0x01, 0x11, 0x02, 0x25, 0xc5, 0x14],
        [0x01, 0x11, 0x11, 0xc5, 0x05, 0x14],
        [0xc1, 0x14, 0x14, 0x01, 0x11, 0x14],
        [0x01, 0x05, 0x14, 0xc1, 0x14, 0x14],
        [0x01, 0x14, 0x14, 0xc1, 0x14, 0x14],
        [0xc1, 0x14, 0x14, 0x14, 0x01, 0x14],
        [0xc1, 0x14, 0x14, 0x01, 0x14, 0x04],
        [0xc1, 0x14, 0x14, 0x14, 0x04, 0x04],
        [0xc1, 0x14, 0x14, 0x04, 0x04, 0x04],
        [0xc1, 0x05, 0x14, 0x01, 0x14, 0x04],
        [0x01, 0x05, 0x14, 0xc1, 0x14, 0x04],
        [0x04, 0xc1, 0x11, 0x14, 0x01, 0x14],
        [0xc1, 0x14, 0x01, 0x14, 0x04, 0x04],
        [0x04, 0xc1, 0x11, 0x14, 0x04, 0x04],
        [0xc1, 0x14, 0x04, 0x04, 0x04, 0x04],
        [0xc4, 0x04, 0x04, 0x04, 0x04, 0x04],
    ];

    private static (List<int> Carriers, List<(int, int)> Links, int FeedbackFrom, int FeedbackTo) Decode(int[] flags)
    {
        List<int>[] bus = [[], [], []];
        List<int> carriers = [];
        List<(int, int)> links = [];
        int from = 0, to = 0;
        for (int i = 0; i < 6; i++)
        {
            int op = 6 - i, f = flags[i], read = (f & 0x10) != 0 ? 1 : (f & 0x20) != 0 ? 2 : 0, write = f & 3;
            if (read > 0) links.AddRange(bus[read].Select(m => (m, op)));
            if ((f & 0x80) != 0) from = op;
            if ((f & 0x40) != 0) to = op;
            if (write == 0) carriers.Add(op);
            else bus[write] = (f & 4) != 0 ? [.. bus[write], op] : [op];
        }

        return ([.. carriers.Order()], links, from, to);
    }

    [Fact]
    public void The_32_algorithms_are_the_connection_schemes_of_the_original()
    {
        Assert.Equal(32, DxAlgorithm.All.Count);
        for (int n = 1; n <= 32; n++)
        {
            (List<int> carriers, List<(int, int)> links, int from, int to) = Decode(Flags[n - 1]);
            DxAlgorithm a = DxAlgorithm.All[n - 1];
            Assert.Equal(n, a.Number);
            Assert.Equal(carriers, a.Carriers.Order());
            Assert.Equal(links.Order(), a.Links.Order());
            Assert.Equal((from, to), (a.FeedbackFrom, a.FeedbackTo));
            Assert.All(a.Links, l => Assert.True(l.From > l.To, $"algorithm {n}: a modulation goes from a higher to a lower operator"));
        }

        Assert.Equal([1, 3], DxAlgorithm.All[0].Carriers);
        Assert.Equal([1, 2, 3, 4, 5, 6], DxAlgorithm.All[31].Carriers);
        Assert.Equal([(6, 5), (5, 4), (4, 3), (2, 1)], DxAlgorithm.All[0].Links);
    }

    [Fact]
    public void An_algorithm_makes_the_connections_and_lets_the_carriers_be_heard()
    {
        FmSpec fm = Fm(SixOps + "  algorithm { number 5  index 2 }\n");
        Assert.Equal([(1, 0), (3, 2), (5, 4)], fm.Links.Select(l => (l.From, l.To)).OrderBy(p => p.From));
        Assert.All(fm.Links, l => Assert.Equal((2.0, "phase"), (l.Amount, l.Type)));
        Assert.Equal([1.0, 0, 1, 0, 1, 0], fm.Operators.Select(o => o.Output));
        // an operator that says its own output keeps it
        fm = Fm(SixOps.Replace("op 1 { }", "op 1 { output 25 % }", StringComparison.Ordinal) + "  algorithm { number 5 }\n");
        Assert.Equal(0.25, fm.Operators[0].Output);
        Assert.Equal(1, fm.Links[0].Amount);
        for (int n = 1; n <= 32; n++)
        {
            FmSpec each = Fm(SixOps + $"  algorithm {{ number {n} }}\n");
            Assert.Equal(DxAlgorithm.All[n - 1].Carriers.Select(c => c - 1).Order(), each.Operators.Select((o, i) => (o, i)).Where(p => p.o.Output > 0).Select(p => p.i));
        }
    }

    [Fact]
    public void A_feedback_from_another_operator_is_a_connection_with_the_depth_of_the_feedback_option()
    {
        // algorithm 4: operator 4 feeds back into operator 6; algorithm 1: operator 6 into itself
        FmSpec fm = Fm(SixOps.Replace("op 6 { }", "op 6 { feedback 3 }", StringComparison.Ordinal) + "  algorithm { number 4 }\n");
        Assert.Contains(new FmLink(3, 5, 3), fm.Links);
        Assert.Equal(0, fm.Operators[5].Feedback);
        fm = Fm(SixOps.Replace("op 6 { }", "op 6 { feedback 3 }", StringComparison.Ordinal) + "  algorithm { number 1 }\n");
        Assert.Equal(3, fm.Operators[5].Feedback);
        Assert.DoesNotContain(fm.Links, l => l.From == l.To);
    }

    [Theory]
    [InlineData("  op 1 { output 100 % }\n  op 2 { }\n  algorithm { number 1 }\n", "write op 1 to op 6")]
    [InlineData("  op 1 { }\n  op 2 { }\n  op 3 { }\n  op 4 { }\n  op 5 { }\n  op 6 { }\n  algorithm { number 33 }\n", "outside")]
    [InlineData("  op 1 { }\n  op 2 { }\n  op 3 { }\n  op 4 { }\n  op 5 { }\n  op 6 { }\n  algorithm { number 1.5 }\n", "whole number")]
    [InlineData("  op 1 { }\n  op 2 { }\n  op 3 { }\n  op 4 { }\n  op 5 { wave white }\n  op 6 { }\n  algorithm { number 1 }\n", "noise")]
    [InlineData("  op 1 { }\n  op 2 { }\n  op 3 { }\n  op 4 { }\n  op 5 { }\n  op 6 { }\n  algorithm { number 1 }\n  link 1 { from 6  to 5 }\n", "written twice")]
    public void An_algorithm_that_cannot_be_used_is_an_error(string body, string message)
    {
        AmpleException e = Assert.Throws<AmpleException>(() => Fm(body));
        Assert.Equal("AMP5351", e.DiagnosticCode);
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_drawn_wave_is_one_cycle_from_the_points()
    {
        FmOperator op = Fm("  op 1 { output 100 %  wave drawn  points 0 100 0 -100% }\n").Operators[0];
        Assert.Equal("wavetable", op.Wave);
        Assert.Equal([0, 1, 0, -1], op.Drawn!);
        Assert.Equal([1, -0.5], Fm("  op 1 { output 100 %  wave drawn  points 100,-50 }\n").Operators[0].Drawn!);
        Assert.Null(Fm("  op 1 { output 100 % }\n").Operators[0].Drawn);
    }

    [Fact]
    public void A_drawn_sine_sounds_like_the_sine_and_a_drawn_square_is_flat_on_top()
    {
        const int rate = 16000, frames = 400;
        double[] Render(FmOperator op)
        {
            double[] left = new double[frames], right = new double[frames];
            FmOperators.AddInto(new FmSpec([op], []), i => new FmFrame(69, i, long.MaxValue, 127, 69), frames, rate, left, right);
            return left;
        }

        EnvelopeSpec flat = new(Delay: 0, Attack: 0, Hold: 0, Decay: 0, Sustain: 1, Release: 0);
        double[] sine = Render(new FmOperator(1, 0, 1, 0, flat, 1));
        double[] cycle = [.. Enumerable.Range(0, 256).Select(i => EngineMath.Sin(2 * Math.PI * i / 256))];
        double[] drawn = Render(new FmOperator(1, 0, 1, 0, flat, 1, Wave: "wavetable", Drawn: cycle));
        Assert.True(sine.Zip(drawn).Max(p => Math.Abs(p.First - p.Second)) < 1e-3);
        Assert.Equal(drawn, Render(new FmOperator(1, 0, 1, 0, flat, 1, Wave: "wavetable", Drawn: cycle)));
        // 440 Hz at 16 kHz: a period is 36.4 frames, the top of the square sits flat in the middle of its first half
        double[] square = Render(new FmOperator(1, 0, 1, 0, flat, 1, Wave: "wavetable", Drawn: [.. Enumerable.Repeat(1.0, 128), .. Enumerable.Repeat(-1.0, 128)]));
        Assert.All(square[6..12], v => Assert.InRange(v, 0.9, 1.1));
        Assert.All(square[24..30], v => Assert.InRange(v, -1.1, -0.9));
    }

    [Theory]
    [InlineData("  op 1 { output 100 %  points 0 1 }\n", "goes with wave drawn")]
    [InlineData("  op 1 { output 100 %  wave drawn }\n", "at least 2")]
    [InlineData("  op 1 { output 100 %  wave drawn  points 50 }\n", "at least 2")]
    [InlineData("  op 1 { output 100 %  wave drawn  points 0 101 }\n", "not a value from -100 to 100")]
    [InlineData("  op 1 { output 100 %  wave drawn  points 0 x }\n", "not a value from -100 to 100")]
    public void A_drawn_wave_that_cannot_be_read_is_an_error(string body, string message)
    {
        AmpleException e = Assert.Throws<AmpleException>(() => Fm(body));
        Assert.Equal("AMP5351", e.DiagnosticCode);
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    private static double[] RenderQuality(string quality, double ratio, double index, int frames = 2048)
    {
        const int rate = 16000;
        EnvelopeSpec flat = new(Delay: 0, Attack: 0, Hold: 0, Decay: 0, Sustain: 1, Release: 0);
        FmOperator[] ops = [new FmOperator(1, 0, 1, 0, flat, 1, Quality: quality), new FmOperator(ratio, 0, 1, 0, flat, 0, Quality: quality)];
        double[] left = new double[frames], right = new double[frames];
        FmOperators.AddInto(new FmSpec(ops, index == 0 ? [] : [new FmLink(1, 0, index)]), i => new FmFrame(81, i, long.MaxValue, 127, 81), frames, rate, left, right);
        return left;
    }

    // the energy of a signal between two frequencies (naive DFT bins of a 2048-frame window at 16 kHz)
    private static double Band(double[] x, double fromHz, double toHz)
    {
        double sum = 0;
        for (int bin = (int)(fromHz * x.Length / 16000); bin <= (int)(toHz * x.Length / 16000); bin++)
        {
            double re = 0, im = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double a = 2 * Math.PI * bin * i / x.Length;
                re += x[i] * Math.Cos(a);
                im -= x[i] * Math.Sin(a);
            }

            sum += (re * re) + (im * im);
        }

        return sum;
    }

    [Fact]
    public void High_quality_keeps_a_plain_sine_and_takes_the_folded_sidebands_out_of_a_strong_modulation()
    {
        double[] plain = RenderQuality("normal", 1, 0), high = RenderQuality("high", 1, 0);
        Assert.True(plain.Zip(high).Skip(60).Take(1900).Max(p => Math.Abs(p.First - p.Second)) < 2e-3);
        // a note of 880 Hz modulated by 7 times that with an index of 6 has sidebands far above half the rate
        double[] normalFm = RenderQuality("normal", 7, 6), highFm = RenderQuality("high", 7, 6);
        Assert.NotEqual(normalFm, highFm);
        Assert.Equal(highFm, RenderQuality("high", 7, 6));
        Assert.True(Band(highFm, 7200, 7900) < Band(normalFm, 7200, 7900) * 0.5);
    }

    [Theory]
    [InlineData("  op 1 { output 100 %  fine 20 }\n", "fine goes with coarse")]
    [InlineData("  op 1 { output 100 %  coarse 2  ratio 2 }\n", "takes the place")]
    [InlineData("  op 1 { output 100 %  coarse 2  fixed 100 Hz }\n", "takes the place")]
    [InlineData("  op 1 { output 100 %  coarse 2.5 }\n", "whole number")]
    [InlineData("  op 1 { output 100 %  coarse 32 }\n", "outside")]
    [InlineData("  op 1 { output 100 %  detune 1300 cents }\n", "outside")]
    [InlineData("  op 1 { output 100 %  wave white  detune 5 cents }\n", "noise has no detune")]
    public void A_frequency_that_cannot_be_read_is_an_error(string body, string message)
    {
        AmpleException e = Assert.Throws<AmpleException>(() => Fm(body));
        Assert.Equal("AMP5351", e.DiagnosticCode);
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }
}
