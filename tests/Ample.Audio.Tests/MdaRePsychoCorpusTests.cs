using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The method repsycho of the pitch block against the compiled original (spec-tests/pitch-repsycho/cases.json: mda RePsycho! of elk-audio/mda-vst2
/// built with g++ and run in blocks of 64 frames), read by web/lib/test/mda-repsycho.test.mjs too. The coefficients and every float of the result are the original's.
/// </summary>
public sealed class MdaRePsychoCorpusTests
{
    private static readonly JsonElement Corpus = Load();

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach (JsonElement c in Corpus.GetProperty("cases").EnumerateArray()) data.Add(c.GetProperty("name").GetString()!);
        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_case_is_the_compiled_original_bit_for_bit(string name)
    {
        JsonElement c = Corpus.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        MdaRePsycho d = New(c);
        (float threshold, float envelope, float tune, float wet, float dry, int hold) = d.Coefficients;
        Assert.Equal(c.GetProperty("thr").GetString(), Hex(threshold));
        Assert.Equal(c.GetProperty("env").GetString(), Hex(envelope));
        Assert.Equal(c.GetProperty("tun").GetString(), Hex(tune));
        Assert.Equal(c.GetProperty("wet").GetString(), Hex(wet));
        Assert.Equal(c.GetProperty("dry").GetString(), Hex(dry));
        Assert.Equal(c.GetProperty("dtim").GetInt32(), hold);
        (float[] l, float[] r) = Input(c);
        float[] ol = new float[l.Length], or = new float[l.Length];
        for (int i = 0; i < l.Length; i++) (ol[i], or[i]) = d.Step(l[i], r[i], i);
        uint h = 2166136261;
        foreach (float x in ol) h = (h ^ BitConverter.SingleToUInt32Bits(x)) * 16777619;
        foreach (float x in or) h = (h ^ BitConverter.SingleToUInt32Bits(x)) * 16777619;
        Assert.Equal(c.GetProperty("hash").GetString(), "0x" + h.ToString("x8", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_saved_state_put_into_a_new_one_goes_on_bit_for_bit_and_a_turned_knob_keeps_the_chunk()
    {
        JsonElement c = Corpus.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == "fine-tune-half-mix");
        (float[] l, float[] r) = Input(c);
        MdaRePsycho a = New(c);
        int cut = 12345;
        for (int i = 0; i < cut; i++) a.Step(l[i], r[i], i);
        MdaRePsycho b = New(c);
        b.RestoreState(a.SaveState());
        MdaRePsycho turned = New(c);
        turned.ContinueFrom(a);
        for (int i = cut; i < l.Length; i++)
        {
            (float al, float ar) = a.Step(l[i], r[i], i);
            Assert.Equal((al, ar), b.Step(l[i], r[i], i));
            Assert.Equal((al, ar), turned.Step(l[i], r[i], i));
        }
    }

    [Fact]
    public void A_step_makes_no_garbage()
    {
        MdaRePsycho d = new(-12, 0, -20, 50, 100, true);
        d.Step(0.5f, 0.5f, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 1; k < 100000; k++) d.Step(MathF.Sin(k * 0.3f) * 0.6f, 0.2f, k);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static MdaRePsycho New(JsonElement c) => new(
        c.GetProperty("semitones").GetDouble(), c.GetProperty("decay").GetDouble(), c.GetProperty("threshold").GetDouble(), c.GetProperty("hold").GetDouble(),
        c.GetProperty("mix").GetDouble(), c.GetProperty("quality").GetString() == "high");

    // the input of the harness: int16 samples / 32768 (a saw of `period` frames, LCG noise of `noise` %, silence from `stop`)
    private static (float[] L, float[] R) Input(JsonElement c)
    {
        int n = c.GetProperty("frames").GetInt32(), period = c.GetProperty("period").GetInt32(), noise = c.GetProperty("noise").GetInt32();
        int stop = c.GetProperty("stop").GetInt32();
        uint s = (uint)c.GetProperty("seed").GetInt32();
        float[] l = new float[n], r = new float[n];
        for (int i = 0; i < n; i++)
        {
            s = (s * 1664525u) + 1013904223u;
            int saw = (int)((long)(i % period) * 20000 / period) - 10000;
            int nz = (int)((s >> 16) & 0xffff) - 32768;
            l[i] = (i < stop ? saw + (nz * noise / 100) : 0) / 32768.0f;
            r[i] = (i < stop ? (saw / 2) - (nz * noise / 200) : 0) / 32768.0f;
        }

        return (l, r);
    }

    private static string Hex(float v) => "0x" + BitConverter.SingleToUInt32Bits(v).ToString("x8", CultureInfo.InvariantCulture);

    private static JsonElement Load()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "spec-tests"))) root = Path.GetDirectoryName(root);
        string path = Path.Combine(root ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "pitch-repsycho", "cases.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }
}
