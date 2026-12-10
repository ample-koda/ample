using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The shared corpus of the mda-piano block (spec-tests/mda-piano/render-cases.json), read by web/lib/test/mda-piano-twin.test.mjs too: notes and knobs as
/// text, rendered at the case's rate. The hash is FNV-1a over the float bits of left, then right, so the browser twin gives the same samples bit for bit.
/// </summary>
public sealed class MdaPianoCorpusTests
{
    private static readonly string Root = FindRoot();
    private static readonly JsonElement Corpus = Load(Path.Combine(Root, "spec-tests", "mda-piano", "render-cases.json"));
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
        Assert.Equal(c.GetProperty("hash").GetString(), "0x" + Render(c).ToString("x8", CultureInfo.InvariantCulture));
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
        MdaPianoRenderer.Knobs k = MdaPianoRenderer.Knobs.Of(Text) with { Nearest = Text("rounding") == "nearest" };
        List<(long, long, int, int)> notes = [];
        foreach (JsonElement n in c.GetProperty("notes").EnumerateArray()) notes.Add((n[0].GetInt64(), n[1].GetInt64(), n[2].GetInt32(), n[3].GetInt32()));
        float[] l = new float[length], r = new float[length];
        MdaPianoRenderer.Render(k, notes, rate, l, r);
        uint h = 2166136261;
        foreach (float[] channel in new[] { l, r })
        {
            foreach (float v in channel) h = unchecked((h ^ BitConverter.SingleToUInt32Bits(v)) * 16777619);
        }

        return h;
    }

    private static Dictionary<string, string> DefaultsOf()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "spec", "templates", "mda-piano.json")));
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
