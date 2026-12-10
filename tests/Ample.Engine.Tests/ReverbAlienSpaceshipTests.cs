using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The reverb model alien-spaceship (<c>room { model alien-spaceship }</c>) against the Airwindows kAlienSpaceship compiled with g++ -O2 -ffp-contract=off
/// (its double path, the generator seeded with 17): FNV-1a 64 over the bytes of every output double, at four rates and with knobs turned while it plays;
/// the block in a song and the language rules.
/// </summary>
[Trait("Category", "Effects")]
public sealed class ReverbAlienSpaceshipTests
{
    private const int Rate = 44100;

    // the driver's signal: a rising sweep on the left, 97 Hz on the right, 16-bit, plus half a step so it is never 0
    private static (double Left, double Right) Input(int rate, int i)
    {
        double t = (double)i / rate;
        return ((Math.Truncate(0.6 * 32767 * Math.Sin(2 * Math.PI * 220 * t * (1 + t))) / 32768) + (1.0 / 65536),
            (Math.Truncate(0.9 * 32767 * Math.Sin(2 * Math.PI * 97 * t)) / 32768) + (1.0 / 65536));
    }

    // turnAt: the first frame of the buffer of 512 at or after it takes the second knobs, as the plugin reads its knobs at the start of a buffer
    private static string Hash(int rate, int frames, double[] knobs, int turnAt = -1, double[]? knobs2 = null)
    {
        AlienSpaceshipCore core = new(rate, knobs);
        int at = turnAt < 0 ? -1 : (turnAt + 511) / 512 * 512;
        ulong h = 0xcbf29ce484222325;
        Span<byte> bytes = stackalloc byte[8];
        for (int i = 0; i < frames; i++)
        {
            if (i == at) core.Retune(knobs2);
            (double l, double r) = Input(rate, i);
            (double a, double b) = core.Next(l, r);
            foreach (double v in (ReadOnlySpan<double>)[a, b])
            {
                BitConverter.TryWriteBytes(bytes, v);
                foreach (byte x in bytes) h = (h ^ x) * 0x100000001b3;
            }
        }

        return h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData(44100, 44100, new[] { 0.5, 0.5, 0.5, 0.5, 0.5, 0.5 }, "74cb4c6c16291030")]   // the plugin's defaults
    [InlineData(44100, 44100, new[] { 0.9, 0.3, 0.7, 0.2, 1.0, 0.8 }, "9b91e49599c3b45c")]
    [InlineData(44100, 44100, new[] { 0.2, 0.8, 0.3, 0.9, 0.0, 1.0 }, "c3e56ca9469a6033")]
    [InlineData(44100, 44100, new[] { 1.0, 1, 1, 1, 1, 1 }, "9fcb5a6e7e5f3325")]
    [InlineData(48000, 48000, new[] { 0.6, 0.4, 0.6, 0.5, 0.3, 0.7 }, "3488cf79bfded275")]   // pow(0.4, 3): one bit off with e^(b ln a), PowInt
    [InlineData(96000, 48000, new[] { 0.6, 0.4, 0.6, 0.5, 0.3, 0.7 }, "c6b1e614abd5eb9d")]
    [InlineData(192000, 48000, new[] { 0.7, 1, 0.9, 0.4, 0.6, 0.5 }, "bb8643d9091db471")]
    public void The_core_gives_the_doubles_of_the_compiled_plugin(int rate, int frames, double[] knobs, string expected) =>
        Assert.Equal(expected, Hash(rate, frames, knobs));

    [Fact]
    public void Knobs_turned_while_it_plays_give_the_doubles_of_the_plugin_turned_at_that_buffer() =>
        Assert.Equal("9cde713454cb0a65", Hash(Rate, Rate, [0.5, 0.5, 0.5, 0.5, 0.5, 0.5], 20000, [0.8, 0.2, 0.9, 0.1, 0.7, 0.6]));

