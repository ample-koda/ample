using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Curves step 5: the band gains and corners of the eq follow curves (auto, lfo, env), without steps or clicks.</summary>
public sealed class EqCurveTests
{
    private const int Rate = 16000;

    private static async Task<short[]> Render(string settings, short[] input)
    {
        BlockNode block = new() { Type = "eq", Name = "e" };
        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('='))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["eq"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == "eq").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    // two bars of a mix of a low and a high tone (a bar is one second here)
    private static short[] Tones() =>
        [.. Enumerable.Range(0, 2 * Rate).Select(i => (short)Math.Round((8000 * Math.Sin(2 * Math.PI * 100 * i / Rate)) + (8000 * Math.Sin(2 * Math.PI * 5000 * i / Rate))))];

    private static double Rms(short[] x, int from, int to) => Math.Sqrt(x.Skip(from).Take(to - from).Average(v => (double)v * v));

    [Fact]
    public async Task A_constant_curve_is_the_fixed_value_sample_for_sample()
    {
        short[] input = Tones();
        Assert.Equal(await Render("low=6 dB;high_hz=4000", input), await Render("low=auto(1:6, 3:6);high_hz=auto(1:4000, 3:4000)", input));
    }

    [Fact]
    public async Task A_band_gain_follows_its_curve_through_the_song()
    {
        short[] input = Tones();
        short[] y = await Render("high=auto(1:-12, 3:12)", input);   // the high band rises from -12 dB to +12 dB over two bars
        short[] down = await Render("high=-12 dB", input), up = await Render("high=12 dB", input);
        // the first and last 0.05 s sound like the fixed -12 dB and +12 dB (the curve moves 0.6 dB in that time)
        double start = Rms(y, 0, 800), end = Rms(y, (2 * Rate) - 800, 2 * Rate);
        Assert.InRange(start / Rms(down, 0, 800), 0.97, 1.05);
        Assert.InRange(end / Rms(up, (2 * Rate) - 800, 2 * Rate), 0.95, 1.03);
        Assert.True(end > start * 2, $"start {start:F0}, end {end:F0}");
    }

    [Fact]
    public async Task A_moving_corner_and_gain_make_no_click()
    {
        short[] input = Tones();
        short[] y = await Render("low=lfo(2, -12, 12);low_hz=auto(1:80, 3:1500);high_hz=lfo(2, 2000, 9000)", input);
        // the largest step between two samples stays near that of the input (two tones of 8000 at most move about 8000 * 2 pi * 5000 / 16000 a sample)
        int inputStep = Enumerable.Range(1, input.Length - 1).Max(i => Math.Abs(input[i] - input[i - 1]));
        int outputStep = Enumerable.Range(1, y.Length - 1).Max(i => Math.Abs(y[i] - y[i - 1]));
        Assert.True(outputStep < inputStep * 4, $"a step of {outputStep} against {inputStep} in the input");
    }

    private static async Task<short[]> RenderPeq(string settings, short[] input)
    {
        BlockNode block = new() { Type = "peq", Name = "p" };
        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('='))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["peq"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
        IBlockRenderer peq = ExtraEffects.All.Single(r => r.BlockType == "peq");
        IReadOnlyList<RenderOutput> outputs = await peq.RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Fact]
    public async Task A_peq_band_with_a_constant_curve_is_the_fixed_band_and_a_sweep_makes_no_click()
    {
        short[] input = Tones();
        Assert.Equal(await RenderPeq("band3_gain=6 dB;band3_hz=1000", input), await RenderPeq("band3_gain=auto(1:6, 3:6);band3_hz=auto(1:1000, 3:1000)", input));
        short[] swept = await RenderPeq("band3_gain=auto(1:-12, 3:12);band3_hz=auto(1:100, 3:8000);band3_q=4", input);
        int inputStep = Enumerable.Range(1, input.Length - 1).Max(i => Math.Abs(input[i] - input[i - 1]));
        int outputStep = Enumerable.Range(1, swept.Length - 1).Max(i => Math.Abs(swept[i] - swept[i - 1]));
        Assert.True(outputStep < inputStep * 4, $"a step of {outputStep} against {inputStep} in the input");
        Assert.NotEqual(await RenderPeq("band3_gain=6 dB;band3_hz=1000", input), swept);
    }

