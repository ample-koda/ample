using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Curves on ratio, attack, release and makeup reach every path of the compressor 1.x, not only the plain one: the law (reduction db, mode nectar), a key
/// input and an automated threshold. Two bars of 2 s at 16 kHz (tempo 120). A curve that holds the default plays as the parameter left out;
/// auto(1:a, 2:a, 3:b) plays bar 1 as the fixed value a, and bar 2 differs from it.
/// </summary>
public sealed class CompressorCurvePathsTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;

    private static short[] Signal(double hz, double swell) =>
        [.. Enumerable.Range(0, 2 * Bar).Select(i => (short)Math.Round(14000 * Math.Abs(Math.Sin(Math.PI * i / (Rate * swell))) * Math.Sin(2 * Math.PI * hz * i / Rate)))];

    private static async Task<short[]> CompressAsync(string lines, bool keyed)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ncompressor c {\n" + lines + "}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(Signal(220, 0.25), Rate) };
        if (keyed) inputs["key"] = Wav.Encode(Signal(90, 0.4), Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, inputs, 7, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return ChannelAudio.Decode(audio).Buffer.Left;
    }

    private static short[] Part(short[] s, int from, int count) => [.. s.Skip(from).Take(count)];

    // a steady half-scale input (and key), 1 ms attack and 10 ms release: the gain has settled long before the middle of bar 2, where
    // auto(1:4, 2:4, 3:8) is a ratio of 6 and auto(1:0, 2:0, 3:12) a makeup of 6 dB
    private const short Half = 16384;
    private const int Middle = Bar + (Bar / 2);

    private static async Task<short[]> SteadyAsync(string lines, bool keyed)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ncompressor c {\n  attack 1 ms\n  release 10 ms\n" + lines + "}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        byte[] steady = Wav.Encode([.. Enumerable.Repeat(Half, 2 * Bar)], Rate);
        Dictionary<string, byte[]> inputs = new() { ["in"] = steady };
        if (keyed) inputs["key"] = steady;
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, inputs, 7, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return ChannelAudio.Decode(audio).Buffer.Left;
    }

    private static void Near(double expected, double actual, string what) =>
        Assert.True(Math.Abs(expected - actual) <= 3, FormattableString.Invariant($"{what}: expected {expected:F1}, got {actual}"));

    // the limit of -20 dB in 16-bit steps, and the plain law: what is over the limit is divided by the ratio
    private static readonly double Limit = 32768 * Math.Pow(10, -20 / 20.0);

    [Theory]
    [InlineData("key input", "  threshold -20 dB\n", true)]
    [InlineData("automated threshold", "  threshold auto(1:-20, 3:-20)\n", false)]
    public async Task A_ratio_curve_on_the_plain_law_gives_the_level_worked_out_by_hand(string path, string lines, bool keyed)
    {
        short[] s = await SteadyAsync(lines + "  ratio auto(1:4, 2:4, 3:8)\n", keyed);
        Near(Limit + ((Half - Limit) / 6), s[Middle], path + ", ratio 6");
    }

    [Theory]
    [InlineData("reduction db", false)]
    [InlineData("key input with reduction db", true)]
    public async Task A_ratio_curve_on_reduction_db_gives_the_level_worked_out_by_hand(string path, bool keyed)
    {
        // over the threshold by 20 log10(0.5) + 20 dB; a hard knee takes (1 - 1/6) of it away
        double over = (20 * Math.Log10(0.5)) + 20;
        short[] s = await SteadyAsync("  threshold -20 dB\n  reduction db\n  ratio auto(1:4, 2:4, 3:8)\n", keyed);
        Near(Half * Math.Pow(10, -over * (1 - (1 / 6.0)) / 20), s[Middle], path + ", ratio 6");
    }

    [Fact]
    public async Task A_makeup_curve_on_mode_nectar_gives_the_level_worked_out_by_hand()
    {
        // 6 dB of makeup on what the law leaves: twice the level and a little less (10^(6/20))
        short[] plain = await SteadyAsync("  threshold -20 dB\n  mode nectar\n", false);
        short[] curved = await SteadyAsync("  threshold -20 dB\n  mode nectar\n  makeup auto(1:0, 2:0, 3:12)\n", false);
        Near(plain[Middle] * Math.Pow(10, 6 / 20.0), curved[Middle], "mode nectar, makeup 6 dB");
    }

    public static TheoryData<string, string, bool, string, string, string, string> Cases()
    {
        (string Path, string Lines, bool Keyed)[] paths =
        [
            ("reduction db", "  threshold -20 dB\n  reduction db\n", false),
            ("mode nectar", "  threshold -20 dB\n  mode nectar\n", false),
            ("key input", "  threshold -20 dB\n", true),
            ("key input with reduction db", "  threshold -20 dB\n  reduction db\n", true),
            ("automated threshold", "  threshold auto(1:-20, 3:-20)\n", false),
        ];
        (string Name, string Default, string First, string Last)[] parameters =
        [
            ("ratio", "4", "2", "20"),
            ("attack", "10", "1", "200"),
            ("release", "120", "20", "1000"),
            ("makeup", "0", "0", "12"),
        ];
        TheoryData<string, string, bool, string, string, string, string> data = [];
        foreach ((string path, string lines, bool keyed) in paths)
        {
            foreach ((string name, string fallback, string first, string last) in parameters) data.Add(path, lines, keyed, name, fallback, first, last);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_curve_reaches_every_path(string path, string lines, bool keyed, string name, string fallback, string first, string last)
    {
        short[] omitted = await CompressAsync(lines, keyed);
        Assert.True(omitted.SequenceEqual(await CompressAsync(lines + $"  {name} auto(1:{fallback}, 3:{fallback})\n", keyed)), $"{path}: the default as a curve");
        short[] curved = await CompressAsync(lines + $"  {name} auto(1:{first}, 2:{first}, 3:{last})\n", keyed);
        short[] atFirst = await CompressAsync(lines + $"  {name} {first}\n", keyed);
        Assert.True(Part(atFirst, 0, Bar).SequenceEqual(Part(curved, 0, Bar)), $"{path}: bar 1 holds {name} {first}");
        Assert.False(Part(atFirst, Bar + (Bar / 2), Bar / 2).SequenceEqual(Part(curved, Bar + (Bar / 2), Bar / 2)), $"{path}: the {name} curve moves in bar 2");
    }
}
