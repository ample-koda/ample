using System.Numerics;
using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// #2707: denoise, autotune and convolution make their FFTs and their gains (the floor, the level) with the maths of the block, offline and live. The FFT
/// itself is checked against a transform worked out here with EngineMath and with the platform's functions; each block is then heard through
/// <see cref="Dsp.Heard"/>, which reports the maths of every FFT and every dB-to-gain it makes. An ample 2 song keeps the platform's maths, and its bytes
/// are pinned (the hashes are the ones origin/main gave before the change).
/// </summary>
public sealed class SampleMathSpectralTests
{
    private const int Rate = 44100;
    private const string Exact = "exact";

    // the same transform as Dsp.Fft, with the sine and the cosine given: the twiddle of each stage, then the butterflies
    private static Complex[] Transform(Complex[] input, bool inverse, Func<double, double> cos, Func<double, double> sin)
    {
        Complex[] a = [.. input];
        int n = a.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = 2 * Math.PI / len * (inverse ? 1 : -1);
            Complex step = new(cos(angle), sin(angle));
            for (int i = 0; i < n; i += len)
            {
                Complex w = Complex.One;
                for (int k = 0; k < len / 2; k++)
                {
                    Complex u = a[i + k], v = a[i + k + (len / 2)] * w;
                    a[i + k] = u + v;
                    a[i + k + (len / 2)] = u - v;
                    w *= step;
                }
            }
        }

        if (inverse)
        {
            for (int i = 0; i < n; i++) a[i] /= n;
        }

