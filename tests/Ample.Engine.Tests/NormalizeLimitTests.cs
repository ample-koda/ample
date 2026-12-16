using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The normalize block in loudness mode: the message when the target is missed, and <c>limit on</c> that reaches it (song findings, 2026-12-06).</summary>
[Trait("Category", "Effects")]
public sealed class NormalizeLimitTests
{
    private const int Rate = 16000;

    private static short[] Peaky(int seconds)
    {
        short[] samples = new short[Rate * seconds];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)Math.Round(650 * Math.Sin(2 * Math.PI * 997 * i / Rate));
        }

        for (int s = 0; s < seconds; s++)
        {
            samples[s * Rate + 100] = 29000;
        }

        return samples;
    }

    private static async Task<IReadOnlyList<RenderOutput>> RenderAsync(Dictionary<string, string> parameters, short[] input)
    {
        BlockNode block = new() { Type = "normalize", Name = "n" };
        foreach ((string name, string value) in parameters)
        {
            block.Parameters.Add(new Parameter(name, value, 0));
        }

        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["normalize"], Rate, Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        return await ExtraEffects.All.Single(r => r.BlockType == "normalize").RenderAsync(request, CancellationToken.None);
    }

    private static double Lufs(IReadOnlyList<RenderOutput> outputs) => Loudness.IntegratedLufs(Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples, Rate, SampleMath.Legacy) ?? double.NaN;

    private static string? Report(IReadOnlyList<RenderOutput> outputs) =>
        outputs.FirstOrDefault(o => o.Role == "report") is { } r ? Encoding.UTF8.GetString(r.Data) : null;

    [Theory]
    [InlineData(32000.0, -30.0, "loudness", -1.0, -18.0, 48.0)]
    [InlineData(500.0, -40.0, "loudness", -1.0, -18.0, 48.0)]
    [InlineData(500.0, -40.0, "loudness", -1.0, -18.0, 12.0)]
    [InlineData(20000.0, -12.0, "loudness", -1.0, -18.0, 48.0)]
    [InlineData(20000.0, -12.0, "peak", -3.0, -18.0, 48.0)]
    [InlineData(100.0, -60.0, "peak", -1.0, -18.0, 20.0)]
    public void With_limit_off_the_gain_is_the_one_of_before(double peak, double lufs, string mode, double peakTarget, double target, double maxGain)
    {
        double legacy;
        {
            double gainDb = 0;
            double peakDb = 20 * Math.Log10(peak / 32768);
            if (mode == "loudness")
            {
                gainDb = target - lufs;
                gainDb = Math.Min(gainDb, -0.1 - peakDb);
            }
            else
            {
                gainDb = peakTarget - peakDb;
            }

            gainDb = Math.Clamp(gainDb, -60, maxGain);
            legacy = Dsp.DbToLinear(gainDb, SampleMath.Legacy);
        }

        Assert.Equal(legacy, NormalizeRenderer.GainOf(peak, () => lufs, mode, peakTarget, target, maxGain, SampleMath.Legacy));
    }

    [Fact]
    public async Task A_missed_loudness_target_says_how_far_it_stayed_and_why()
    {
        IReadOnlyList<RenderOutput> peak = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24" }, Peaky(2));
        string text = Report(peak)!;
        Assert.Contains("-24.0 LUFS asked", text, StringComparison.Ordinal);
        Assert.Contains("reached; the peak stops it", text, StringComparison.Ordinal);
        double reached = double.Parse(text.Split(" LUFS asked, ")[1].Split(' ')[0], CultureInfo.InvariantCulture);
        Assert.InRange(Lufs(peak) - reached, -0.3, 0.3);

        IReadOnlyList<RenderOutput> capped = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24", ["max_gain"] = "3", ["limit"] = "on" }, Peaky(2));
        Assert.Contains("max_gain stops it", Report(capped)!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reached_target_and_the_peak_mode_say_nothing()
    {
        short[] quiet = [.. Enumerable.Range(0, Rate * 2).Select(i => (short)Math.Round(300 * Math.Sin(2 * Math.PI * 997 * i / Rate)))];
        Assert.Null(Report(await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24" }, quiet)));
        Assert.Null(Report(await RenderAsync(new() { ["mode"] = "peak" }, Peaky(2))));
    }

    [Fact]
    public async Task Limit_on_reaches_the_target_under_the_ceiling_and_is_the_same_every_time()
    {
        IReadOnlyList<RenderOutput> off = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24" }, Peaky(3));
        IReadOnlyList<RenderOutput> on = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24", ["limit"] = "on" }, Peaky(3));
        Assert.True(Lufs(off) < -28, $"off {Lufs(off)}");
        Assert.InRange(Lufs(on), -24.3, -23.7);
        Assert.Null(Report(on));
        short[] samples = Wav.Decode(on.Single(o => o.Role == "out").Data).Samples;
        Assert.True(samples.Max(s => Math.Abs((int)s)) <= (int)(32767 * Math.Pow(10, -0.1 / 20)) + 1, "peak over -0.1 dBFS");
        IReadOnlyList<RenderOutput> again = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24", ["limit"] = "on" }, Peaky(3));
        Assert.Equal(on.Single(o => o.Role == "out").Data, again.Single(o => o.Role == "out").Data);
    }

    [Fact]
    public async Task Limit_off_and_a_missing_limit_give_the_same_bytes()
    {
        IReadOnlyList<RenderOutput> none = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24" }, Peaky(2));
        IReadOnlyList<RenderOutput> off = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = "-24", ["limit"] = "off" }, Peaky(2));
        Assert.Equal(none.Single(o => o.Role == "out").Data, off.Single(o => o.Role == "out").Data);
    }

    [Theory]
    [InlineData("-3")]
    [InlineData("-2")]
    [InlineData("-1")]
    public async Task Limit_on_that_runs_out_of_corrections_says_how_far_it_stayed(string target)
    {
        IReadOnlyList<RenderOutput> on = await RenderAsync(new() { ["mode"] = "loudness", ["loudness"] = target, ["limit"] = "on" }, Peaky(3));
        string text = Report(on)!;
        Assert.NotNull(text);
        Assert.Contains("iteration_limit stops it", text, StringComparison.Ordinal);
        double reached = double.Parse(text.Split(" LUFS asked, ")[1].Split(' ')[0], CultureInfo.InvariantCulture);
        Assert.InRange(Lufs(on) - reached, -0.1, 0.1);
        Assert.True(double.Parse(target, CultureInfo.InvariantCulture) - reached >= 0.1);
    }
}
