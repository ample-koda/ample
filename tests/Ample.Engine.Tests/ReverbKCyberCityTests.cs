using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// kCyberCity (<c>room { model kcybercity }</c>) against the plugin: the unmodified Airwindows source (MIT) compiled with g++ (-O0 and -O2, -ffp-contract=off)
/// and run through <c>processDoubleReplacing</c> gives the pinned checksums of five settings bit for bit (the doubles of both sides of every frame).
/// </summary>
public sealed class ReverbKCyberCityTests
{
    // the test signal of the reference driver: 16-bit noise in four segments (full, half, quiet, a ramp), 40000 frames
    private static (double[] Left, double[] Right) Signal(int frames = 40000)
    {
        double[] l = new double[frames], r = new double[frames];
        uint a = 12345, b = 987654321;
        for (int n = 0; n < frames; n++)
        {
            a = (a * 1664525u) + 1013904223u;
            b = (b * 22695477u) + 1u;
            int seg = n / 3000 % 4;
            int vl = (int)((a >> 16) & 0xFFFF) - 32768, vr = (int)((b >> 16) & 0xFFFF) - 32768;
            if (seg == 1)
            {
                vl >>= 1;
                vr >>= 1;
            }
            else if (seg == 2)
            {
                vl >>= 5;
                vr >>= 5;
            }
            else if (seg == 3)
            {
                vl = ((n * 397) & 0xFFFF) - 32768;
                vr = ((n * 211) & 0xFFFF) - 32768;
            }

            if (vl == 0) vl = 1;
            if (vr == 0) vr = 1;
            l[n] = vl / 32768.0;
            r[n] = vr / 32768.0;
        }

        return (l, r);
    }

    // FNV-1a 64 over the bits of the left and the right double of every frame, as the driver does
    internal static string Hash(double[] l, double[] r)
    {
        ulong h = 14695981039346656037;
        void Add(double v)
        {
            ulong u = (ulong)BitConverter.DoubleToInt64Bits(v);
            for (int k = 0; k < 8; k++)
            {
                h ^= (u >> (8 * k)) & 0xff;
                h *= 1099511628211;
            }
        }

        for (int i = 0; i < l.Length; i++)
        {
            Add(l[i]);
            Add(r[i]);
        }

        return h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static (double[] Left, double[] Right) Run(int rate, double regen, double position, double dryWet)
    {
        (double[] l, double[] r) = Signal();
        ReverbKCyberCity.Model model = new();
        model.Set(regen, position, dryWet, rate);
        double[] yl = new double[l.Length], yr = new double[l.Length];
        for (int i = 0; i < l.Length; i++) (yl[i], yr[i]) = model.Next(l[i], r[i]);
        return (yl, yr);
    }

    // the numbers come from the plugin built with g++ 13 and a driver that feeds this signal as one block; web/lib/test holds the same numbers.
    // Made again with tools/airwindows-reference/kcybercity-ref.cpp (README.md there)
    [Theory]
    [InlineData(44100, 0.5, 1.0, 0.5, "edc5d460ab003fbf")]
    [InlineData(48000, 0.3, 0.7, 0.8, "77c35eb984a4bc20")]
    [InlineData(96000, 0.9, 0.2, 1.0, "83049464b7377320")]
    [InlineData(44100, 0.1, 1.0, 0.6, "df3f2326ed106fc6")]
    [InlineData(88200, 0.6, 0.5, 0.4, "dc305afb11e7c390")]
    public void The_port_gives_the_doubles_of_the_plugin_bit_for_bit(int rate, double regen, double position, double dryWet, string hash)
    {
        (double[] l, double[] r) = Run(rate, regen, position, dryWet);
        Assert.Equal(hash, Hash(l, r));
    }

    private const int SongRate = 44100;
    private const string City = "  room { model kcybercity }\n  kcybercity { regen 0.7  position 0.4  dry-wet 0.6 }\n";

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    [Fact]
    public async Task The_block_is_the_model_rounded_to_16_bits_and_the_defaults_are_read_from_the_template()
    {
        short[] l = new short[SongRate * 2], r = new short[SongRate * 2];
        for (int i = 0; i < SongRate; i++)
        {
            l[i] = (short)((i % 211) * 40 * (i % 3 == 0 ? 1 : -1));
            r[i] = (short)((i % 97) * 50);
        }

        foreach ((string body, KCyberCityKnobs knobs) in new[] { (City, new KCyberCityKnobs(0.7, 0.4, 0.6)), ("  room { model kcybercity }\n", new KCyberCityKnobs()) })
        {
            BlockNode block = Parse(Song(body)).Blocks.Single(b => b.Name == "v");
            RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], SongRate, SongRate, 1, 2, new HashSet<int>(Enumerable.Range(1, 8)),
                new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(l, r), SongRate) }, 1, Path.GetTempPath());
            byte[] audio = (await BuiltInRenderers.All.First(x => x.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
            StereoBuffer built = StereoWav.Decode(audio).Buffer;
            (double[] yl, double[] yr) = ReverbKCyberCity.Process(knobs, [.. l.Select(v => (double)v)], [.. r.Select(v => (double)v)], SongRate);
            Assert.Equal(yl.Select(v => FixedAudio.Clip((long)Math.Round(v))), built.Left);
            Assert.Equal(yr.Select(v => FixedAudio.Clip((long)Math.Round(v))), built.Right);
        }

        Assert.Equal(new KCyberCityKnobs(), new KCyberCityKnobs(ReverbKCyberCity.Defaults[0], ReverbKCyberCity.Defaults[1], ReverbKCyberCity.Defaults[2]));
    }

    [Fact]
    public void The_language_takes_the_kcybercity_section_only_with_the_model_and_names_what_the_model_does_not_read()
    {
        // AMP2106 (an option the chosen model does not read) is a warning since #2368; the rest of the errors stay errors
        static IEnumerable<Diagnostic> Errors(string body) =>
            Parse(Song(body)).Diagnostics.Where(d => d.Severity == Severity.Error || d.Code == "AMP2106");
        Assert.Empty(Errors(City));
        Assert.Empty(Errors("  room { model kcybercity }\n"));
        Assert.Contains(Errors("  kcybercity { regen 0.1 }\n  room { time 1 s }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  mix 30 %\n" + City), d => d.Code == "AMP2106" && d.Message.Contains("mix", StringComparison.Ordinal));
        Assert.Contains(Errors("  room { model kcybercity  time 2 s }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  room { model kcybercity }\n  freeverb { wet 0.1 }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  room { model freeverb }\n  kcybercity { regen 0.1 }\n"), d => d.Code == "AMP2106");
        BlockNode outside = Parse(Song("  room { model kcybercity }\n  kcybercity { regen 1.5 }\n")).Blocks.Single(b => b.Name == "v");
        AmpleException e = Assert.Throws<AmpleException>(() => SynthPatchReader.ReadReverb("v", outside.Sections, EngineRig.Spec.Templates["reverb"].Sections));
        Assert.Contains("regen 1.5 is outside 0 to 1", e.Message, StringComparison.Ordinal);
    }
}
