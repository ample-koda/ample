using System.Text.Json;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The modulation matrix of the voice engine (plan instrument-depth ID05): the shared corpus that web/lib/test/voice-modmatrix.test.mjs reads too.</summary>
public sealed class VoiceModMatrixTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "voice-modmatrix", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/voice-modmatrix/cases.json not found");
    }

    private static string S(JsonElement e, string name, string fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetString()! : fallback;

    private static double D(JsonElement e, string name, double fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetDouble() : fallback;

    private static ModSlot Slot(JsonElement e) => new(S(e, "source", ""), S(e, "destination", ""), D(e, "amount", 1), S(e, "curve", "linear"), S(e, "via", ""), D(e, "smoothMs", 0),
        e.TryGetProperty("table", out JsonElement t) ? [.. t.EnumerateArray().Select(x => x.GetDouble())] : null, (int)D(e, "stepCc", 0));

    private static (int, int, int, int) Counts(JsonElement e) =>
        (e.GetProperty("oscillators").GetInt32(), e.GetProperty("filters").GetInt32(), e.GetProperty("envelopes").GetInt32(), e.GetProperty("lfos").GetInt32());

    private static double[] Values(IEnumerable<(string Name, double Value)> o)
    {
        double[] v = new double[ModSources.All.Count];
        foreach ((string k, double x) in o) v[ModSources.Index(k)] = x;
        return v;
    }

    private static double[] Values(JsonElement frame) => Values(frame.EnumerateObject().Select(p => (p.Name, p.Value.GetDouble())));

    private static void Near(double a, double b, string what) => Assert.True(Math.Abs(a - b) <= 1e-9, $"{what}: {a} against {b}");

    [Fact]
    public void Every_slot_set_destination_random_key_age_accent_and_follower_of_the_corpus_gives_the_same_value()
    {
        using JsonDocument doc = Read();
        JsonElement root = doc.RootElement;
        int rate = root.GetProperty("rate").GetInt32();
        (int, int, int, int) counts = Counts(root.GetProperty("counts"));
        Assert.Equal(root.GetProperty("sourceNames").EnumerateArray().Select(n => n.GetString()), ModSources.All);
        double[][] frames = [.. root.GetProperty("frames").EnumerateArray().Select(Values)];
        foreach (JsonElement c in root.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            ModMatrix m = new([.. c.GetProperty("slots").EnumerateArray().Select(Slot)], rate);
            Assert.Equal(c.GetProperty("destinations").EnumerateArray().Select(n => n.GetString()), m.Destinations);
            JsonElement[] expected = [.. c.GetProperty("offsets").EnumerateArray()];
            for (int i = 0; i < frames.Length; i++)
            {
                m.Evaluate(frames[i]);
                double[] want = [.. expected[i].EnumerateArray().Select(x => x.GetDouble())];
                for (int d = 0; d < want.Length; d++) Near(m.Offsets[d], want[d], $"{id} frame {i} destination {d}");
            }
        }

        foreach (JsonElement d in root.GetProperty("destinations").EnumerateArray())
        {
            string path = d.GetProperty("path").GetString()!;
            ModDestination dest = ModDestinations.Find(path, counts) ?? throw new InvalidOperationException(path);
            Near(ModDestinations.Apply(dest, d.GetProperty("base").GetDouble(), d.GetProperty("offset").GetDouble()), d.GetProperty("value").GetDouble(), path);
        }

        foreach (JsonElement p in root.GetProperty("missing").EnumerateArray()) Assert.Null(ModDestinations.Find(p.GetString()!, counts));
        foreach (JsonElement r in root.GetProperty("randoms").EnumerateArray())
            Near(ModSources.Random((ulong)r.GetProperty("seed").GetInt64(), r.GetProperty("note").GetInt64()), r.GetProperty("value").GetDouble(), "random");
        foreach (JsonElement k in root.GetProperty("keys").EnumerateArray()) Near(ModSources.Key(k.GetProperty("note").GetInt32()), k.GetProperty("value").GetDouble(), "key");
        foreach (JsonElement a in root.GetProperty("ages").EnumerateArray()) Near(ModSources.Age(a.GetProperty("seconds").GetDouble()), a.GetProperty("value").GetDouble(), "age");
        foreach (JsonElement a in root.GetProperty("accent").EnumerateArray())
            Near(new AccentSpec(a.GetProperty("threshold").GetInt32(), a.GetProperty("amount").GetDouble()).Value(a.GetProperty("velocity").GetInt32()), a.GetProperty("value").GetDouble(), "accent");
        JsonElement f = root.GetProperty("follower");
        EnvelopeFollower follower = new(f.GetProperty("attackMs").GetDouble(), f.GetProperty("releaseMs").GetDouble(), rate);
        double[] input = [.. f.GetProperty("input").EnumerateArray().Select(x => x.GetDouble())], output = [.. f.GetProperty("values").EnumerateArray().Select(x => x.GetDouble())];
        for (int i = 0; i < input.Length; i++) Near(follower.Process(input[i]), output[i], $"follower {i}");
    }

    [Fact]
    public void Slots_add_up_via_scales_them_and_smoothing_starts_again_at_a_note()
    {
        ModMatrix m = new([new("env1", "osc1.pitch", 0.5), new("env2", "osc1.pitch", -0.5, "exponential")], 1000);
        m.Evaluate(Values([("env1", 1), ("env2", 0.5)]));
        Near(m.OffsetOf("osc1.pitch"), 0.5 - (0.5 * 0.25), "sum");
        Near(m.OffsetOf("nothing"), 0, "unused");
        ModMatrix v = new([new("pitchbend", "amp.pitch", 1, "s-curve", "modwheel")], 1000);
        v.Evaluate(Values([("pitchbend", -0.5), ("modwheel", 0.5)]));
        Near(v.OffsetOf("amp.pitch"), -0.5 * 0.5, "s-curve of -0.5 times the wheel");
        ModMatrix s = new([new("constant", "amp.level", 1, "linear", "", 10)], 1000);
        double[] one = Values([("constant", 1)]);
        s.Evaluate(one);
        double first = s.OffsetOf("amp.level");
        Assert.InRange(first, 0.0001, 0.2);
        for (int i = 0; i < 100; i++) s.Evaluate(one);
        Assert.True(s.OffsetOf("amp.level") > 0.99);
        s.Reset();
        s.Evaluate(one);
        Near(s.OffsetOf("amp.level"), first, "reset");
    }

    [Fact]
    public void A_source_via_curve_destination_amount_or_smoothing_that_does_not_exist_is_a_problem_and_so_is_a_matrix_over_the_limit()
    {
        (int, int, int, int) counts = (2, 1, 2, 1);
        ModSlot[] bad =
        [
            new("env9", "filter1.cutoff"), new("env1", "filter2.cutoff"), new("env1", "filter1.cutoff", 1, "linear", "x9"), new("env1", "filter1.cutoff", 1, "wavy"),
            new("env1", "filter1.cutoff", 2), new("env1", "filter1.cutoff", 1, "linear", "", -1),
        ];
        foreach (ModSlot s in bad) Assert.Single(ModMatrix.Problems([s], counts, null));
        Assert.Empty(ModMatrix.Problems([new("env1", "osc2.unison.detune")], counts, null));
        ModSlot[] many = [.. Enumerable.Range(0, 33).Select(_ => new ModSlot("env1", "amp.level"))];
        Assert.Contains("33 mod-slots, the project allows 32", ModMatrix.Problems(many, counts, null)[0], StringComparison.Ordinal);
        Assert.Empty(ModMatrix.Problems(many, counts, new Dictionary<string, string> { ["mod-slots"] = "40" }));
        Assert.Throws<ArgumentException>(() => new ModMatrix([new("nope", "amp.level")], 1000));
    }
}
