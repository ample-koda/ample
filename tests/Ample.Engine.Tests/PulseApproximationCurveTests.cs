using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The curves of granular and autotune in their real-time approximation (L-13 of the live list): the approximation is never the samples of the build, so what is compared is what the
/// value decides, bar by bar, with a tolerance that is stated here: the level of a granular within 3 dB of the build, the pitch of an autotune within 25 cents.
/// </summary>
public class PulseApproximationCurveTests
{
    private const int Rate = 44100;
    private const int Bar = Rate * 2;

    private static Func<string, string> Values(params string[] pairs) => name => pairs.FirstOrDefault(p => p.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? string.Empty;

    private static IStreamingEffect Twin(string type, bool floats, params string[] pairs) =>
        StreamingEffects.PulseApproximation(type, Values(pairs), Rate, 1,
        Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate) with { FloatTakes = floats, FloatAll = floats })!;

    private static int[] Noise(int frames)
    {
        Random random = new(5);
        return [.. Enumerable.Range(0, frames).Select(_ => random.Next(-8000, 8000))];
    }

    private static int[] Sine(double hz, int frames) => [.. Enumerable.Range(0, frames).Select(i => (int)(12000 * Math.Sin(2 * Math.PI * hz * i / Rate)))];

    private static int[] Play(IStreamingEffect twin, int[] input, long from = 0, int chunk = 480)
    {
        int[] x = [.. input];
        for (int at = 0; at < x.Length; at += chunk) twin.Process(x.AsSpan(at, Math.Min(chunk, x.Length - at)), Math.Min(chunk, x.Length - at), from + at);
        return x;
    }

