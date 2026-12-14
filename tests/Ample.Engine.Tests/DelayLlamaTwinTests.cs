using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The shared corpus of the delay-llama and its browser twin (web/lib/clientside-delay-llama.mjs): the level of the engine in windows of
/// 0.1 s for a plain voice and for curves on gain and breath. The browser test reads the same file and must match within 0.5 dB.
/// Run with AMPLE_WRITE_CORPUS=1 to write the file again after a deliberate change of the engine.</summary>
public sealed class DelayLlamaTwinTests
{
    private const int Rate = 22050, Length = 2 * Rate, Window = Rate / 10;

    private static double[] Ramp(double from, double to) => [.. Enumerable.Range(0, Length).Select(i => from + ((to - from) * i / (Length - 1)))];

    private static (string Name, DelayLlama.Settings Settings, DelayLlama.Curves? Curves)[] Cases() =>
    [
        ("plain", new DelayLlama.Settings(GainDb: -6), null),
        ("gain-curve", new DelayLlama.Settings(GainDb: -6), new DelayLlama.Curves { GainDb = Ramp(-40, -6) }),
        ("breath-curve", new DelayLlama.Settings(GainDb: -6, Breath: 0), new DelayLlama.Curves { Breath = Ramp(0, 1) }),
        // loud (about +10 dBFS before the end of the voice): the clean limit of ample 3 and the knee of ample 1 and 2
        ("loud-clean", new DelayLlama.Settings(GainDb: 6, Mouth: 1, Leveler: 0), null),
        ("loud-knee", new DelayLlama.Settings(GainDb: 6, Mouth: 1, Leveler: 0) { Knee = true }, null),
    ];

    private static double[] Levels(double[] x)
    {
        double[] db = new double[Length / Window];
        for (int w = 0; w < db.Length; w++)
        {
            double sum = 0;
            for (int i = w * Window; i < (w + 1) * Window; i++) sum += x[i] * x[i];
            db[w] = Math.Round(10 * Math.Log10((sum / Window) + 1e-12), 3);
        }

        return db;
    }

    [Fact]
    public void The_corpus_is_the_level_of_the_engine()
    {
        string? dir = global::Ample.Testing.RepoRoot.FolderOrNull;
        string path = Path.Combine(dir!, "spec-tests", "curves", "delay-llama-twin.json");
        IReadOnlyList<DelayLlama.Note> notes = [new DelayLlama.Note(0, Length, 57, 100)];
        Dictionary<string, double[]> made = [];
        foreach ((string name, DelayLlama.Settings s, DelayLlama.Curves? c) in Cases())
        {
            (double[] left, _) = c is null ? DelayLlama.Render(notes, s, Rate, Length, 1) : DelayLlama.Render(notes, s, Rate, Length, 1, curves: c);
            made[name] = Levels(left);
        }

        if (Environment.GetEnvironmentVariable("AMPLE_WRITE_CORPUS") == "1")
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new { rate = Rate, length = Length, window = Window, levels = made }) + "\n");
        }

        Dictionary<string, double[]> stored = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path)).GetProperty("levels")
            .EnumerateObject().ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(v => v.GetDouble()).ToArray());
        foreach ((string name, double[] levels) in made) Assert.Equal(stored[name], levels);
        Assert.NotEqual(made["loud-knee"], made["loud-clean"]);
        Assert.True(made["gain-curve"][1] < made["plain"][1] - 20, made["gain-curve"][1].ToString(CultureInfo.InvariantCulture));
    }
}
