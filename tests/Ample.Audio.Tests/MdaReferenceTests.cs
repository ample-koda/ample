using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Speech;
using Xunit.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>
/// The mda ports against the compiled original (spec-tests/mda/*-reference.json): each case is the float output of the original plugin source of mda-vst2,
/// compiled with g++ (-O0, x86-64) behind a stand-in of the VST 2 base class and played in host blocks of 64 frames with the notes at their frames
/// (the harness and how to make the files again: tools/mda-reference/README.md). The port uses correctly rounded exp and log (DeterministicMath) where the
/// original calls the C library (glibc here); on these cases every float is the same, so the cases ask for the same bits: a hash of every frame and the
/// frames stored for a readable difference.
/// </summary>
public sealed class MdaReferenceTests(ITestOutputHelper output)
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        string? root = global::Ample.Testing.RepoRoot.FolderOrNull;
        return root ?? throw new InvalidOperationException("spec-tests not found");
    }

    private static JsonElement Load(string file) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "spec-tests", "mda", file))).RootElement;

    private static (long, long, int, int)[] NotesOf(JsonElement c) =>
        [.. c.GetProperty("notes").EnumerateArray().Select(n => (n[0].GetInt64(), n[1].GetInt64(), n[2].GetInt32(), n[3].GetInt32()))];

    private static float[] Params(JsonElement c) => [.. c.GetProperty("params").EnumerateArray().Select(p => p.GetSingle())];

    // FNV-1a over the float bits of all of left, then all of right (as the harness and the JS twin's corpus)
    internal static string Hash(float[] left, float[] right)
    {
        uint h = 2166136261;
        foreach (float[] ch in new[] { left, right })
        {
            foreach (float x in ch) h = unchecked((h ^ (uint)BitConverter.SingleToInt32Bits(x)) * 16777619);
        }

        return $"0x{h:x8}";
    }

    // the largest difference against the stored frames, relative to the case's peak
    private double Compare(JsonElement c, float[] left, float[] right)
    {
        int every = c.GetProperty("every").GetInt32();
        double peak = c.GetProperty("peak").GetDouble(), worst = 0;
        float[] refL = [.. c.GetProperty("left").EnumerateArray().Select(v => v.GetSingle())];
        float[] refR = [.. c.GetProperty("right").EnumerateArray().Select(v => v.GetSingle())];
        Assert.Equal((left.Length + every - 1) / every, refL.Length);
        for (int i = 0; i < refL.Length; i++)
        {
            worst = Math.Max(worst, Math.Max(Math.Abs(left[i * every] - refL[i]), Math.Abs(right[i * every] - refR[i])));
        }

        Assert.True(peak > 0.05, "the case must sound");
        output.WriteLine($"{c.GetProperty("name").GetString()}: largest difference {worst:E2} at a peak of {peak:F3} ({20 * Math.Log10(Math.Max(worst, 1e-30) / peak):F1} dB)");
        return worst / peak;
    }

    [Fact]
    public void The_epiano_plays_what_the_compiled_original_plays()
    {
        foreach (JsonElement c in Load("epiano-reference.json").GetProperty("cases").EnumerateArray())
        {
            float[] p = Params(c);
            MdaEPianoRenderer.Knobs k = new(p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7], p[8], p[9], p[10], p[11]);
            int length = c.GetProperty("length").GetInt32();
            float[] l = new float[length], r = new float[length];
            MdaEPianoRenderer.Render(k, NotesOf(c), c.GetProperty("rate").GetInt32(), l, r);
            Assert.Equal(0, Compare(c, l, r));
            Assert.Equal(c.GetProperty("hash").GetString(), Hash(l, r));
        }
    }

    // FNV-1a over the 16-bit samples of left, then right
    internal static string Hash(short[] left, short[] right)
    {
        uint h = 2166136261;
        foreach (short[] ch in new[] { left, right })
        {
            foreach (short x in ch) h = unchecked((h ^ (ushort)x) * 16777619);
        }

        return $"0x{h:x8}";
    }

    [Fact]
    public void The_epiano_text_cases_give_the_stored_takes()
    {
        JsonElement template = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "spec", "templates", "mda-epiano.json"))).RootElement;
        Dictionary<string, string> defaults = template.GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.TryGetProperty("default", out JsonElement d) ? d.ToString() : string.Empty);
        List<string> wrong = [];
        foreach (JsonElement c in Load("epiano-cases.json").GetProperty("cases").EnumerateArray())
        {
            Dictionary<string, string> text = c.GetProperty("text").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            string? Written(string name) => text.GetValueOrDefault(name)?.Trim().Trim('"') is { Length: > 0 } v ? v : null;
            string Text(string name) => Written(name) ?? defaults.GetValueOrDefault(name) ?? string.Empty;
            int length = c.GetProperty("length").GetInt32();
            short[] left = new short[length], right = new short[length];
            if (Text("enabled") != "off")
            {
                float[] l = new float[length], r = new float[length];
                MdaEPianoRenderer.Render(MdaEPianoRenderer.KnobsOf(Text, Written), NotesOf(c), c.GetProperty("rate").GetInt32(), l, r);
                double gain = MdaEPianoRenderer.GainOf(Text);
                for (int i = 0; i < length; i++)
                {
                    left[i] = FixedAudio.Clip((int)Math.Round(l[i] * gain, MidpointRounding.AwayFromZero));
                    right[i] = FixedAudio.Clip((int)Math.Round(r[i] * gain, MidpointRounding.AwayFromZero));
                }
            }

            string hash = Hash(left, right), name = c.GetProperty("name").GetString()!;
            output.WriteLine($"{name}: {hash}");
            if (hash != c.GetProperty("hash").GetString()) wrong.Add($"{name}: {hash}");
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void The_dx10_plays_what_the_compiled_original_plays()
    {
        foreach (JsonElement c in Load("dx10-reference.json").GetProperty("cases").EnumerateArray())
        {
            int length = c.GetProperty("length").GetInt32();
            float[] mono = new float[length];
            MdaDX10Renderer.Render(Params(c), NotesOf(c), c.GetProperty("rate").GetInt32(), mono);
            Assert.Equal(0, Compare(c, mono, mono));
            Assert.Equal(c.GetProperty("hash").GetString(), Hash(mono, mono));
        }
    }

    [Fact]
    public void The_dx10_text_cases_give_the_stored_takes()
    {
        JsonElement template = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "spec", "templates", "mda-dx10.json"))).RootElement;
        Dictionary<string, string> defaults = template.GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.TryGetProperty("default", out JsonElement d) ? d.ToString() : string.Empty);
        List<string> wrong = [];
        foreach (JsonElement c in Load("dx10-cases.json").GetProperty("cases").EnumerateArray())
        {
            Dictionary<string, string> text = c.GetProperty("text").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            string? Written(string name) => text.GetValueOrDefault(name)?.Trim().Trim('"') is { Length: > 0 } v ? v : null;
            string Text(string name) => Written(name) ?? defaults.GetValueOrDefault(name) ?? string.Empty;
            int length = c.GetProperty("length").GetInt32();
            short[] samples = new short[length];
            if (Text("enabled") != "off")
            {
                float[] mono = new float[length];
                MdaDX10Renderer.Render(MdaDX10Renderer.KnobsOf(Text("preset"), Written), NotesOf(c), c.GetProperty("rate").GetInt32(), mono);
                double gain = DeterministicMath.Exp10(Math.Clamp(MdaPianoRenderer.Number(Text("gain"), 0), -36, 24) / 20) * 32768;
                for (int i = 0; i < length; i++) samples[i] = FixedAudio.Clip((int)Math.Round(mono[i] * gain, MidpointRounding.AwayFromZero));
            }

            string hash = Hash(samples, samples), name = c.GetProperty("name").GetString()!;
            output.WriteLine($"{name}: {hash}");
            if (hash != c.GetProperty("hash").GetString()) wrong.Add($"{name}: {hash}");
        }

        Assert.Empty(wrong);
    }

    /// <summary>The test input of the effect harness (tools/mda-reference/fxref.cpp): 16-bit samples of a saw and an LCG noise, silent in every third stretch.</summary>
    internal static (short[] Left, short[] Right) FxInput(int length, int saw, int noise, long gap)
    {
        short[] left = new short[length], right = new short[length];
        uint[] state = [12345u, 67890u];
        for (int i = 0; i < length; i++)
        {
            for (int ch = 0; ch < 2; ch++)
            {
                state[ch] = unchecked((state[ch] * 1664525u) + 1013904223u);
                long s = ((i * (long)(ch + 2)) % 200 * 300) - 30000;
                long n = (long)(state[ch] >> 16) - 32768;
                long v = ((s * saw) + (n * noise)) / 100;
                if (gap > 0 && i / gap % 3 == 2) v = 0;
                (ch == 0 ? left : right)[i] = (short)Math.Clamp(v, -32768, 32767);
            }
        }

        return (left, right);
    }

    // the Leslie over a whole input in pieces of odd sizes (the host blocks are its own), the last one ends the take
    private static (float[] Left, float[] Right) Leslie(int rate, float[] knobs, short[] inL, short[] inR)
    {
        int length = inL.Length;
        float[] a = [.. inL.Select(x => x / 32768f)], b = [.. inR.Select(x => x / 32768f)], l = new float[length], r = new float[length];
        MdaLeslieCore core = new(rate, knobs);
        int at = 0;
        foreach (int piece in new[] { 1, 63, 100, 7777 })
        {
            int n = Math.Min(piece, length - at);
            core.Process(a.AsSpan(at, n), b.AsSpan(at, n), l.AsSpan(at, n), r.AsSpan(at, n));
            at += n;
        }

        core.Process(a.AsSpan(at), b.AsSpan(at), l.AsSpan(at), r.AsSpan(at), last: true);
        return (l, r);
    }

    [Fact]
    public void The_leslie_plays_what_the_compiled_original_plays()
    {
        foreach (JsonElement c in Load("leslie-reference.json").GetProperty("cases").EnumerateArray())
        {
            int[] input = [.. c.GetProperty("input").EnumerateArray().Select(v => v.GetInt32())];
            (short[] inL, short[] inR) = FxInput(c.GetProperty("length").GetInt32(), input[0], input[1], input[2]);
            (float[] l, float[] r) = Leslie(c.GetProperty("rate").GetInt32(), Params(c), inL, inR);
            Assert.Equal(0, Compare(c, l, r));
            Assert.Equal(c.GetProperty("hash").GetString(), Hash(l, r));
        }
    }

    [Fact]
    public void The_leslie_text_cases_give_the_stored_takes()
    {
        List<string> wrong = [];
        foreach (JsonElement c in Load("leslie-cases.json").GetProperty("cases").EnumerateArray())
        {
            Dictionary<string, string> text = c.GetProperty("text").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            int[] input = [.. c.GetProperty("input").EnumerateArray().Select(v => v.GetInt32())];
            (short[] left, short[] right) = FxInput(c.GetProperty("length").GetInt32(), input[0], input[1], input[2]);
            if (text.GetValueOrDefault("enabled") != "off")
            {
                (float[] l, float[] r) = Leslie(c.GetProperty("rate").GetInt32(), MdaLeslieRenderer.KnobsOf(text.GetValueOrDefault), left, right);
                left = [.. l.Select(MdaLeslieRenderer.ToSample)];
                right = [.. r.Select(MdaLeslieRenderer.ToSample)];
            }

            string hash = Hash(left, right), name = c.GetProperty("name").GetString()!;
            output.WriteLine($"{name}: {hash}");
            if (hash != c.GetProperty("hash").GetString()) wrong.Add($"{name}: {hash}");
        }

        Assert.Empty(wrong);
    }

    // the Loudness over a whole input in pieces of odd sizes (the host blocks are its own), the last one ends the take
    private static (float[] Left, float[] Right) Loudness(int rate, float[] knobs, short[] inL, short[] inR)
    {
        int length = inL.Length;
        float[] a = [.. inL.Select(x => x / 32768f)], b = [.. inR.Select(x => x / 32768f)], l = new float[length], r = new float[length];
        MdaLoudnessCore core = new(rate, knobs);
        int at = 0;
        foreach (int piece in new[] { 1, 63, 100, 7777 })
        {
            int n = Math.Min(piece, length - at);
            core.Process(a.AsSpan(at, n), b.AsSpan(at, n), l.AsSpan(at, n), r.AsSpan(at, n));
            at += n;
        }

        core.Process(a.AsSpan(at), b.AsSpan(at), l.AsSpan(at), r.AsSpan(at), last: true);
        return (l, r);
    }

    [Fact]
    public void The_loudness_plays_what_the_compiled_original_plays()
    {
        foreach (JsonElement c in Load("loudness-reference.json").GetProperty("cases").EnumerateArray())
        {
            int[] input = [.. c.GetProperty("input").EnumerateArray().Select(v => v.GetInt32())];
            (short[] inL, short[] inR) = FxInput(c.GetProperty("length").GetInt32(), input[0], input[1], input[2]);
            (float[] l, float[] r) = Loudness(c.GetProperty("rate").GetInt32(), Params(c), inL, inR);
            Assert.Equal(0, Compare(c, l, r));
            Assert.Equal(c.GetProperty("hash").GetString(), Hash(l, r));
        }
    }

    [Fact]
    public void The_loudness_text_cases_give_the_stored_takes()
    {
        List<string> wrong = [];
        foreach (JsonElement c in Load("loudness-cases.json").GetProperty("cases").EnumerateArray())
        {
            Dictionary<string, string> text = c.GetProperty("text").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            int[] input = [.. c.GetProperty("input").EnumerateArray().Select(v => v.GetInt32())];
            (short[] left, short[] right) = FxInput(c.GetProperty("length").GetInt32(), input[0], input[1], input[2]);
            if (text.GetValueOrDefault("enabled") != "off")
            {
                (float[] l, float[] r) = Loudness(c.GetProperty("rate").GetInt32(), MdaLoudnessRenderer.KnobsOf(text.GetValueOrDefault), left, right);
                left = [.. l.Select(MdaLoudnessRenderer.ToSample)];
                right = [.. r.Select(MdaLoudnessRenderer.ToSample)];
            }

            string hash = Hash(left, right), name = c.GetProperty("name").GetString()!;
            output.WriteLine($"{name}: {hash}");
            if (hash != c.GetProperty("hash").GetString()) wrong.Add($"{name}: {hash}");
        }

        Assert.Empty(wrong);
    }

    // the SubSynth over a whole input in pieces of odd sizes (the host blocks are its own), the last one ends the take
    private static (float[] Left, float[] Right) SubSynth(float[] knobs, short[] inL, short[] inR)
    {
        int length = inL.Length;
        float[] a = [.. inL.Select(x => x / 32768f)], b = [.. inR.Select(x => x / 32768f)], l = new float[length], r = new float[length];
        MdaSubSynthCore core = new(knobs);
        int at = 0;
        foreach (int piece in new[] { 1, 63, 100, 7777 })
        {
            int n = Math.Min(piece, length - at);
            core.Process(a.AsSpan(at, n), b.AsSpan(at, n), l.AsSpan(at, n), r.AsSpan(at, n));
            at += n;
        }

        core.Process(a.AsSpan(at), b.AsSpan(at), l.AsSpan(at), r.AsSpan(at), last: true);
        return (l, r);
    }

    [Fact]
    public void The_subsynth_plays_what_the_compiled_original_plays()
    {
        foreach (JsonElement c in Load("subsynth-reference.json").GetProperty("cases").EnumerateArray())
        {
            int[] input = [.. c.GetProperty("input").EnumerateArray().Select(v => v.GetInt32())];
            (short[] inL, short[] inR) = FxInput(c.GetProperty("length").GetInt32(), input[0], input[1], input[2]);
            (float[] l, float[] r) = SubSynth(Params(c), inL, inR);
            Assert.Equal(0, Compare(c, l, r));
            Assert.Equal(c.GetProperty("hash").GetString(), Hash(l, r));
        }
    }

    [Fact]
    public void The_subsynth_text_cases_give_the_stored_takes()
    {
        List<string> wrong = [];
        foreach (JsonElement c in Load("subsynth-cases.json").GetProperty("cases").EnumerateArray())
        {
            Dictionary<string, string> text = c.GetProperty("text").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            int[] input = [.. c.GetProperty("input").EnumerateArray().Select(v => v.GetInt32())];
            (short[] left, short[] right) = FxInput(c.GetProperty("length").GetInt32(), input[0], input[1], input[2]);
            if (text.GetValueOrDefault("enabled") != "off")
            {
                (float[] l, float[] r) = SubSynth(MdaSubSynthRenderer.KnobsOf(text.GetValueOrDefault, c.GetProperty("rate").GetInt32()), left, right);
                left = [.. l.Select(MdaSubSynthRenderer.ToSample)];
                right = [.. r.Select(MdaSubSynthRenderer.ToSample)];
            }

            string hash = Hash(left, right), name = c.GetProperty("name").GetString()!;
            output.WriteLine($"{name}: {hash}");
            if (hash != c.GetProperty("hash").GetString()) wrong.Add($"{name}: {hash}");
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void The_subsynth_knobs_of_the_defaults_are_the_originals_program()
    {
        // type 0, level 0.3, tune 0.6, dry 1.0, thresh 0.6 are exact; tune (80 Hz) and release (140 ms) are the program's within a part in a thousand
        float[] k = MdaSubSynthRenderer.KnobsOf(_ => null, 44100);
        Assert.Equal(0.3f, k[1]);
        Assert.Equal(1.0f, k[3]);
        Assert.Equal(0.6f, k[4], 5);
        Assert.Equal(0.6f, k[2], 2);
        Assert.Equal(0.65f, k[5], 2);
        Assert.Equal(0, (int)(3.5 * k[0]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Subsynth_fast_sine_is_the_correctly_rounded_float_of_the_exact_sine()
    {
        // the oscillator takes the library sine and checks the rounding; the bits must be those of the double-double routine on every phase it can reach
        System.Random random = new(7);
        int different = 0;
        for (int i = 0; i < 300_000; i++)
        {
            float x = (float)(random.NextDouble() * 6.283185);
            if (MdaSubSynthCore.SineOfFloat(x) != (float)DeterministicMath.Sin(x)) different++;
        }

        foreach (float x in new[] { 0f, 1e-30f, 1.5707964f, 3.1415927f, 3.1415925f, 6.283185f, 4.712389f })
        {
            Assert.Equal((float)DeterministicMath.Sin(x), MdaSubSynthCore.SineOfFloat(x));
        }

        Assert.Equal(0, different);
    }

    [Theory]
    [InlineData(0x3ef3830fu)]
    [InlineData(0x3dcf5597u)]
    public void Subsynth_fast_sine_uses_the_exact_routine_near_a_float_midpoint(uint bits)
    {
        // phases found by a scan of every float in 0..2 pi: the library sine lies within 5e-16 (relative) of the midpoint of two floats, so the guard must send them to the
        // exact routine, and the bits must still be those of the exact routine
        float x = BitConverter.UInt32BitsToSingle(bits);
        float fast = MdaSubSynthCore.SineOfFloatChecked(x, out bool exact);
        Assert.True(exact, "the fallback did not run");
        Assert.Equal((float)DeterministicMath.Sin(x), fast);
    }

    [Theory]
    [InlineData(0x3ef3830fu)]
    [InlineData(0x3dcf5597u)]
    public void Subsynth_fast_sine_guard_catches_a_library_value_a_few_ulp_off(uint bits)
    {
        // a library that is 3 units of the last place off, near a float midpoint, must not decide: the guard sends the value to the exact routine
        float x = BitConverter.UInt32BitsToSingle(bits);
        double exactValue = DeterministicMath.Sin(x);
        foreach (int ulps in new[] { -3, 3 })
        {
            double off = exactValue + (ulps * Math.Abs(exactValue) * Math.Pow(2, -52));
            float result = MdaSubSynthCore.SineOfFloatChecked(x, off, out bool exact);
            Assert.True(exact, "the fallback did not run for a value " + ulps + " ulp off");
            Assert.Equal((float)exactValue, result);
        }
    }
}
