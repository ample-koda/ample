using System.Text.Json;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The filters of the voice engine (plan instrument-depth ID03): the shared corpus that web/lib/test/voice-filters.test.mjs reads too, and what each filter does.</summary>
public sealed class VoiceFilterTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "voice-filters", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/voice-filters/cases.json not found");
    }

    private static string S(JsonElement e, string name, string fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetString()! : fallback;

    private static double D(JsonElement e, string name, double fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetDouble() : fallback;

    private static FilterSpec Spec(JsonElement e) => new(
        S(e, "type", "lowpass"), S(e, "model", "clean"), (int)D(e, "slope", 12), D(e, "cutoff", 1000), D(e, "resonance", 0), D(e, "drive", 0), D(e, "gainDb", 0),
        D(e, "keyTracking", 0), D(e, "velocity", 0), D(e, "envelopeAmount", 0), D(e, "vowel", 0));

    [Fact]
    public void Every_filter_case_of_the_corpus_gives_the_same_samples()
    {
        using JsonDocument doc = Read();
        int rate = doc.RootElement.GetProperty("rate").GetInt32();
        double[] input = [.. doc.RootElement.GetProperty("input").EnumerateArray().Select(v => v.GetDouble())];
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            FilterSpec spec = Spec(c.GetProperty("spec"));
            Filters f = new(spec, rate);
            double[] expected = [.. c.GetProperty("output").EnumerateArray().Select(v => v.GetDouble())];
            bool sweep = c.TryGetProperty("sweep", out JsonElement s);
            for (int i = 0; i < input.Length; i++)
            {
                double cutoff = sweep ? s[0].GetDouble() + ((s[1].GetDouble() - s[0].GetDouble()) * i / input.Length) : spec.Cutoff;
                double y = f.Process(input[i], cutoff);
                Assert.True(Math.Abs(y - expected[i]) <= 1e-9, $"{c.GetProperty("id").GetString()} {i}: {y} against {expected[i]}");
            }
        }

        foreach (JsonElement c in doc.RootElement.GetProperty("cutoffs").EnumerateArray())
        {
            double hz = Filters.CutoffFor(Spec(c.GetProperty("spec")), c.GetProperty("note").GetDouble(), c.GetProperty("velocity").GetInt32(), c.GetProperty("envelope").GetDouble(), rate);
            Assert.True(Math.Abs(hz - c.GetProperty("hz").GetDouble()) <= 1e-9);
        }
    }

    [Fact]
    public void Every_bank_of_the_corpus_gives_the_same_samples()
    {
        using JsonDocument doc = Read();
        int rate = doc.RootElement.GetProperty("rate").GetInt32();
        double[] input = [.. doc.RootElement.GetProperty("input").EnumerateArray().Select(v => v.GetDouble())];
        double[] second = [.. doc.RootElement.GetProperty("second").EnumerateArray().Select(v => v.GetDouble())];
        foreach (JsonElement k in doc.RootElement.GetProperty("banks").EnumerateArray())
        {
            FilterSpec[] specs = [.. k.GetProperty("specs").EnumerateArray().Select(Spec)];
            FilterBank bank = new(specs, k.GetProperty("routing").GetString()!, k.GetProperty("mix").GetDouble(), rate);
            double[] expected = [.. k.GetProperty("output").EnumerateArray().Select(v => v.GetDouble())];
            for (int i = 0; i < input.Length; i++)
            {
                double[] cutoffs = [.. specs.Select(s => s.Cutoff * (1 + ((double)i / input.Length)))];
                double y = bank.Process(input[i], second[i], cutoffs);
                Assert.True(Math.Abs(y - expected[i]) <= 1e-9, $"{k.GetProperty("routing").GetString()} {i}: {y} against {expected[i]}");
            }
        }

        Assert.Throws<ArgumentException>(() => new FilterBank([], "serial", 100, 44100));
        Assert.Throws<ArgumentException>(() => new FilterBank([new FilterSpec()], "crossed", 100, 44100));
    }

    // the level of a sine through a filter, after it has settled
    private static double Level(FilterSpec spec, double hz, int rate = 44100)
    {
        Filters f = new(spec, rate);
        double sum = 0;
        for (int i = 0; i < 8820; i++)
        {
            double y = f.Process(Math.Sin(2 * Math.PI * hz * i / rate), spec.Cutoff);
            if (i >= 4410) sum += y * y;
        }

        return Math.Sqrt(sum / 4410 * 2);
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("ladder")]
    [InlineData("diode")]
    public void A_low_pass_keeps_the_lows_and_takes_away_the_highs(string model)
    {
        FilterSpec spec = new(Model: model, Cutoff: 1000, Slope: 24);
        Assert.True(Level(spec, 100) > 0.5, "100 Hz passes");
        Assert.True(Level(spec, 8000) < 0.05, "8 kHz is taken away");
    }

    [Fact]
    public void A_steeper_slope_takes_away_more_and_a_high_pass_is_the_other_side()
    {
        Assert.True(Level(new FilterSpec(Slope: 48, Cutoff: 1000), 4000) < Level(new FilterSpec(Slope: 12, Cutoff: 1000), 4000) / 10);
        Assert.True(Level(new FilterSpec(Type: "highpass", Cutoff: 1000), 100) < 0.05);
        Assert.True(Level(new FilterSpec(Type: "notch", Cutoff: 1000), 1000) < 0.1);
        Assert.True(Level(new FilterSpec(Type: "peak", Cutoff: 1000, GainDb: 12), 1000) > 3);
        Assert.True(Math.Abs(Level(new FilterSpec(Type: "allpass", Cutoff: 1000), 1000) - 1) < 0.05);
        Assert.True(Level(new FilterSpec(Type: "lowshelf", Cutoff: 300, GainDb: 12), 50) > 3);
    }

    [Fact]
    public void A_ladder_near_full_resonance_rings_by_itself()
    {
        Filters f = new(new FilterSpec(Model: "ladder", Cutoff: 500, Resonance: 100, Slope: 24), 44100);
        double y = 0, late = 0;
        for (int i = 0; i < 44100; i++)
        {
            y = f.Process(i == 0 ? 0.5 : 0, 500);
            if (i > 40000) late = Math.Max(late, Math.Abs(y));
        }

        Assert.True(late > 0.01, "a ladder at full resonance keeps ringing after the impulse");
        Assert.True(double.IsFinite(y));
    }

    [Fact]
    public void A_model_refuses_a_type_it_cannot_do()
    {
        Assert.Throws<ArgumentException>(() => new Filters(new FilterSpec(Model: "ladder", Type: "peak"), 44100));
        Assert.False(Filters.Takes("diode", "highpass"));
        Assert.True(Filters.Takes("clean", "formant"));
    }

    [Theory]
    [InlineData("diode")]
    [InlineData("ladder")]
    [InlineData("clean")]
    public void A_full_sweep_at_full_resonance_and_drive_stays_below_full_scale(string model)
    {
        // a full-scale saw, the cutoff from 200 Hz to 3 kHz in a second; the review of #1674 found the diode at +7 dB here
        Filters f = new(new FilterSpec(Model: model, Slope: 24, Resonance: 100, Drive: 100), 44100);
        double peak = 0;
        for (int i = 0; i < 44100; i++)
        {
            double saw = 2 * ((i * 110.0 / 44100) % 1) - 1;
            peak = Math.Max(peak, Math.Abs(f.Process(saw, 200 * Math.Pow(15, i / 44100.0))));
        }

        Assert.True(peak < 0.891, $"{model}: peak {20 * Math.Log10(peak):0.0} dBFS, more than -1 dBFS");
    }
}
