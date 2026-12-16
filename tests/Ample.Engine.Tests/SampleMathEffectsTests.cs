using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The maths of granular, normalize, orbitkick, rewind, talkbox, trim and vocoder (#2515): ample 3 makes the samples with EngineMath, the word
/// ample-legacy-v0.2.2 gives the samples of ample 2 (the platform's functions), and math exact is what ample 3 does without the line.
/// </summary>
public sealed class SampleMathEffectsTests
{
    private const int Rate = 44100;

    // a sound with peaks, a pause and noise: every block below has something to work on in half a second
    private static short[] Sound(int seed)
    {
        Random random = new(seed);
        short[] s = new short[Rate / 2];
        for (int i = 0; i < s.Length; i++)
        {
            double t = (double)i / Rate, env = i % 5000 < 2500 ? 1 - ((i % 5000) / 2500.0) : 0.02;
            s[i] = (short)Math.Round(((0.6 * Math.Sin(2 * Math.PI * 220 * t)) + (0.2 * Math.Sin(2 * Math.PI * 1370 * t)) + (0.05 * ((random.NextDouble() * 2) - 1))) * env * 30000);
        }

        return s;
    }

    public static TheoryData<string, string> Blocks => new()
    {
        { "granular", "  grain 40 ms\n  density 60\n  pitch 7\n" },
        { "normalize", "  mode peak\n  peak -1.3 dB\n" },
        { "orbitkick", "  threshold 20 %\n  mix 60 %\n" },
        { "rewind", "  events at 0.1s scratch 0.08s back 0.05s; at 0.3s scratch 0.05s back -0.02s\n  smear 40 ms\n  brake 30 ms\n" },
        { "talkbox", "  gain 3 dB\n  limit on\n  ceiling 6 dB\n" },
        { "trim", "  threshold -31.7 dB\n  gap 20 ms\n" },
        { "vocoder", "  bands 16\n  shift 3\n  gain 2 dB\n" },
    };

    // the block goes to its renderer as written, with the song version on the request (as the build gives it)
    private static async Task<short[]> RenderAsync(string type, string lines, int version)
    {
        string song = "composition \"x\" { ample " + version + "  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + lines + "}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        Dictionary<string, byte[]> inputs = type switch
        {
            "talkbox" => new() { ["in"] = Wav.Encode(Sound(1), Rate), ["modulator"] = Wav.Encode(Sound(2), Rate) },
            "vocoder" => new() { ["carrier"] = Wav.Encode(Sound(1), Rate), ["modulator"] = Wav.Encode(Sound(2), Rate) },
            _ => new() { ["in"] = Wav.Encode(Sound(1), Rate) },
        };
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Rate * 2, 1, 1, new HashSet<int> { 1 }, inputs, 7, Path.GetTempPath())
        {
            AmpleVersion = version,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.First(o => o.Role == "out").Data).Buffer.Left;
    }

    [Theory]
    [MemberData(nameof(Blocks))]
    public async Task The_legacy_word_gives_the_samples_of_ample_2_and_ample_3_is_math_exact(string type, string lines)
    {
        short[] two = await RenderAsync(type, lines, 2);
        short[] legacy = await RenderAsync(type, lines + "  math " + MathReading.Legacy + "\n", AmpleVersions.Current);
        short[] three = await RenderAsync(type, lines, AmpleVersions.Current);
        short[] exact = await RenderAsync(type, lines + "  math exact\n", AmpleVersions.Current);

        Assert.Equal(two, legacy);
        Assert.Equal(three, exact);
        Assert.Equal(two, await RenderAsync(type, lines + "  math " + MathReading.Legacy + "\n", 2));
    }

    // on the 16-bit takes above the two maths give the same samples (they differ in the last bits of a double); before the rounding they differ,
    // so a core that ignored its maths would fail here
    [Fact]
    public void The_cores_of_orbitkick_and_vocoder_use_their_maths()
    {
        double[] Kick(SampleMath math)
        {
            OrbitKickCore core = new(Rate, 0.5, 0.5, 0.5, 0.5, 0.2f, 0.6f, math);
            short[] input = Sound(1);
            double[] made = new double[input.Length];
            for (int i = 0; i < input.Length; i++)
            {
                double l = input[i] / 32768.0, r = l;
                core.Next(ref l, ref r);
                made[i] = l;
            }

            return made;
        }

        Assert.NotEqual(Kick(SampleMath.Precise), Kick(SampleMath.Legacy));
        Assert.Equal(Kick(SampleMath.Precise), Kick(SampleMath.Of(name => name == "math" ? "exact" : string.Empty)));

        double[] voice = [.. Sound(2).Select(v => (double)v)];
        double[][] carrier = [[.. Sound(1).Select(v => (double)v)]];
        Vocoder.Settings settings = new(Bands: 16, ShiftSemitones: 3, GainDb: 2);
        Assert.NotEqual(Vocoder.Process(voice, carrier, Rate, settings with { Exact = true }, 7)[0], Vocoder.Process(voice, carrier, Rate, settings, 7)[0]);

        float[] talk = [.. Sound(2).Select(v => v / 32768f)], sound = [.. Sound(1).Select(v => v / 32768f)];
        TalkBox.Settings box = new(GainDb: 3);
        // the talkbox works in floats: its gain and window round to the same floats with both maths here, so its takes stay the same in ample 3
        Assert.Equal(TalkBox.Process(talk, sound, Rate, box with { Exact = true }), TalkBox.Process(talk, sound, Rate, box));
    }

    // trim turns its threshold into a whole sample level: for every thousandth of a dB it reads, both maths give the same level, so ample 3 cuts where ample 2 cut
    [Fact]
    public void Trim_finds_the_same_level_with_both_maths()
    {
        for (int milli = -90000; milli <= -6000; milli++)
        {
            double db = milli / 1000.0;
            Assert.Equal((int)Math.Clamp(32768 * SampleMath.Legacy.Pow(10, db / 20), 1, 32767), (int)Math.Clamp(32768 * SampleMath.Precise.Pow(10, db / 20), 1, 32767));
        }
    }

    // normalize turns the peak into one gain: the function itself is checked
    [Fact]
    public void Normalize_takes_its_dB_from_EngineMath_in_ample_3()
    {
        double peak = 12345;
        Assert.Equal(-1 - (20 * EngineMath.Log10(peak / 32768)), NormalizeRenderer.GainDb(peak, () => null, "peak", -1, -18, 48, true, SampleMath.Precise).Db);
        Assert.Equal(-1 - (20 * Math.Log10(peak / 32768)), NormalizeRenderer.GainDb(peak, () => null, "peak", -1, -18, 48, true, SampleMath.Legacy).Db);
    }
}
