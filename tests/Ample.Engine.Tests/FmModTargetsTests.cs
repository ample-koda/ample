using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>FM operators and links as destinations of the modulation matrix: op1.level, output, ratio, feedback, detune and link1.index, depth.</summary>
public sealed class FmModTargetsTests
{
    private const int Rate = 16000;
    private const int Frames = 400;

    private static readonly EnvelopeSpec Flat = new(Delay: 0, Attack: 0, Hold: 0, Decay: 0, Sustain: 1, Release: 0);

    private static double[] Render(FmSpec spec, Dictionary<string, double[]>? moves = null)
    {
        double[] left = new double[Frames], right = new double[Frames];
        FmOperators.AddInto(spec, i => new FmFrame(69, i, long.MaxValue, 127, 69), Frames, Rate, left, right, moves: moves);
        return left;
    }

    private static double[] Constant(double v) => [.. Enumerable.Repeat(v, Frames)];

    private static FmOperator Op(double ratio = 1, double output = 0, double feedback = 0, double level = 1) => new(ratio, 0, level, feedback, Flat, output);

    private static void Same(double[] expected, double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++) Assert.Equal(expected[i], actual[i], 9);
    }

    [Fact]
    public void An_operator_option_moved_by_the_matrix_is_the_option_with_that_value()
    {
        Same(Render(new FmSpec([Op(output: 1, level: 0.5)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.level"] = Constant(-0.5) }));
        Same(Render(new FmSpec([Op(output: 0.25)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.output"] = Constant(-0.75) }));
        Same(Render(new FmSpec([Op(output: 1, feedback: 2)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.feedback"] = Constant(0.25) }));
        Same(Render(new FmSpec([Op(ratio: 2, output: 1)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.ratio"] = Constant(0.25) }));
        Same(Render(new FmSpec([Op(ratio: 2, output: 1)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.detune"] = Constant(1) }));
    }

    [Fact]
    public void A_link_is_moved_by_its_number_and_an_operator_by_its_own()
    {
        FmOperator[] ops = [Op(output: 1), Op(ratio: 2)];
        Same(Render(new FmSpec(ops, [new FmLink(1, 0, 3, "phase", 3)])), Render(new FmSpec(ops, [new FmLink(1, 0, 1, "phase", 3)]), new() { ["link3.index"] = Constant(0.2) }));
        Same(Render(new FmSpec(ops, [new FmLink(1, 0, 0.5, "ring", 2)])), Render(new FmSpec(ops, [new FmLink(1, 0, 1, "ring", 2)]), new() { ["link2.depth"] = Constant(-0.5) }));
        // another link is not touched
        Same(Render(new FmSpec(ops, [new FmLink(1, 0, 1, "phase", 3)])), Render(new FmSpec(ops, [new FmLink(1, 0, 1, "phase", 3)]), new() { ["link4.index"] = Constant(1) }));
        Assert.NotEqual(Render(new FmSpec(ops, [new FmLink(1, 0, 1, "phase", 3)])), Render(new FmSpec(ops, [new FmLink(1, 0, 1, "phase", 3)]), new() { ["op2.level"] = Constant(-1) }));
    }

    [Fact]
    public void A_value_stays_inside_the_range_of_its_destination()
    {
        Same(Render(new FmSpec([Op(output: 1, level: 0)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.level"] = Constant(-5) }));
        Same(Render(new FmSpec([Op(output: 1)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.level"] = Constant(5) }));
        Same(Render(new FmSpec([Op(output: 1, feedback: 8)], [])), Render(new FmSpec([Op(output: 1)], []), new() { ["op1.feedback"] = Constant(9) }));
    }

    [Fact]
    public void The_destinations_are_found_by_their_numbers_and_refuse_a_missing_operator()
    {
        Assert.NotNull(ModDestinations.Find("op2.level", (0, 0, 8, 8), 2, 0));
        Assert.Null(ModDestinations.Find("op3.level", (0, 0, 8, 8), 2, 0));
        Assert.NotNull(ModDestinations.Find("link5.index", (0, 0, 8, 8), 2, 5));
        Assert.Null(ModDestinations.Find("link6.index", (0, 0, 8, 8), 2, 5));
        Assert.Null(ModDestinations.Find("op1.color", (0, 0, 8, 8), 2, 0));
        Assert.Null(ModDestinations.Find("op1.level", (0, 0, 8, 8)));
    }

    private static async Task<byte[]> Build(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(FmFrequencyTests.Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":2,\"pitch\":60,\"velocity\":100}]}");
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = notes }, 1, Path.GetTempPath());
        return (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data;
    }

    private const string Two = "  op 1 { output 100 % }\n  op 2 { ratio 2 }\n  link 3 { from 2  to 1  index 2 }\n";

    [Fact]
    public async Task The_synth_moves_an_operator_with_an_lfo_or_the_velocity_and_builds_the_same_bytes()
    {
        byte[] plain = await Build(Two);
        string[] mods =
        [
            "  lfo 1 { rate 3 Hz }\n  mod 1 { from lfo1  to op1.level  amount 50 % }\n",
            "  lfo 1 { rate 3 Hz }\n  mod 1 { from lfo1  to op2.ratio  amount 20 % }\n",
            "  lfo 1 { rate 3 Hz }\n  mod 1 { from lfo1  to link3.index  amount 100 % }\n",
            "  mod 1 { from velocity  to op1.feedback  amount 50 % }\n",
            "  mod 1 { from velocity  to op2.detune  amount 10 % }\n",
        ];
        foreach (string mod in mods)
        {
            byte[] moved = await Build(Two + mod);
            Assert.NotEqual(plain, moved);
            Assert.Equal(moved, await Build(Two + mod));
        }
    }

    [Theory]
    [InlineData("  mod 1 { from velocity  to op3.level }\n", "not a destination")]
    [InlineData("  mod 1 { from velocity  to link4.index }\n", "not a destination")]
    [InlineData("  mod 1 { from velocity  to op1.pitch }\n", "not a destination")]
    public async Task A_destination_that_does_not_exist_is_a_build_error(string mod, string message)
    {
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => Build(Two + mod));
        Assert.Equal("AMP5351", e.DiagnosticCode);
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }
}
