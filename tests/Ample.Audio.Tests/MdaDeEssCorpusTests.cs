using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The model mda of the deesser against the compiled original (spec-tests/deesser-mda/cases.json: mda De-ess of elk-audio/mda-vst2 built with g++ and
/// run in blocks of 64 frames), read by web/lib/test/mda-deess.test.mjs too. The coefficients and every float of the result are the original's.
/// </summary>
public sealed class MdaDeEssCorpusTests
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
        MdaDeEss d = New(c);
        (float threshold, float filter, float drive) = d.Coefficients;
        Assert.Equal(c.GetProperty("thr").GetString(), Hex(BitConverter.SingleToUInt32Bits(threshold)));
        Assert.Equal(c.GetProperty("fil").GetString(), Hex(BitConverter.SingleToUInt32Bits(filter)));
        Assert.Equal(c.GetProperty("gai").GetString(), Hex(BitConverter.SingleToUInt32Bits(drive)));
        (float[] l, float[] r) = Input(c);
        float[] y = new float[l.Length];
        for (int at = 0; at < l.Length; at += 333)   // any buffer: the blocks of the original are counted on the take's frames
        {
            int n = Math.Min(333, l.Length - at);
            d.Process(l.AsSpan(at, n), r.AsSpan(at, n), y.AsSpan(at, n), at);
        }

        uint h = 2166136261;
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (float x in y) h = (h ^ BitConverter.SingleToUInt32Bits(x)) * 16777619;
        }

        Assert.Equal(c.GetProperty("hash").GetString(), Hex(h));
    }

    [Fact]
    public void Render_of_16_bit_channels_gives_one_mono_result_in_each_channel()
    {
        short[] left = [.. Enumerable.Range(0, 4000).Select(i => (short)((i % 9 * 3000) - 12000))];
        short[] right = [.. left.Select(v => (short)(v / 3))];
        short[][] y = MdaDeEss.Render([left, right], -40, 6000, 6);
        Assert.Equal(y[0], y[1]);
        Assert.Single(MdaDeEss.Render([left], -40, 6000, 6));
        Assert.NotEqual(left, y[0]);
        Assert.Equal(1, MdaDeEss.ToShort(0.5f / 32768));
        Assert.Equal(-1, MdaDeEss.ToShort(-0.5f / 32768));
        Assert.Equal(short.MaxValue, MdaDeEss.ToShort(2f));
    }

    [Fact]
    public void The_process_makes_no_garbage()
    {
        MdaDeEss d = new(-40, 6000, 6);
        float[] a = [.. Enumerable.Range(0, 128).Select(i => MathF.Sin(i) * 0.3f)], o = new float[128];
        d.Process(a, a, o, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 1; k < 1000; k++) d.Process(a, a, o, k * 128L);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static MdaDeEss New(JsonElement c) =>
        new(c.GetProperty("threshold").GetDouble(), c.GetProperty("frequency").GetDouble(), c.GetProperty("drive").GetDouble());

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

    private static string Hex(uint v) => "0x" + v.ToString("x8", CultureInfo.InvariantCulture);

    private static JsonElement Load()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "spec-tests"))) root = Path.GetDirectoryName(root);
        string path = Path.Combine(root ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "deesser-mda", "cases.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }
}
