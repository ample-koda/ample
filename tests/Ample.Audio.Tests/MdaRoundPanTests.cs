using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Xunit.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>
/// The pan block with <c>model mda-roundpan</c>: the panner against numbers worked out by hand from mdaRoundPan.cpp, the stream against the offline render,
/// the state walk, and the compiled original (spec-tests/mda/roundpan-reference.json, made by the vectors lane from tools/mda-reference/fxref.cpp).
/// </summary>
public sealed class MdaRoundPanTests(ITestOutputHelper output)
{
    private const int Rate = 44100;
    private const float Tolerance = 1e-6f;

    // the test input of tools/mda-reference/fxref.cpp (Input), the same in the JS test: a saw and a 32-bit LCG noise, silent in every third stretch of gap frames
    private static (short[] Left, short[] Right) Input(int length, int saw, int noise, long gap)
    {
        short[] left = new short[length], right = new short[length];
        uint[] state = [12345u, 67890u];
        for (int i = 0; i < length; i++)
        {
            for (int ch = 0; ch < 2; ch++)
            {
                state[ch] = unchecked(state[ch] * 1664525u + 1013904223u);
                long s = ((i * (ch + 2)) % 200) * 300L - 30000;
                long n = (long)(state[ch] >> 16) - 32768;
                long v = (s * saw + n * noise) / 100;
                if (gap > 0 && (i / gap) % 3 == 2) v = 0;
                v = Math.Clamp(v, -32768, 32767);
                (ch == 0 ? left : right)[i] = (short)v;
            }
        }

        return (left, right);
    }

    [Fact]
    public void Standing_ahead_gives_equal_halves_of_the_sum()
    {
        // angle 0.5 (straight ahead), turn 0.5 (stands): frame 0 has phi 0, so outL = sin(0.7854) and outR = sin(0.7854) with a = 0.5 * (1 + 1) = 1
        MdaRoundPanCore core = new(Rate, 0.5f, 0.5f);
        core.Step(1f, 1f, out float l, out float r);
        // the original's constant is 0.7854, not pi / 4 (about 1.3e-6 apart): checked against the MSVC build, input -0.9155 gives outL = -0.64737678 = a * sin(0.7854)
        Assert.Equal((float)Math.Sin(0.7854), l, Tolerance);
        Assert.Equal((float)Math.Sin(0.7854), r, Tolerance);
    }

    [Fact]
    public void Angle_three_quarters_puts_the_sound_fully_right()
    {
        // angle 0.75 is 90 degrees: phi = 2 pi * 0.25, so x * phi = 0.7854 and outL = -sin(0) = 0, outR = sin(1.5708) = 1 (a = 1)
        MdaRoundPanCore core = new(Rate, 0.75f, 0.5f);
        core.Step(1f, 1f, out float l, out float r);
        // x * phi = 0.5 * (2 pi * 0.25) = pi / 4, which is 1.8e-6 from the original's 0.7854: outL = -sin(-1.8e-6), outR = sin(pi / 2 + 1.8e-6) = 1
        Assert.Equal((float)-Math.Sin(0.5 * (2 * Math.PI * 0.25) - 0.7854), l, Tolerance);
        Assert.Equal((float)Math.Sin(0.5 * (2 * Math.PI * 0.25) + 0.7854), r, Tolerance);
    }

    [Fact]
    public void Knobs_are_the_original_defaults_and_their_units()
    {
        Assert.Equal((0.5f, 0.8f), MdaRoundPanCore.KnobsOf(null, null));
        Assert.Equal((0.5f, 0.8f), MdaRoundPanCore.KnobsOf(string.Empty, "  "));
        Assert.Equal((0.75f, 0.5f), MdaRoundPanCore.KnobsOf("90 deg", "50 %"));
        Assert.Equal((0f, 1f), MdaRoundPanCore.KnobsOf("-180", "100"));
        Assert.Equal((1f, 0f), MdaRoundPanCore.KnobsOf("900 deg", "-5 %"));   // clamped to the range
    }

    [Fact]
    public void Turn_speed_is_the_original_one()
    {
        // turn 0.8 turns 20 * 0.25 / rate per frame: 286 degrees a second (57.296 * 5)
        Assert.Equal((float)(20.0 * (0.8f - 0.55) / Rate), MdaRoundPanCore.Speed(0.8f, Rate));
        Assert.Equal(0f, MdaRoundPanCore.Speed(0.5f, Rate));
        Assert.Equal((float)(-20.0 * (0.45 - 0.2f) / Rate), MdaRoundPanCore.Speed(0.2f, Rate));
    }

