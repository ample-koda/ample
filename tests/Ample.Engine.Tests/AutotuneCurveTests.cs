using System.Globalization;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The amount of the autotune follows a curve (owner, 2026-12-02): read per analysis step of the pitch track and smoothed, so the strength of the correction
/// glides from natural to hard-tuned and never steps from one frame to the next.
/// </summary>
public sealed class AutotuneCurveTests
{
    private const int Rate = 16000;
    private static readonly bool[] CMajor = [true, false, true, false, true, true, false, true, false, true, false, true];

    // a voice that sings 40 cents flat of A4 for four seconds (a step every 10 ms), with a gap in the middle
    internal static Autotune.Track FlatTrack() => new(Rate / 100, [.. Enumerable.Range(0, 400).Select(f => f is >= 190 and < 200 ? double.NaN : 68.6)]);

    private static Autotune.Settings Settings(double amount, double[]? curve = null) => new(CMajor, 0, amount, 0, 1) { AmountCurve = curve };

    [Fact]
    public void A_constant_amount_curve_is_the_fixed_amount_step_for_step()
    {
        Autotune.Track track = FlatTrack();
        double[] curve = [.. Enumerable.Repeat(0.35, track.Midi.Length)];
        Assert.Equal(Autotune.Corrections(track, Settings(0.35), [], []), Autotune.Corrections(track, Settings(1, curve), [], []));
    }

    [Fact]
    public void The_correction_follows_the_amount_curve_and_glides_where_the_curve_jumps()
    {
        Autotune.Track track = FlatTrack();
        // natural for a second, then a jump to fully tuned, as an lfo square or two auto points close together would write it
        double[] curve = [.. Enumerable.Range(0, track.Midi.Length).Select(f => f < 100 ? 0.0 : 1.0)];
        double[] c = Autotune.Corrections(track, Settings(1, curve), [], []);
        Assert.Equal(0, c[50], 6);
        Assert.Equal(0.4, c[300], 3);
        // the jump is spread over several steps: no step of 10 ms moves the correction by more than a quarter of the way (the amount glides over 50 ms)
        double largest = Enumerable.Range(1, 180).Max(f => Math.Abs(c[f] - c[f - 1]));
        Assert.True(largest < 0.1, string.Create(CultureInfo.InvariantCulture, $"a step of {largest:F3} semitones in 10 ms"));
        Assert.True(c[100] < 0.2 && c[110] > 0.3, string.Create(CultureInfo.InvariantCulture, $"{c[100]:F3} at the jump, {c[110]:F3} 100 ms later"));
    }

    [Fact]
    public async Task The_block_reads_its_amount_as_a_curve()
    {
        // a sine 40 cents flat of A4 for two bars of a second, amount from 0 to 100: the first bar stays near the sung pitch, the second is pulled to A4
        short[] tone = [.. Enumerable.Range(0, 2 * Rate).Select(i => (short)Math.Round(9000 * Math.Sin(2 * Math.PI * 440 * Math.Pow(2, -0.4 / 12) * i / Rate)))];
        BlockNode block = new() { Type = "autotune", Name = "a" };
        block.Parameters.Add(new Parameter("key", "C major", 0));
        block.Parameters.Add(new Parameter("speed", "0", 0));
        block.Parameters.Add(new Parameter("humanize", "0", 0));
        block.Parameters.Add(new Parameter("amount", "auto(1:0, 2:0, 2.3:100, 3:100)", 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["autotune"], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["in"] = Wav.Encode(tone, Rate) }, 0, Path.GetTempPath());
        short[] y = Wav.Decode((await ExtraEffects.All.Single(r => r.BlockType == "autotune").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data).Samples;
        Autotune.Track after = Autotune.Detect(y, Rate);
        double Cents(int fromStep, int toStep) => 100 * (after.Midi.Skip(fromStep).Take(toStep - fromStep).Where(m => !double.IsNaN(m)).Average() - 69);
        double first = Cents(20, 90), second = Cents(140, 190);
        string numbers = string.Create(CultureInfo.InvariantCulture, $"cents from A4: bar 1 {first:F1}, bar 2 {second:F1}");
        Assert.True(first < -30, numbers);
        Assert.True(Math.Abs(second) < 8, numbers);
    }

    [Fact]
    public void The_curve_case_is_the_shared_corpus()
    {
        // the browser twin (web/lib/test/autotune-curves.test.mjs) computes the same corrections from the same track and curve
        Autotune.Track track = FlatTrack();
        double[] curve = [.. Enumerable.Range(0, track.Midi.Length).Select(f => f < 100 ? 0.0 : f < 250 ? 0.6 : 0.2 + (0.8 * (f - 250) / 150.0))];
        double[] c = Autotune.Corrections(track, new Autotune.Settings(CMajor, 20, 1, 0.3, 1) { AmountCurve = curve }, [], []);
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "spec-tests"))) root = Path.GetDirectoryName(root);
        string file = Path.Combine(root ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "curves", "autotune.json");
        if (Environment.GetEnvironmentVariable("AMPLE_WRITE_CORPUS") == "1")
        {
            const string Comment = "The amount curve of the autotune (AutotuneCurveTests): a track 40 cents flat of A4, 400 steps of 10 ms with a gap at 190-199, " +
                "C major, speed 20 ms, humanize 30 %, the amount per step; the corrections in semitones.";
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { comment = Comment, curve, corrections = c }) + "\n");
        }

        double[] expected = [.. System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("corrections").EnumerateArray().Select(e => e.GetDouble())];
        Assert.Equal(expected.Length, c.Length);
        for (int f = 0; f < c.Length; f++) Assert.Equal(expected[f], c[f], 9);
    }
}