    private static async Task<short[]> RenderFilter(string settings, short[] input)
    {
        BlockNode block = new() { Type = "filter", Name = "f" };
        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('='))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["filter"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == "filter").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Theory]
    [InlineData("model=clean;type=peak;cutoff=1000 Hz", "gain", "6", "auto(1:6, 3:6)")]
    [InlineData("model=clean;type=formant;cutoff=1000 Hz", "vowel", "2", "auto(1:2, 3:2)")]
    [InlineData("model=clean;cutoff=1000 Hz", "drive", "40", "auto(1:40, 3:40)")]
    [InlineData("cutoff=300 Hz;lfo_rate=1/4", "lfo_depth", "2", "auto(1:2, 3:2)")]
    public async Task A_filter_value_with_a_constant_curve_is_the_fixed_value(string common, string name, string value, string curve)
    {
        short[] input = Tones();
        Assert.Equal(await RenderFilter($"{common};{name}={value}", input), await RenderFilter($"{common};{name}={curve}", input));
    }

    [Theory]
    [InlineData("model=clean;type=formant;cutoff=1000 Hz", "vowel=auto(1:0, 3:4)", "vowel=0")]
    [InlineData("model=clean;type=peak;cutoff=1000 Hz", "gain=auto(1:-12, 3:12)", "gain=-12")]
    [InlineData("cutoff=300 Hz;lfo_rate=1/4", "lfo_depth=auto(1:0, 3:5)", "lfo_depth=0")]
    public async Task A_filter_value_follows_its_curve_without_a_click(string common, string moving, string start)
    {
        short[] input = Tones();
        short[] y = await RenderFilter($"{common};{moving}", input), still = await RenderFilter($"{common};{start}", input);
        Assert.Equal(still.Take(16).ToArray(), y.Take(16).ToArray());   // the same at the start
        Assert.NotEqual(still.Skip(Rate).ToArray(), y.Skip(Rate).ToArray());   // and moved later
        int inputStep = Enumerable.Range(1, input.Length - 1).Max(i => Math.Abs(input[i] - input[i - 1]));
        int outputStep = Enumerable.Range(1, y.Length - 1).Max(i => Math.Abs(y[i] - y[i - 1]));
        Assert.True(outputStep < inputStep * 4, $"a step of {outputStep} against {inputStep} in the input");
    }

    private static async Task<short[]> RenderDeEsser(string settings, short[] input)
    {
        BlockNode block = new() { Type = "deesser", Name = "d" };
        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('='))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["deesser"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == "deesser").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Fact]
    public async Task The_de_esser_split_follows_a_frequency_curve()
    {
        short[] input = Tones();
        Assert.Equal(await RenderDeEsser("threshold=-40 dB;frequency=4000", input), await RenderDeEsser("threshold=-40 dB;frequency=auto(1:4000, 3:4000)", input));
        short[] moving = await RenderDeEsser("threshold=-40 dB;frequency=auto(1:2000, 3:7000)", input);
        Assert.Equal(await RenderDeEsser("threshold=-40 dB;frequency=2000", input).ContinueWith(t => t.Result.Take(16).ToArray()), moving.Take(16).ToArray());
        Assert.NotEqual(await RenderDeEsser("threshold=-40 dB;frequency=2000", input), moving);
    }

    [Fact]
    public async Task A_peq_q_follows_its_curve()
    {
        // owner 2026-12-02: q too, every 32 samples like hz and gain
        short[] input = Tones();
        Assert.Equal(await RenderPeq("band3_gain=12 dB;band3_hz=5000;band3_q=8", input), await RenderPeq("band3_gain=12 dB;band3_hz=5000;band3_q=auto(1:8, 3:8)", input));
        short[] narrowing = await RenderPeq("band3_gain=12 dB;band3_hz=5000;band3_q=auto(1:0.5, 3:12)", input);
        Assert.Equal((await RenderPeq("band3_gain=12 dB;band3_hz=5000;band3_q=0.5", input)).Take(32).ToArray(), narrowing.Take(32).ToArray());
        Assert.NotEqual(await RenderPeq("band3_gain=12 dB;band3_hz=5000;band3_q=0.5", input), narrowing);
    }
}