    [Fact]
    public void A_stream_gives_the_offline_render_sample_for_sample()
    {
        const int length = 30000;
        (short[] left, short[] right) = Input(length, 60, 30, 0);
        (short[] expectLeft, short[] expectRight) = MdaRoundPanCore.Render(0.1f, 0.8f, Rate, left, right);
        IStreamingEffect? stream = StreamingEffects.Create("pan", Text(model: "mda-roundpan", angle: "-144 deg", turn: "80 %"), Rate, 2);
        Assert.NotNull(stream);
        int[] interleaved = new int[length * 2];
        for (int i = 0; i < length; i++)
        {
            interleaved[2 * i] = left[i];
            interleaved[2 * i + 1] = right[i];
        }

        // frames in pieces of different sizes, each from the take frame it starts at
        long at = 0;
        foreach (int n in new[] { 1, 63, 100, 7777 })
        {
            int frames = Math.Min(n, length - (int)at);
            stream!.Process(interleaved.AsSpan((int)at * 2, frames * 2), frames, at);
            at += frames;
        }

        stream!.Process(interleaved.AsSpan((int)at * 2, (length - (int)at) * 2), length - (int)at, at);
        for (int i = 0; i < length; i++)
        {
            bool same = interleaved[2 * i] == expectLeft[i] && interleaved[2 * i + 1] == expectRight[i];
            Assert.True(same, $"frame {i}: stream {interleaved[2 * i]} {interleaved[2 * i + 1]}, offline {expectLeft[i]} {expectRight[i]}");
        }
    }

    [Fact]
    public void The_state_walk_saves_and_restores_the_panner_inside_a_take()
    {
        const int length = 20000, cut = 7001;
        (short[] left, short[] right) = Input(length, 50, 50, 700);
        string text(string name) => Text(model: "mda-roundpan", angle: "30 deg", turn: "75 %")(name);
        int[] straight = new int[length * 2];
        for (int i = 0; i < length; i++) { straight[2 * i] = left[i]; straight[2 * i + 1] = right[i]; }
        StreamingEffects.Create("pan", text, Rate, 2)!.Process(straight, length, 0);

        IStreamingEffect first = StreamingEffects.Create("pan", text, Rate, 2)!;
        int[] split = new int[length * 2];
        for (int i = 0; i < length; i++) { split[2 * i] = left[i]; split[2 * i + 1] = right[i]; }
        first.Process(split.AsSpan(0, cut * 2), cut, 0);
        long[] saved = ((IStatefulEffect)first).SaveState();
        IStreamingEffect second = StreamingEffects.Create("pan", text, Rate, 2)!;
        ((IStatefulEffect)second).RestoreState(saved);
        second.Process(split.AsSpan(cut * 2), length - cut, cut);
        for (int i = 0; i < straight.Length; i++)
        {
            Assert.True(straight[i] == split[i], $"sample {i} (frame {i / 2}): straight {straight[i]}, split {split[i]}");
        }

        output.WriteLine($"state values: {saved.Length}, cut at frame {cut}");
    }

    [Fact]
    public void The_reference_of_the_compiled_original_is_matched_bit_for_bit()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "spec-tests"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        string file = Path.Combine(root!, "spec-tests", "mda", "roundpan-reference.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
        double worst = 0;
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            int length = c.GetProperty("length").GetInt32();
            (short[] left, short[] right) = Input(length, c.GetProperty("saw").GetInt32(), c.GetProperty("noise").GetInt32(), c.GetProperty("gap").GetInt64());
            float[] p = [.. c.GetProperty("params").EnumerateArray().Select(v => v.GetSingle())];
            MdaRoundPanCore core = new(c.GetProperty("rate").GetInt32(), p[0], p[1]);
            byte[] bytes = new byte[length * 8];
            float[] outL = new float[length], outR = new float[length];
            for (int i = 0; i < length; i++)
            {
                core.Step(left[i] / 32768f, right[i] / 32768f, out outL[i], out outR[i]);
                BitConverter.GetBytes(outL[i]).CopyTo(bytes, 8 * i);
                BitConverter.GetBytes(outR[i]).CopyTo(bytes, 8 * i + 4);
            }

            // the sampled frames: the largest difference from the original, reported
            int every = c.GetProperty("every").GetInt32(), k = 0;
            foreach (JsonElement pair in c.GetProperty("samples").EnumerateArray())
            {
                int i = k++ * every;
                worst = Math.Max(worst, Math.Max(Math.Abs(outL[i] - pair[0].GetSingle()), Math.Abs(outR[i] - pair[1].GetSingle())));
            }

            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            Assert.True(hash == c.GetProperty("sha256").GetString(), $"case rate {c.GetProperty("rate")} length {length}: sha256 {hash}");
        }