    [Theory]
    [InlineData(0.39999997615814209, 3, 0x3fb0624da1cac0b4)]   // 1 - Regen 0.6 as the plugin reads it (1.0 - (double)0.6f): e^(b ln a) is one bit away here
    [InlineData(0.123456789, 3, 0x3f5ed4529e9f9604)]
    [InlineData(1.000001, 7, 0x3ff00007570dc7bd)]
    [InlineData(0.87360000610351562, 3, 0x3fe555b328b41f58)]   // regen 0.1264: glibc's FMA build of pow gives ...59 here, its other build ...58
    public void PowInt_is_correctly_rounded(double x, int n, ulong bits) =>
        Assert.Equal(bits, BitConverter.DoubleToUInt64Bits(AirwindowsMath.PowInt(x, n)));

    [Fact]
    public void Reset_empties_the_room_as_a_new_core()
    {
        double[] knobs = [0.6, 0.5, 0.4, 0.5, 0.5, 0.7];
        AlienSpaceshipCore used = new(Rate, knobs), fresh = new(Rate, knobs);
        for (int i = 0; i < 9000; i++) used.Next(Input(Rate, i).Left, Input(Rate, i).Right);
        used.Reset();
        for (int i = 0; i < 20000; i++)
        {
            (double l, double r) = Input(Rate, i);
            Assert.Equal(fresh.Next(l, r), used.Next(l, r));
        }
    }

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private const string Alien = "  room { model alien-spaceship }\n  alien-spaceship { regen 0.7  derez 0.9  filter 0.6  early 0.4  position 0.2  wet 0.45 }\n";

    [Fact]
    public async Task The_block_is_the_core_over_the_take_rounded_to_16_bits()
    {
        short[] l = new short[Rate * 2], r = new short[Rate * 2];
        for (int i = 0; i < 6000; i++)
        {
            l[i] = (short)((((i * 7919) % 2001) - 1000) * 10);
            r[i] = (short)((((i * 104729) % 1999) - 999) * 12);
        }

        BlockNode block = Parse(Song(Alien)).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], Rate, Rate, 1, 2, new HashSet<int>(Enumerable.Range(1, 8)),
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(l, r), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(x => x.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        StereoBuffer built = StereoWav.Decode(audio).Buffer;
        (double[] yl, double[] yr) = AlienSpaceshipCore.Process(
            [0.7, 0.9, 0.6, 0.4, 0.2, 0.45], [.. l.Select(v => (double)v)], [.. r.Select(v => (double)v)], Rate, CancellationToken.None);
        Assert.Equal(yl.Select(v => FixedAudio.Clip((long)Math.Round(v))), built.Left);
        Assert.Equal(yr.Select(v => FixedAudio.Clip((long)Math.Round(v))), built.Right);
        Assert.Contains(built.Left[Rate..], v => v != 0);   // the tail rings on after the sound
    }

    [Fact]
    public void The_language_takes_the_section_only_with_the_model_and_names_what_the_model_does_not_read()
    {
        // AMP2106 (an option the chosen model does not read) is a warning since #2368; the rest of the errors stay errors
        static IEnumerable<Diagnostic> Errors(string body) =>
            Parse(Song(body)).Diagnostics.Where(d => d.Severity == Severity.Error || d.Code == "AMP2106");
        Assert.Empty(Errors(Alien));
        Assert.Empty(Errors("  room { model alien-spaceship }\n"));
        Assert.Contains(Errors("  alien-spaceship { wet 0.1 }\n  room { time 1 s }\n"),
            d => d.Code == "AMP2106" && d.Message.Contains("read only by the AlienSpaceship", StringComparison.Ordinal));
        Assert.Contains(Errors("  mix 30 %\n" + Alien), d => d.Code == "AMP2106" && d.Hint == "Use alien-spaceship { wet 0.5 }.");
        Assert.Contains(Errors("  room { model alien-spaceship  time 2 s }\n"), d => d.Code == "AMP2106");
        Assert.Contains(Errors("  room { model alien-spaceship }\n  freeverb { wet 0.1 }\n"), d => d.Code == "AMP2106");
        ReverbPatch patch = SynthPatchReader.ReadReverb("v", Parse(Song("  room { model alien-spaceship }\n  alien-spaceship { regen 0.8 }\n")).Blocks
            .Single(b => b.Name == "v").Sections, EngineRig.Spec.Templates["reverb"].Sections);
        Assert.Equal([0.8, 0.5, 0.5, 0.5, 0.5, 0.5], patch.AlienSpaceship!.ToArray());
        Assert.Null(new ReverbPatch().AlienSpaceship);
    }
}
