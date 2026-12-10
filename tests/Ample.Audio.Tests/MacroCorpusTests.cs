using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Mutable;

namespace Ample.Audio.Tests;

/// <summary>
/// The shared corpus of the macro block (spec-tests/macro/render-cases.json), read by web/lib/test/macro-twin.test.mjs too: notes, knobs as
/// text, curves, CV inputs and user data, rendered at the take's rate. The hash is FNV-1a over the float bits of left, then right, so the
/// browser twin gives the same samples bit for bit.
/// </summary>
public sealed class MacroCorpusTests
{
    private static readonly string Root = FindRoot();
    private static readonly JsonElement Corpus = Load(Path.Combine(Root, "spec-tests", "macro", "render-cases.json"));
    private static readonly Dictionary<string, string> Defaults = DefaultsOf();

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach (JsonElement c in Corpus.GetProperty("cases").EnumerateArray()) data.Add(c.GetProperty("name").GetString()!);
        return data;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_case_gives_the_hash_of_the_corpus(string name)
    {
        JsonElement c = Corpus.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        uint hash = Render(c);
        Assert.Equal(c.GetProperty("hash").GetString(), "0x" + hash.ToString("x8", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Cases_marked_same_give_the_same_hash_and_the_others_differ()
    {
        JsonElement[] cases = [.. Corpus.GetProperty("cases").EnumerateArray()];
        Dictionary<string, string> hashes = cases.ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("hash").GetString()!);
        foreach (JsonElement c in cases)
        {
            if (c.TryGetProperty("same", out JsonElement same)) Assert.Equal(hashes[same.GetString()!], c.GetProperty("hash").GetString());
        }

        string[] distinct = [.. cases.Where(c => !c.TryGetProperty("same", out _)).Select(c => c.GetProperty("hash").GetString()!)];
        Assert.Equal(distinct.Length, distinct.Distinct().Count());
    }

    private static uint Render(JsonElement c)
    {
        int rate = c.GetProperty("rate").GetInt32(), length = c.GetProperty("length").GetInt32();
        Dictionary<string, string> written = [];
        foreach (JsonProperty p in c.GetProperty("text").EnumerateObject()) written[p.Name] = p.Value.GetString()!;
        string Text(string name) => written.GetValueOrDefault(name)?.Trim().Trim('"') is { Length: > 0 } v ? v : Defaults.GetValueOrDefault(name) ?? string.Empty;
        MacroRenderer.Knobs k = MacroRenderer.Knobs.Of(Text);
        float[]? Curve(string name) => c.TryGetProperty("curves", out JsonElement curves) && curves.TryGetProperty(name, out JsonElement points)
            ? CurveOf(points, length)
            : null;
        k = k with { HarmonicsCurve = Curve("harmonics"), TimbreCurve = Curve("timbre"), MorphCurve = Curve("morph") };
        int moduleLength = MutableResampler.SourceLength(length, MacroRenderer.ModuleRate, rate);
        float[]? Input(string name) => c.TryGetProperty("cv", out JsonElement cv) && cv.TryGetProperty(name, out JsonElement x) ? CvOf(x, moduleLength) : null;
        MacroRenderer.CvInputs cvInputs = new(
            Input("engine-in"), Input("fm-in"), Input("harmonics-in"), Input("timbre-in"), Input("morph-in"), Input("trigger-in"), Input("level-in"));
        byte[]? Data(string kind, MacroUserData.Kind k2) => c.TryGetProperty("data", out JsonElement data) && data.TryGetProperty(kind, out JsonElement d)
            ? MacroUserData.Check("fx", kind, "file", k2, DataBytes(kind, d))
            : null;
        Func<int, byte[]?> userData = MacroRenderer.UserData(
            k, Data("wavetable-bank", MacroUserData.Kind.WavetableBank), Data("terrain", MacroUserData.Kind.Terrain), Data("six-op-bank", MacroUserData.Kind.SixOpBank));
        List<MacroRenderer.Note> notes = [];
        foreach (JsonElement n in c.GetProperty("notes").EnumerateArray())
        {
            notes.Add(new MacroRenderer.Note(n[0].GetInt64(), n[1].GetInt64(), (float)n[2].GetDouble(), n[3].GetInt32()));
        }

        float[] l = new float[length], r = new float[length];
        MacroRenderer.Render(k, notes, rate, ulong.Parse(c.GetProperty("seed").GetString()!, CultureInfo.InvariantCulture), l, r, cvInputs, userData);
        uint h = 2166136261;
        foreach (float[] channel in new[] { l, r })
        {
            foreach (float v in channel) h = unchecked((h ^ BitConverter.SingleToUInt32Bits(v)) * 16777619);
        }

        return h;
    }

    private static uint Lcg(uint s) => unchecked((s * 1664525) + 1013904223);

    private static short[] CvSamples(JsonElement c)
    {
        int samples = c.GetProperty("samples").GetInt32();
        string shape = c.GetProperty("shape").GetString()!;
        int value = c.TryGetProperty("value", out JsonElement v) ? v.GetInt32() : 0;
        uint s = c.TryGetProperty("seed", out JsonElement seed) ? seed.GetUInt32() : 1;
        short[] output = new short[samples];
        for (int i = 0; i < samples; i++)
        {
            switch (shape)
            {
                case "constant": output[i] = (short)value; break;
                case "ramp": output[i] = (short)((long)i * value / samples); break;
                case "square": output[i] = (short)(i % c.GetProperty("period").GetInt32() < c.GetProperty("width").GetInt32() ? value : 0); break;
                default:
                    s = Lcg(s);
                    output[i] = (short)(((int)(s >> 16) - 32768) >> 2);
                    break;
            }
        }

        return output;
    }

    // the mono of MacroRenderer.RenderAsync's Input: stereo is the mean of left and right (here right = left halved), then / 32768
    private static float[] CvOf(JsonElement c, int moduleLength)
    {
        short[] left = CvSamples(c);
        bool stereo = c.TryGetProperty("stereo", out JsonElement st) && st.GetBoolean();
        float[] mono = new float[left.Length];
        for (int i = 0; i < mono.Length; i++) mono[i] = (stereo ? (left[i] + (short)(left[i] >> 1)) * 0.5f : left[i]) / 32768.0f;
        float[] module = new float[moduleLength];
        MutableResampler.Resample(mono, c.GetProperty("rate").GetInt32(), module, MacroRenderer.ModuleRate);
        return module;
    }

    private static byte[] DataBytes(string kind, JsonElement d)
    {
        byte[] page = new byte[MacroUserData.PageSize];
        uint s = d.GetProperty("seed").GetUInt32();
        for (int i = 0; i < page.Length; i++)
        {
            s = Lcg(s);
            page[i] = (byte)(s >> 24);
        }

        if (kind == "wavetable-bank")
        {
            for (int i = 0; i < 64; i++) page[i] = (byte)(page[i] % 207);
        }

        if (kind != "six-op-bank" || !(d.TryGetProperty("syx", out JsonElement syx) && syx.GetBoolean())) return page;
        byte[] file = new byte[MacroUserData.SyxSize];
        byte[] header = [0xF0, 0x43, 0x00, 0x09, 0x20, 0x00];
        header.CopyTo(file, 0);
        page.CopyTo(file, 6);
        int sum = page.Sum(b => b);
        file[6 + MacroUserData.PageSize] = (byte)((-sum) & 0x7F);
        file[^1] = 0xF7;
        return file;
    }

    private static float[] CurveOf(JsonElement points, int length)
    {
        JsonElement[] p = [.. points.EnumerateArray()];
        float[] output = new float[length];
        int j = 0;
        for (int i = 0; i < length; i++)
        {
            while (j + 1 < p.Length && p[j + 1][0].GetInt32() <= i) j++;
            output[i] = (float)(p[j][1].GetDouble() / 100);
        }

        return output;
    }

    private static Dictionary<string, string> DefaultsOf()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "spec", "templates", "macro.json")));
        Dictionary<string, string> defaults = [];
        foreach (JsonElement p in doc.RootElement.GetProperty("parameters").EnumerateArray())
        {
            defaults[p.GetProperty("name").GetString()!] = p.TryGetProperty("default", out JsonElement d) ? d.ToString() : string.Empty;
        }

        return defaults;
    }

    private static JsonElement Load(string path)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    private static string FindRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "spec-tests"))) root = Path.GetDirectoryName(root);
        return root ?? throw new DirectoryNotFoundException("spec-tests");
    }
}