    private static async Task<short[]> BuildAsync(string type, int[] input, int bars, params string[] pairs)
    {
        BlockNode block = new() { Name = "b", Type = type };
        foreach (string pair in pairs) block.Parameters.Add(new Parameter(pair[..pair.IndexOf('=', StringComparison.Ordinal)], pair[(pair.IndexOf('=', StringComparison.Ordinal) + 1)..], 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Bar, 1, bars, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["in"] = Wav.Encode([.. input.Select(v => (short)v)], Rate) }, 0, Path.GetTempPath())
        { AmpleVersion = 2 };
        return Wav.Decode((await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None)).First(o => o.Role is "audio" or "out").Data).Samples;
    }

    private static double Rms<T>(IEnumerable<T> x) where T : System.Numerics.INumber<T> => Math.Sqrt(x.Average(v => double.CreateChecked(v) * double.CreateChecked(v)));

    private static double Hz<T>(IReadOnlyList<T> x) where T : System.Numerics.INumber<T>
    {
        List<double> rises = [];
        for (int i = 1; i < x.Count; i++)
        {
            double a = double.CreateChecked(x[i - 1]), b = double.CreateChecked(x[i]);
            if (a < 0 && b >= 0) rises.Add(i - 1 + (a / (a - b)));
        }

        Assert.True(rises.Count > 1, $"no pitch in {x.Count} samples, level {(x.Count == 0 ? 0 : Rms(x))}");
        return (rises.Count - 1) * Rate / (rises[^1] - rises[0]);
    }

    // two moving values at once: the level that the grains and their overlap make goes along with the build in every bar
    [Fact]
    public async Task A_granular_with_moving_values_keeps_the_level_of_the_build_in_every_bar()
    {
        string[] moving = ["grain=auto(1:20, 6:200)", "density=auto(1:4, 6:60)", "scatter=lfo(2, 0, 40)"];
        int[] input = Noise(Bar * 6);
        short[] built = await BuildAsync("granular", input, 6, moving);
        int[] live = Play(Twin("granular", false, moving), input);
        for (int bar = 0; bar < 5; bar++)
        {
            double decibels = 20 * Math.Log10(Rms(live.Skip(bar * Bar).Take(Bar)) / Rms(built.Skip(bar * Bar).Take(Bar)));
            Assert.InRange(decibels, -3, 3);
        }

        // and the curve is really heard: a thin cloud of short grains is much softer than a dense one of long grains
        Assert.True(Rms(live.Skip(4 * Bar).Take(Bar)) > 1.3 * Rms(live.Take(Bar)));
    }

    [Fact]
    public async Task An_autotune_with_a_moving_amount_lands_on_the_pitch_of_the_build()
    {
        string[] moving = ["key=A minor", "speed=0", "amount=auto(1:0, 2:0, 3:100)", "humanize=0"];
        double sharp = 440 * Math.Pow(2, 0.4 / 12);
        int[] input = Sine(sharp, Bar * 4);
        short[] built = await BuildAsync("autotune", input, 4, moving);
        int[] live = Play(Twin("autotune", false, moving), input);
        foreach (int half in (int[])[0, 1, 2, 3, 4, 5, 6])
        {
            int from = (half * Bar / 2) + (Bar / 8);
            double a = Hz(live.Skip(from).Take(Bar / 4).ToList()), b = Hz(built.Skip(from).Take(Bar / 4).ToList());
            Assert.InRange(1200 * Math.Log2(a / b), -25, 25);
        }

        Assert.InRange(1200 * Math.Log2(Hz(live.Take(Bar / 2).ToList()) / sharp), -5, 5);     // bar 1: untouched
        Assert.InRange(1200 * Math.Log2(Hz(live.Skip(3 * Bar).ToList()) / 440), -10, 10);      // bar 4: on the note
    }

    // a seek or a loop: the value at the place, not the value since the start of the sound
    [Theory]
    [InlineData("granular", "grain=auto(1:20, 6:200)", "density=auto(1:4, 6:60)")]
    [InlineData("autotune", "amount=auto(1:0, 2:0, 3:100)", "key=A minor")]
    public void After_a_seek_the_value_of_that_place_plays(string type, string first, string second)
    {
        IStreamingEffect jumped = Twin(type, false, first, second), fresh = Twin(type, false, first, second);
        int[] input = type == "granular" ? Noise(Bar) : Sine(450, Bar);
        Play(jumped, input);
        jumped.Reset();
        Assert.Equal(Play(fresh, input, 4L * Bar), Play(jumped, input, 4L * Bar));
        Assert.NotEqual(Play(Twin(type, false, first, second), input), Play(Twin(type, false, first, second), input, 4L * Bar));
    }

    [Theory]
    [InlineData("granular", "grain=60 ms", "density=20", "grain=300 ms", "density=90", "scatter=5")]
    [InlineData("autotune", "amount=0", "key=A minor", "amount=100", "key=C major", "speed=5")]
    public void A_turned_knob_goes_on_with_the_sound_and_takes_no_memory(string type, string a, string b, string c, string d, string e)
    {
        IRetunableEffect twin = Assert.IsAssignableFrom<IRetunableEffect>(Twin(type, false, a, b));
        int[] input = Sine(220, Bar);
        int[] before = Play(twin, input);
        IStreamingEffect other = Twin(type, false, c, d, e);
        int[] chunk = [.. input.Take(480)];

        // the first call of all makes the runtime ready and takes memory once; a second turn of the knob shows what the block itself takes
        IRetunableEffect first = (IRetunableEffect)Twin(type, false, a, b);
        first.TryRetune(other);
        for (int i = 0; i < 40; i++) first.Process(chunk, 480, Bar + (i * 480L));
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        bool taken = twin.TryRetune(other);
        for (int i = 0; i < 40; i++) twin.Process(chunk, 480, Bar + (i * 480L));
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - allocated);
        Assert.True(taken);

        // no click: the step into the new values is no larger than the steps the sound makes by itself
        IRetunableEffect again = (IRetunableEffect)Twin(type, false, a, b);
        Play(again, input);
        again.TryRetune(Twin(type, false, c, d, e));
        int[] after = Play(again, input, Bar);
        int largest = Enumerable.Range(1, Bar - 1).Max(i => Math.Max(Math.Abs(before[i] - before[i - 1]), Math.Abs(after[i] - after[i - 1])));
        Assert.InRange(Math.Abs(after[0] - before[^1]), 0, largest);
        Assert.NotEqual(Play(Twin(type, false, a, b), input), after);
    }

    [Theory]
    [InlineData("granular", "pitch=auto(1:0, 2:12)")]
    [InlineData("autotune", "speed=auto(1:0, 2:100)")]
    public void A_curve_the_build_does_not_read_is_not_played_live(string type, string value) => Assert.Null(Twin(type, false, value));

    [Theory]
    [InlineData("granular", "grain=auto(1:20, 3:200)", "scatter=lfo(2, 0, 40)")]
    [InlineData("autotune", "amount=auto(1:0, 2:100)", "key=A minor")]
    public void The_float_path_follows_the_same_curve(string type, string first, string second)
    {
        int[] input = Sine(450, Bar * 2);
        int[] whole = Play(Twin(type, false, first, second), input);
        float[] x = [.. input.Select(v => v / 32768f)];
        IFloatStreamingEffect twin = (IFloatStreamingEffect)Twin(type, true, first, second);
        for (int at = 0; at < x.Length; at += 480) twin.ProcessFloat(x.AsSpan(at, Math.Min(480, x.Length - at)), Math.Min(480, x.Length - at), at);
        for (int i = 0; i < x.Length; i++) Assert.InRange(x[i] * 32768, Math.Max(-32768, whole[i]) - 0.51, whole[i] + 0.51);
    }
}