        return a;
    }

    private static short[] Noise(int length, uint seed)
    {
        short[] x = new short[length];
        for (int i = 0; i < length; i++)
        {
            seed = (seed * 1664525) + 1013904223;
            x[i] = (short)((int)(seed >> 16) % 6000);
        }

        return x;
    }

    private static short[] Tone(double hz, int length) =>
        [.. Enumerable.Range(0, length).Select(i => (short)Math.Round(9000 * EngineMath.Sin(2 * Math.PI * hz * i / Rate)))];

    /// <summary>Every maths the block handed to an FFT or a dB-to-gain while <paramref name="run"/> ran in this flow.</summary>
    private static async Task<List<(string What, bool Exact)>> HeardAsync(Func<Task> run)
    {
        List<(string, bool)> heard = [];
        Dsp.Heard.Value = (what, math) =>
        {
            lock (heard) heard.Add((what, math.Exact));
        };
        try
        {
            await run();
        }
        finally
        {
            Dsp.Heard.Value = null;
        }

        return heard;
    }

    private static void AllFollow(List<(string What, bool Exact)> heard, string word, int fftsAtLeast, int gainsAtLeast)
    {
        bool exact = word == Exact;
        Assert.True(heard.Count(h => h.What == "fft") >= fftsAtLeast, $"{heard.Count(h => h.What == "fft")} FFTs");
        Assert.True(heard.Count(h => h.What == "db") >= gainsAtLeast, $"{heard.Count(h => h.What == "db")} gains");
        Assert.All(heard, h => Assert.Equal(exact, h.Exact));
    }

    // the block as the build reads it: a song of the given version through the steps (an ample 2 block gets math ample-legacy-v0.2.2)
    private static BlockNode Block(int version, string type, string body) =>
        AmpleVersions.ForBuild(EngineRig.Parse($"composition \"t\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n{type} x {{\n{body}}}\n"))
            .Blocks.Single(b => b.Name == "x");

    private static async Task<short[]> RenderAsync(BlockNode block, short[] input, int version, string? root = null)
    {
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["in"] = Wav.Encode(input, Rate), ["audio"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates[block.Type], Rate, Rate * 2, 1, 1, new HashSet<int> { 1 }, inputs, 1, root ?? Path.GetTempPath())
        {
            AmpleVersion = version,
        };
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.First(o => o.Role is "out" or "audio").Data).Samples;
    }

    /// <summary>A theory that runs only where its pinned platform bytes were made (Linux x64); elsewhere it is skipped with the reason.</summary>
    private sealed class LinuxX64TheoryAttribute : TheoryAttribute
    {
        public LinuxX64TheoryAttribute()
        {
            if (!OperatingSystem.IsLinux() || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
            {
                Skip = "the pinned bytes of the platform's maths were made on Linux x64";
            }
        }
    }

    private static string Sha(short[] samples) => Convert.ToHexString(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan())))[..16];

    [Fact]
    public void The_fft_makes_its_twiddles_with_engine_math_or_with_the_platform()
    {
        Complex[] input = [.. Enumerable.Range(0, 256).Select(i => new Complex(Math.Sqrt(i + 1) - 8, (i % 7) - 3))];
        foreach (bool inverse in new[] { false, true })
        {
            Complex[] precise = [.. input], legacy = [.. input];
            Dsp.Fft(precise, inverse, SampleMath.Precise);
            Dsp.Fft(legacy, inverse, SampleMath.Legacy);
            Assert.Equal(Transform(input, inverse, EngineMath.Cos, EngineMath.Sin), precise);
            Assert.Equal(Transform(input, inverse, Math.Cos, Math.Sin), legacy);
        }
    }

    [Fact]
    public void A_point_and_its_angle_are_made_with_engine_math_or_exactly_as_the_platform_did()
    {
        for (double p = -40; p <= 40; p += 0.173)
        {
            double r = 1 + (p * p);
            Assert.Equal(new Complex(r * EngineMath.Cos(p), r * EngineMath.Sin(p)), Dsp.Polar(r, p, SampleMath.Precise));
            Assert.Equal(Complex.FromPolarCoordinates(r, p), Dsp.Polar(r, p, SampleMath.Legacy));
            Complex z = new(EngineMath.Cos(p) - 0.25, (p % 3) - 1);
            Assert.Equal(EngineMath.Atan2(z.Imaginary, z.Real), Dsp.Phase(z, SampleMath.Precise));
            Assert.Equal(z.Phase, Dsp.Phase(z, SampleMath.Legacy));
        }
    }

    [Theory]
    [InlineData(Exact)]
    [InlineData(MathReading.Legacy)]
    public async Task Denoise_cleans_with_the_ffts_and_the_floor_of_its_word(string word)
    {
        short[] input = Noise(Rate / 2, 7);
        BlockNode block = Block(3, "denoise", $"  math {word}\n  noise start\n  learn 0.1\n  reduction 18 dB\n");
        List<(string What, bool Exact)> heard = await HeardAsync(() => RenderAsync(block, input, 3));
        AllFollow(heard, word, fftsAtLeast: 2, gainsAtLeast: 1);
        Assert.Equal(word == Exact, DenoiseRenderer.SettingsOf(name => name == "math" ? word : string.Empty, Rate).Maths.Exact);
    }

    [Theory]
    [InlineData(Exact)]
    [InlineData(MathReading.Legacy)]
    public async Task The_live_denoise_cleans_with_the_ffts_and_the_floor_of_its_word(string word)
    {
        short[] take = Noise(Rate / 2, 11);
        DenoiseInput input = new([take], Rate);   // the floor of the whole input is learnt once, before the hook listens
        int[] frames = [.. take.Select(v => (int)v)];
        List<(string What, bool Exact)> heard = await HeardAsync(() =>
        {
            IStreamingEffect effect = StreamingEffects.Denoise(name => name == "math" ? word : string.Empty, input, 1);
            effect.Process(frames, frames.Length);
            return Task.CompletedTask;
        });
        AllFollow(heard, word, fftsAtLeast: 2, gainsAtLeast: 1);
    }

    [Theory]
    [InlineData(Exact)]
    [InlineData(MathReading.Legacy)]
    public async Task Autotune_moves_the_pitch_with_the_ffts_of_its_word(string word)
    {
        // a tone between two notes of a chromatic key: the correction is not zero, so the spectral method runs its FFTs
        BlockNode block = Block(3, "autotune", $"  math {word}\n  method spectral\n  key chromatic\n  speed 0\n");
        List<(string What, bool Exact)> heard = await HeardAsync(() => RenderAsync(block, Tone(452, Rate / 2), 3));
        AllFollow(heard, word, fftsAtLeast: 4, gainsAtLeast: 0);
        // the phase of every bin and the turn back to a point (#2707: Complex.Phase and FromPolarCoordinates are the platform's Atan2, Cos and Sin)
        Assert.True(heard.Count(h => h.What == "phase") >= 1000, $"{heard.Count(h => h.What == "phase")} phases");
        Assert.True(heard.Count(h => h.What == "polar") >= 1000, $"{heard.Count(h => h.What == "polar")} points");
    }

    [Theory]
    [InlineData(Exact)]
    [InlineData(MathReading.Legacy)]
    public async Task Convolution_takes_its_level_and_its_ffts_in_its_word_offline_and_live(string word)
    {
        string root = Directory.CreateTempSubdirectory("ample-convolution-math-").FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "ir.wav"), Wav.Encode(Noise(2000, 3), Rate));
            BlockNode block = Block(3, "convolution", $"  math {word}\n  file \"ir.wav\"\n  level -3 dB\n  mix 50\n");
            AllFollow(await HeardAsync(() => RenderAsync(block, Noise(Rate / 4, 5), 3, root)), word, fftsAtLeast: 3, gainsAtLeast: 1);

            Func<string, string> text = name => name switch { "math" => word, "file" => "ir.wav", "level" => "-3 dB", "mix" => "50", _ => string.Empty };
            int[] frames = [.. Noise(9000, 13).Select(v => (int)v)];
            List<(string What, bool Exact)> live = await HeardAsync(() =>
            {
                ConvolutionImpulse impulse = ConvolutionImpulse.Load(root, block, null, text, Rate, SampleMath.Of(text));
                Assert.Equal(word == Exact, impulse.Maths.Exact);
                StreamingEffects.Convolution(text, impulse, 1, worker: false)!.Process(frames, frames.Length);
                Func<string, string> parted = name => name == StreamingEffects.ConvolutionPartition ? "256" : text(name);
                StreamingEffects.Convolution(parted, impulse, 1)!.Process(frames, frames.Length);
                return Task.CompletedTask;
            });
            AllFollow(live, word, fftsAtLeast: 6, gainsAtLeast: 1);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // an ample 2 song: the step writes math ample-legacy-v0.2.2 into the block, and the bytes are the ones 364e6fb76 (main before #2707) made from the
    // same block and input (a probe program with these lines, run on that commit and on this change: the same three hashes). The legacy maths is the
    // platform's C library, so the bytes hold for the machine they were made on (Linux x64, glibc); elsewhere the test is skipped, not passed.
    [LinuxX64Theory]
    [InlineData("denoise", "  noise start\n  learn 0.1\n  reduction 18 dB\n", "5619B53F66E5A27F")]
    [InlineData("autotune", "  method spectral\n  key chromatic\n  speed 0\n", "BC5024BF8715F2B9")]
    [InlineData("convolution", "  file \"ir.wav\"\n  level -3 dB\n  mix 50\n", "703B9F2BCBB95B2A")]
    public async Task An_ample_2_song_renders_the_same_bytes_as_before(string type, string body, string sha)
    {
        string root = Directory.CreateTempSubdirectory("ample-old-math-").FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "ir.wav"), Wav.Encode(Noise(2000, 3), Rate));
            BlockNode block = Block(2, type, body);
            Assert.Equal(MathReading.Legacy, block.Parameters.Single(p => p.Name == "math").Value);
            short[] input = type == "autotune" ? Tone(452, Rate / 2) : Noise(Rate / 2, 7);
            Assert.Equal(sha, Sha(await RenderAsync(block, input, 2, root)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
