using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Curves step 7: low, high, width, sibilance, shift, mix and gain of the vocoder follow curves, without steps or clicks.</summary>
public sealed class VocoderCurveTests
{
    private const int Rate = 16000;

    // a voice that says "ah-ee" (two formant-like tones that swap) and a saw carrier, two bars of a second each
    private static short[] Voice() => [.. Enumerable.Range(0, 2 * Rate).Select(i =>
        (short)Math.Round((6000 * Math.Sin(2 * Math.PI * (i < Rate ? 700 : 300) * i / Rate)) + (3000 * Math.Sin(2 * Math.PI * (i < Rate ? 1200 : 2300) * i / Rate))))];

    private static short[] Saw() => [.. Enumerable.Range(0, 2 * Rate).Select(i => (short)Math.Round(8000 * ((((i * 110.0 / Rate) % 1) * 2) - 1)))];

    internal static async Task<short[]> Render(string settings, short[]? voice = null, short[]? carrier = null)
    {
        BlockNode block = new() { Type = "vocoder", Name = "v" };
        if (settings.StartsWith("voice=s;", StringComparison.Ordinal))
        {
            // a case of the shared corpus with the voice that ends in an s (VowelThenS)
            settings = settings["voice=s;".Length..];
            voice ??= VowelThenS();
        }

        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('='))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        Dictionary<string, byte[]> inputs = new() { ["modulator"] = Wav.Encode(voice ?? Voice(), Rate), ["carrier"] = Wav.Encode(carrier ?? Saw(), Rate) };
        // seed 0, as Build gives an effect (BuildEngine.IsSeedFree)
        RenderRequest request = new(block, EngineRig.Spec.Templates["vocoder"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 0, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "vocoder").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Theory]
    [InlineData("low", "200")]
    [InlineData("high", "5000")]
    [InlineData("width", "200")]
    [InlineData("sibilance", "60")]
    [InlineData("shift", "5")]
    [InlineData("mix", "70")]
    [InlineData("gain", "-6")]
    public async Task A_constant_curve_is_the_fixed_value_sample_for_sample(string name, string value) =>
        Assert.Equal(await Render($"{name}={value}"), await Render($"{name}=auto(1:{value}, 3:{value})"));

    [Theory]
    [InlineData("shift=auto(1:-12, 3:12)", "shift=-12")]
    [InlineData("low=auto(1:80, 3:600);high=auto(1:3000, 3:9000)", "low=80;high=3000")]
    [InlineData("width=auto(1:60, 3:280)", "width=60")]
    [InlineData("mix=auto(1:0, 3:100);gain=auto(1:-12, 3:6)", "mix=0;gain=-12")]
    public async Task A_moving_value_follows_its_curve_without_a_click(string moving, string start)
    {
        short[] y = await Render(moving), still = await Render(start);
        Assert.NotEqual(still.Skip(Rate).ToArray(), y.Skip(Rate).ToArray());
        // the carrier (a saw of 8000) moves at most 16000 between two samples at its jump; nothing of the curve adds a larger step
        int step = Enumerable.Range(1, y.Length - 1).Max(i => Math.Abs(y[i] - y[i - 1])), stillStep = Enumerable.Range(1, still.Length - 1).Max(i => Math.Abs(still[i] - still[i - 1]));
        Assert.True(step < Math.Max(stillStep, 4000) * 2, $"a step of {step} against {stillStep} without the curve");
    }

    /// <summary>The level of eight equal parts of a render, in dB: the shared case of the two runtimes (web/lib/test/clientside-vocoder.test.mjs reads it too).</summary>
    internal static double[] Levels(short[] y) => [.. Enumerable.Range(0, 8).Select(k =>
        10 * Math.Log10(Math.Max(1e-9, y.Skip(k * y.Length / 8).Take(y.Length / 8).Average(v => (double)v * v))))];

