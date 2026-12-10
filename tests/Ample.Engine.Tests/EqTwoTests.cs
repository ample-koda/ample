using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The eq 2.0 (plan instrument-depth M13): a Q for each band, the centre of the mid band and the output gain, as measured gains.</summary>
public sealed class EqTwoTests
{
    private const int Rate = 16000;
    private const int Frames = 2 * Rate;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\neq e {\n" + body + "}\n\nmaster out {\n  from e.audio -> audio\n}\n";

    private static async Task<double> GainDb(string body, double hz, double amp = 8000)
    {
        short[] tone = new short[Frames];
        for (int i = 0; i < Frames; i++) tone[i] = (short)Math.Round(amp * Math.Sin(2 * Math.PI * hz * i / Rate));
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "e");
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(tone, tone), Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["eq"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "eq").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        short[] o = StereoWav.Decode(audio).Buffer.Left;
        double a = 0, b = 0;
        for (int i = Frames / 2; i < Frames; i++)
        {
            a += (double)o[i] * o[i];
            b += (double)tone[i] * tone[i];
        }

        return 10 * Math.Log10(a / b);
    }

    [Fact]
    public async Task The_bands_are_shelves_and_a_peak_with_their_own_Q()
    {
        Assert.InRange(await GainDb("  mid 6 dB\n  mid { hz 1000 Hz  q 0.8 }\n", 1000), 5.8, 6.2);
        double wide = await GainDb("  mid 6 dB\n  mid { hz 1000 Hz  q 0.8 }\n", 2000), narrow = await GainDb("  mid 6 dB\n  mid { hz 1000 Hz  q 4 }\n", 2000);
        Assert.True(wide > narrow + 1.5, $"{wide} vs {narrow}");
        double flat = await GainDb("  low 6 dB\n  low_hz 400 Hz\n  low { q 0.7071 }\n", 300), bump = await GainDb("  low 6 dB\n  low_hz 400 Hz\n  low { q 3 }\n", 300);
        Assert.True(Math.Abs(bump - flat) > 1.0, $"{bump} vs {flat}");
        Assert.InRange(await GainDb("  high 6 dB\n  high_hz 3000 Hz\n  high { q 0.7071 }\n", 7000), 5.0, 6.2);
    }

    [Fact]
    public async Task The_mid_band_sits_halfway_between_the_corners_without_a_mid_hz_and_the_output_gain_follows_the_bands()
    {
        Assert.InRange(await GainDb("  mid 6 dB\n  low_hz 250 Hz\n  high_hz 4000 Hz\n  mid { q 2 }\n", 1000), 5.8, 6.2);
        Assert.InRange(await GainDb("  mid 6 dB\n  mid { hz 1000 Hz }\n  output { gain -6 dB }\n", 1000, 4000), -0.3, 0.3);
        Assert.InRange(await GainDb("  output { gain 4 dB }\n", 300, 4000), 3.95, 4.05);
    }

    [Fact]
    public async Task A_gain_curve_is_followed()
    {
        double up = await GainDb("  mid auto(1:0, 2:0)\n  mid { hz 1000 Hz }\n", 1000);
        Assert.InRange(up, -0.05, 0.05);
    }

    [Theory]
    [InlineData("  low 6 dB\n  low_hz 400 Hz\n  output { gain 0 dB }\n", "  low { gain 6 dB  hz 400 Hz }\n", 300)]
    [InlineData("  high -5 dB\n  high_hz 5000 Hz\n  output { gain 0 dB }\n", "  high { gain -5 dB  hz 5000 Hz }\n", 7000)]
    [InlineData("  mid 4 dB\n  output { gain 0 dB }\n", "  mid { gain 4 dB }\n", 1000)]
    public async Task A_band_section_gives_the_same_sound_as_the_flat_options(string flat, string section, double hz) =>
        Assert.Equal(await GainDb(flat, hz), await GainDb(section, hz));

    [Fact]
    public async Task The_Q_of_a_band_can_follow_a_curve()
    {
        double still = await GainDb("  mid 6 dB\n  mid { hz 2000 Hz  q 0.8 }\n", 4000);
        double moving = await GainDb("  mid 6 dB\n  mid { hz 2000 Hz  q auto(1:0.8, 2:0.8) }\n", 4000);
        Assert.Equal(still, moving);
        double narrow = await GainDb("  mid 6 dB\n  mid { hz 2000 Hz  q auto(1:6, 2:6) }\n", 4000);
        Assert.True(narrow < still - 1, "a narrow band lets the tone at twice its centre pass");
    }
}