        output.WriteLine($"largest sampled difference from the compiled original: {worst}");
        Assert.Equal(0.0, worst);
    }

    /// <summary>The hash of the 300000 SinOf values of <see cref="MdaRoundPanCore.SharedArguments"/> (the float bits, little endian): the browser twin test checks the same.</summary>
    private const string SharedSinHash = "3ba09ae858d7aad5f0c7819c1fba29447b6a5a73ea0ac35082173d9bb8426b97";

    /// <summary>Hand-picked arguments whose sine lies within the fallback margin of a rounding midpoint (found by a scan, see the commit message).</summary>
    public static readonly float[] NearMidpoint = [0.00044363269f, 0.46212298f, 1.5529906f, -1.5529906f, -57.127098f];

    [Fact]
    public void The_fast_sine_gives_the_correctly_rounded_float_of_the_exact_sine()
    {
        // SinOf (C library sine, exact only near a float midpoint) against DeterministicMath (the exact one) on the shared arguments, and the hash of the values
        float[] x = MdaRoundPanCore.SharedArguments(300000);
        byte[] bytes = new byte[x.Length * 4];
        int differ = 0;
        for (int i = 0; i < x.Length; i++)
        {
            float v = MdaRoundPanCore.SinOf(x[i]);
            if (v != (float)Ample.Speech.DeterministicMath.Sin(x[i])) differ++;
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), v);
        }

        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        output.WriteLine($"arguments that differ: {differ} of {x.Length}; hash {hash}");
        Assert.Equal(0, differ);
        Assert.Equal(SharedSinHash, hash);
    }

    [Fact]
    public void The_fallback_margin_is_relative_to_the_float_step_of_the_result()
    {
        // near a midpoint the fallback is taken; the same sine at the float itself, or one step away, is not
        foreach (float x in NearMidpoint)
        {
            double s = Math.Sin(x);
            Assert.True(MdaRoundPanCore.NeedsExact(s, (float)s), $"x = {x:R} is not in the margin");
            Assert.Equal((float)Ample.Speech.DeterministicMath.Sin(x), MdaRoundPanCore.SinOf(x));
        }

        Assert.False(MdaRoundPanCore.NeedsExact(0.5, 0.5f));
        Assert.False(MdaRoundPanCore.NeedsExact(0.0, 0f));
    }

    [Fact]
    [Trait("Category", "Allocation budget")]
    public void The_panner_sample_loop_allocates_nothing()
    {
        // The loop of a 2 s stereo take at 44.1 kHz (the streaming and the offline render both run it): no array per frame, no boxing, no sine table
        MdaRoundPanCore core = new(44100, 0.5f, 0.8f);
        float sink = 0;
        void Run()
        {
            for (int i = 0; i < 88200; i++)
            {
                core.Step(0.25f, -0.125f, out float l, out float r);
                sink += l + r;
            }
        }

        Run();   // warm up: the JIT, the constant tables
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"allocated {allocated} bytes for 88200 frames (sink {sink})");
        Assert.True(allocated < 1024, $"the sample loop allocated {allocated} bytes");
    }

    [Fact]
    public void Model_ample_gives_the_same_pan_as_leaving_the_model_out()
    {
        const int length = 5000;
        (short[] left, short[] right) = Input(length, 40, 20, 0);
        foreach (string pan in new[] { "0", "-18", "25" })
        {
            int[][] runs = new int[2][];
            for (int run = 0; run < 2; run++)
            {
                string model = run == 0 ? string.Empty : "ample";
                IStreamingEffect stream = StreamingEffects.Create("pan", name => name switch { "pan" => pan, "model" => model, _ => string.Empty }, Rate, 2)!;
                runs[run] = new int[length * 2];
                for (int i = 0; i < length; i++) { runs[run][2 * i] = left[i]; runs[run][2 * i + 1] = right[i]; }
                stream.Process(runs[run], length, 0);
            }

            for (int i = 0; i < runs[0].Length; i++)
            {
                Assert.True(runs[0][i] == runs[1][i], $"pan {pan}, sample {i}: no model {runs[0][i]}, model ample {runs[1][i]}");
            }
        }
    }

    private static Func<string, string> Text(string model, string angle, string turn) => name => name switch
    {
        "model" => model,
        "angle" => angle,
        "turn" => turn,
        _ => string.Empty,
    };
}