    private static string CorpusFile(string name)
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "spec-tests"))) root = Path.GetDirectoryName(root);
        return Path.Combine(root ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "curves", name);
    }

    // the band settings the browser twin must follow too (plan/findings.md 2026-12-02): each render as the level in dB of eight equal parts, against a full-scale sample
    private static readonly string[] BandCases = ["width=60", "width=250", "shift=-12", "shift=12", "low=300;high=3000", "bands=8;width=100", "sibilance=100", "sibilance=0",
        "voice=s;sibilance=0", "voice=s;sibilance=35", "voice=s;sibilance=100", "voice=s;sibilance=auto(1:0, 3:100)"];

    [Fact]
    public async Task The_band_cases_are_the_shared_corpus()
    {
        string file = CorpusFile("vocoder-bands.json");
        List<object> cases = [];
        foreach (string settings in BandCases) cases.Add(new { settings, levels = Levels(await Render(settings)) });
        if (Environment.GetEnvironmentVariable("AMPLE_WRITE_CORPUS") == "1")
        {
            const string Comment = "The vocoder of VocoderCurveTests (a voice of two tones, a saw of 110 Hz, 16 kHz, two bars of a second, seed 0) with each band setting " +
                "(voice=s: the voice VowelThenS, an ah and then an s); " +
                "the level in dB of eight equal parts, in 16-bit sample units. The browser twin (web/lib/test/vocoder-curves.test.mjs) is checked against them within 0.5 dB.";
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { comment = Comment, cases }) + Environment.NewLine);
        }

        System.Text.Json.JsonElement saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("cases");
        for (int c = 0; c < BandCases.Length; c++)
        {
            double[] levels = Levels(await Render(BandCases[c]));
            double[] expected = [.. saved[c].GetProperty("levels").EnumerateArray().Select(e => e.GetDouble())];
            for (int k = 0; k < 8; k++) Assert.Equal(expected[k], levels[k], 6);
        }
    }

    [Fact]
    public async Task The_curve_case_is_the_shared_corpus()
    {
        string file = CorpusFile("vocoder.json");
        const string Settings = "shift=auto(1:-12, 3:12);width=auto(1:60, 3:250);low=auto(1:80, 3:300);high=auto(1:3000, 3:7000);mix=auto(1:40, 3:100);gain=auto(1:-6, 3:3)";
        const string Start = "shift=-12;width=60;low=80;high=3000;mix=40;gain=-6";   // the values where the curves start: the twin is compared by how far each part moves from them
        double[] start = Levels(await Render(Start));
        double[] levels = [.. Levels(await Render(Settings)).Select((level, k) => level - start[k])];
        if (Environment.GetEnvironmentVariable("AMPLE_WRITE_CORPUS") == "1")
        {
            const string Comment = "Curves step 7: the vocoder of VocoderCurveTests (a voice of two tones, a saw of 110 Hz, 16 kHz, two " +
                "bars of a second) with these curves; the level in dB of eight equal parts. The levels are in dB against " +
                "the same render with the start values (start): the JS twin is checked against them within 0.5 dB.";
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { comment = Comment, settings = Settings, start = Start, levels }) + Environment.NewLine);
        }

        double[] expected = [.. System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("levels").EnumerateArray().Select(e => e.GetDouble())];
        for (int k = 0; k < 8; k++) Assert.Equal(expected[k], levels[k], 6);
    }

    // a voice that says "ah" for a second, then "ss" for a second (noise with its energy above 4 kHz, from a fixed generator)
    internal static short[] VowelThenS()
    {
        uint rng = 12345;
        double last = 0;
        return [.. Enumerable.Range(0, 2 * Rate).Select(i =>
        {
            if (i < Rate) return (short)Math.Round(6000 * Math.Sin(2 * Math.PI * 700 * i / Rate));
            rng = (rng * 1103515245u) + 12345u;
            double noise = (((rng >> 16) & 0x7FFF) / 16384.0) - 1, high = noise - last;   // a difference: a rising slope, most energy near the top
            last = noise;
            return (short)Math.Round(3000 * high);
        })];
    }

    /// <summary>The energy above 5 kHz of a part of a render in dB (two cascaded high-passes at 5 kHz, q 0.707).</summary>
    internal static double HighEnergyDb(short[] y, int from, int length)
    {
        double w = 2 * Math.PI * 5000 / Rate, alpha = Math.Sin(w) / (2 * 0.7071), cos = Math.Cos(w), a0 = 1 + alpha;
        double b0 = (1 + cos) / 2 / a0, b1 = -(1 + cos) / a0, a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
        double[] x = [.. y.Select(v => (double)v)];
        for (int pass = 0; pass < 2; pass++)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double o = (b0 * x[i]) + (b1 * x1) + (b0 * x2) - (a1 * y1) - (a2 * y2);
                x2 = x1; x1 = x[i]; y2 = y1; y1 = o; x[i] = o;
            }
        }

        return 10 * Math.Log10(Math.Max(1e-9, x.Skip(from).Take(length).Average(v => v * v)));
    }

    [Fact]
    public async Task Sibilance_puts_the_s_back_above_5_kHz_and_its_curve_is_heard()
    {
        // owner 2026-12-02 (findings: the sibilance did nothing): an s of the voice gives noise above 5 kHz in proportion to sibilance
        short[] voice = VowelThenS();
        double none = HighEnergyDb(await Render("sibilance=0", voice), Rate + 1600, Rate - 3200);
        double half = HighEnergyDb(await Render("sibilance=35", voice), Rate + 1600, Rate - 3200);
        double full = HighEnergyDb(await Render("sibilance=100", voice), Rate + 1600, Rate - 3200);
        Assert.True(full - none > 10, $"sibilance 100 gives {full - none:F1} dB more above 5 kHz than 0 (35: {half - none:F1} dB)");
        // the level of the whole take is matched to the carrier, so the steps are not in proportion (with gain 0.5: 0 to 35 adds 6.7 dB, 35 to 100 another 7.8 dB)
        Assert.True(half - none > 5 && full - half > 3, $"35 lies between: {none:F1}, {half:F1}, {full:F1} dB");
        double curved = HighEnergyDb(await Render("sibilance=auto(1:0, 2:0, 3:100)", voice), Rate + 1600, Rate - 3200);
        Assert.True(curved - none > 6, $"the curve gives {curved - none:F1} dB more above 5 kHz in its second bar");
    }
}
