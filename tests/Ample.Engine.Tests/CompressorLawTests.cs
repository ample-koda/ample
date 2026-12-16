using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The law path of the compressor 1.x (Effects.CompressLaw: mode nectar, reduction db, a knee) against levels worked out by hand:
/// a steady level of half scale, held long enough for the follower and the gain to settle.
/// </summary>
public sealed class CompressorLawTests
{
    private const int Rate = 44100;
    private const int Frames = 8820;
    private const short Half = 16384;

    private static async Task<short> Settled(string body, short[]? key = null)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ncompressor c {\n  ratio 4\n  attack 1 ms\n  release 10 ms\n" + body
            + "}\n\nmaster out {\n  from c.audio -> audio\n}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        short[] wave = [.. Enumerable.Repeat(Half, Frames)];
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(wave, Rate) };
        if (key is not null) inputs["key"] = Wav.Encode(key, Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return Wav.Decode(audio).Samples[^1];
    }

    // the reduction in dB of the compressor curve: over the threshold by `over` dB, ratio 4, a quadratic knee `knee` dB wide
    private static double Reduction(double over, double knee) =>
        knee > 0 && 2 * Math.Abs(over) <= knee ? 0.75 * (over + (knee / 2)) * (over + (knee / 2)) / (2 * knee) : 2 * over < -knee ? 0 : 0.75 * over;

    private static readonly double HalfDb = 20 * Math.Log10(0.5);

    private static void Near(double expected, short actual, string what) =>
        Assert.True(Math.Abs(expected - actual) <= 2, FormattableString.Invariant($"{what}: expected {expected:F1}, got {actual}"));

    [Fact]
    public async Task Reduction_db_lowers_the_level_over_the_threshold_by_the_ratio_in_db()
    {
        Near(Half * Math.Pow(10, -Reduction(HalfDb + 20, 0) / 20), await Settled("  threshold -20 dB\n  reduction db\n"), "hard corner");
        Near(Half * Math.Pow(10, -Reduction(HalfDb + 10, 24) / 20), await Settled("  threshold -10 dB\n  reduction db\n  knee 24 dB\n"), "inside a 24 dB knee");
    }

    // the knee is written in dB and read in dB (#2746: a knee of 3 dB read in another unit, 0.03 dB, is a hard corner): with the threshold at the level the corner
    // is rounded by ratio 4's reduction of 0.75 x (3 / 2)^2 / (2 x 3) = 0.28 dB; a hard corner gives none
    [Theory]
    [InlineData("  threshold -6.02 dB\n  reduction db\n  knee 3 dB\n")]
    [InlineData("  threshold -6.02 dB\n  reduction db\n  knee 3\n")]
    public async Task A_written_knee_is_read_in_db(string body)
    {
        double rounded = Half * Math.Pow(10, -Reduction(HalfDb + 6.02, 3) / 20);
        Assert.True(Half - rounded > 40, "the knee makes a difference worth hearing at this level");
        Near(rounded, await Settled(body), "knee 3 dB");
    }

    [Fact]
    public async Task A_knee_with_linear_reduction_lowers_the_amplitude_over_the_threshold()
    {
        // linear reduction: the part of the amplitude over the threshold (0.1) is divided by the ratio; the knee does not change it
        Near(Half * (0.1 + (0.4 / 4)) / 0.5, await Settled("  threshold -20 dB\n  knee 6 dB\n"), "knee 6 dB");
        Near(Half * (0.1 + (0.4 / 4)) / 0.5, await Settled("  threshold -20 dB\n  knee 18 dB\n"), "knee 18 dB");
    }

    [Fact]
    public async Task Mode_nectar_reads_the_threshold_1_25_db_lower_with_its_knee_and_makeup()
    {
        // the power of a steady level is its square: the same -6.02 dB; the threshold is read 1.25 dB lower
        Near(Half * Math.Pow(10, -Reduction(HalfDb + 21.25, 5.5) / 20), await Settled("  threshold -20 dB\n  mode nectar\n"), "5.5 dB knee");
        Near(Half * Math.Pow(10, -Reduction(HalfDb + 11.25, 24) / 20), await Settled("  threshold -10 dB\n  mode nectar\n  knee 24 dB\n"), "written knee");
        Near(Half * Math.Pow(10, (3 - Reduction(HalfDb + 21.25, 5.5)) / 20), await Settled("  threshold -20 dB\n  mode nectar\n  makeup 3 dB\n"), "makeup");
    }

    [Fact]
    public async Task Mode_nectar_follows_an_automated_threshold()
    {
        // a threshold curve that holds -40 dB: the limits path (Effects thresholdAutomated), read 1.25 dB lower; the written default would be -18 dB
        Near(Half * Math.Pow(10, -Reduction(HalfDb + 41.25, 5.5) / 20), await Settled("  threshold auto(1:-40, 2:-40)\n  mode nectar\n"), "automated threshold");
    }

    [Fact]
    public async Task Mode_nectar_with_a_key_reads_the_level_of_the_key_not_of_the_sound()
    {
        // a quiet key (-50 dBFS) leaves the loud sound alone; a loud key turns it down as its own level would
        const string Keyed = "  threshold -20 dB\n  mode nectar\n";
        Near(Half, await Settled(Keyed, [.. Enumerable.Repeat((short)100, Frames)]), "quiet key");
        Near(Half * Math.Pow(10, -Reduction(HalfDb + 21.25, 5.5) / 20), await Settled(Keyed, [.. Enumerable.Repeat(Half, Frames)]), "loud key");
    }
}
