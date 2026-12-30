using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The autopan of the tremolo block (mode autopan): the saw shapes, dotted and triplet sync, the equal-power law and the width of a stereo input. The build of a
/// range has the phase of the whole song at its first bar, and the live twin (StreamingEffects) makes the samples of the build.
/// </summary>
[Trait("Category", "Effects")]
public sealed class AutopanTests : IDisposable
{
    private const int Rate = 16000;   // a bar is one second here (SamplesPerBar = Rate, four beats): a whole note is 16000 samples
    private const int Odd = 15997;   // a bar for the range and twin tests: no cycle of a synced wave lines up with a bar line
    private readonly string folder = Directory.CreateTempSubdirectory("ample-autopan-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private async Task<StereoBuffer> RenderAsync(Dictionary<string, string> parameters, byte[] input, int firstBar = 1, int bars = 1, int perBar = Rate)
    {
        BlockNode block = new() { Type = "tremolo", Name = "fx" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["tremolo"], Rate, perBar, firstBar, bars, Enumerable.Range(firstBar, bars).ToHashSet(),
            new Dictionary<string, byte[]> { ["in"] = input }, 1, folder);
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "tremolo").RenderAsync(request, CancellationToken.None);
        return StereoWav.Decode(outputs.Single(o => o.Role == "out").Data).Buffer;
    }

    private static byte[] Flat(int length, short value = 10000) => Wav.Encode(Enumerable.Repeat(value, length).ToArray(), Rate);

    private static (short[] L, short[] R) Noise(int length)
    {
        short[] l = new short[length], r = new short[length];
        uint state = 12345;
        for (int i = 0; i < length; i++)
        {
            state = (state * 1664525) + 1013904223;
            l[i] = (short)((int)(state >> 16) % 20001 - 10000);
            state = (state * 1664525) + 1013904223;
            r[i] = (short)((int)(state >> 16) % 20001 - 10000);
        }

        return (l, r);
    }

    private static Dictionary<string, string> Values(string text) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

    [Theory]
    [InlineData("saw-up", 4000, 2500, 7500)]     // a quarter of the cycle: the wave is -0.5, so left 1 - 1.5/2, right 1 - 0.5/2
    [InlineData("saw-down", 4000, 7500, 2500)]   // the wave is 0.5
    [InlineData("saw-up", 12000, 7500, 2500)]
    [InlineData("sine", 4000, 10000, 0)]         // the top of the sine is the left side
    public async Task The_saw_shapes_move_the_sound_along_a_ramp(string shape, int at, int left, int right)
    {
        StereoBuffer out1 = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "100", ["rate"] = "1", ["shape"] = shape }, Flat(Rate));
        Assert.Equal(left, out1.Left[at]);
        Assert.Equal(right, out1.Right[at]);
    }

    [Theory]
    [InlineData("1/4", 4000.0)]
    [InlineData("1/4d", 6000.0)]
    [InlineData("1/8t", 2000.0 * 2 / 3)]
    [InlineData("1/16d", 1500.0)]
    [InlineData("1/32", 500.0)]
    public void A_dotted_value_is_one_and_a_half_and_a_triplet_two_thirds_of_the_note(string sync, double samples)
    {
        Assert.Equal(samples, TremoloMath.SyncedPeriod(sync, Rate)!.Value, 9);
        Assert.Null(TremoloMath.SyncedPeriod("off", Rate));
        Assert.Null(TremoloMath.SyncedPeriod("1/x", Rate));
        Assert.Equal(2000.0, TremoloMath.SyncedPeriod("3/8", Rate));   // only the number after the slash counts, as before
    }

    [Fact]
    public async Task A_dotted_sync_gives_the_render_a_cycle_of_a_dotted_quarter()
    {
        // saw-up at 1/4d: one cycle is 6000 samples; at 1500 (a quarter of it) the wave is -0.5, at 7500 the same again
        StereoBuffer o = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "100", ["sync"] = "1/4d", ["shape"] = "saw-up" }, Flat(Rate));
        Assert.Equal(2500, o.Left[1500]);
        Assert.Equal(2500, o.Left[7500]);
        Assert.Equal(7500, o.Left[4500]);
    }

    [Fact]
    public async Task Equal_power_keeps_the_power_and_linear_keeps_the_sum_over_the_cycle()
    {
        StereoBuffer lin = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "100", ["rate"] = "3.3" }, Flat(Rate));
        StereoBuffer pow = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "100", ["rate"] = "3.3", ["law"] = "equal-power" }, Flat(Rate));
        Assert.Equal(7071, pow.Left[0]);   // the middle: -3 dB on each side
        Assert.Equal(5000, lin.Left[0]);   // the middle: -6 dB on each side
        for (int i = 0; i < Rate; i += 97)
        {
            Assert.InRange(lin.Left[i] + lin.Right[i], 9999, 10001);
            double power = ((double)pow.Left[i] * pow.Left[i]) + ((double)pow.Right[i] * pow.Right[i]);
            Assert.InRange(Math.Sqrt(power), 9998, 10002);
        }

        // depth 0 leaves the sound alone in both laws
        StereoBuffer none = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "0", ["law"] = "equal-power" }, Flat(Rate));
        Assert.All(none.Left, s => Assert.Equal(10000, s));
    }

    [Fact]
    public async Task Width_narrows_a_stereo_input_before_it_moves()
    {
        byte[] hardLeft = StereoWav.Encode(new StereoBuffer(Enumerable.Repeat((short)10000, Rate).ToArray(), new short[Rate]), Rate);
        StereoBuffer kept = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "0" }, hardLeft);
        StereoBuffer mono = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "0", ["width"] = "0" }, hardLeft);
        StereoBuffer half = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "0", ["width"] = "50" }, hardLeft);
        Assert.Equal((10000, 0), (kept.Left[100], kept.Right[100]));
        Assert.Equal((5000, 5000), (mono.Left[100], mono.Right[100]));
        Assert.Equal((7500, 2500), (half.Left[100], half.Right[100]));

        // a curve: from 100 at bar 1 to 0 at bar 2
        StereoBuffer curve = await RenderAsync(new() { ["mode"] = "autopan", ["depth"] = "0", ["width"] = "auto(1:100, 2:0)" }, hardLeft);
        Assert.Equal((10000, 0), (curve.Left[0], curve.Right[0]));
        Assert.InRange(curve.Left[Rate / 2], 7400, 7600);
    }

    [Fact]
    public async Task Without_the_new_settings_an_autopan_plays_as_before()
    {
        // the linear law and width 100 are the reading of every autopan written before: the old formula, sample for sample
        (short[] l, short[] r) = Noise(Rate);
        StereoBuffer got = await RenderAsync(Values("mode=autopan;depth=61;rate=5.3;shape=triangle"), StereoWav.Encode(new StereoBuffer(l, r), Rate));
        StereoBuffer same = await RenderAsync(Values("mode=autopan;depth=61;rate=5.3;shape=triangle;law=linear;width=100"), StereoWav.Encode(new StereoBuffer(l, r), Rate));
        for (int i = 0; i < Rate; i++)
        {
            double frac = (i * 5.3 / Rate) - Math.Floor(i * 5.3 / Rate), lfo = (4 * Math.Abs(frac - 0.5)) - 1;
            Assert.Equal(FixedAudio.Clip((long)Math.Round(l[i] * (1 - (0.61 * (1 - lfo) / 2)))), got.Left[i]);
            Assert.Equal(FixedAudio.Clip((long)Math.Round(r[i] * (1 - (0.61 * (1 + lfo) / 2)))), got.Right[i]);
        }

        Assert.Equal(got.Left, same.Left);
        Assert.Equal(got.Right, same.Right);
    }

    public static TheoryData<string> Settings => new()
    {
        "mode=autopan;depth=83;sync=1/4;shape=sine;law=equal-power",
        "mode=autopan;depth=100;sync=1/8d;shape=saw-down;law=equal-power;width=37;phase=33.3",
        "mode=autopan;depth=71;sync=1/8t;shape=saw-up;width=0",
        "mode=autopan;depth=55;rate=0.7;shape=square;phase=71",
        "mode=tremolo;depth=90;sync=1/16d;shape=saw-up",
        "shape=gate;pattern=x.xd;sync=1/8t;depth=77",
    };

    [Theory]
    [MemberData(nameof(Settings))]
    public async Task A_range_has_the_phase_of_the_whole_song_at_its_first_bar(string settings)
    {
        // bars 1 to 4 built as a whole, against bars 2 to 4 built as a range: the wave follows the song, not the start of the range
        (short[] l, short[] r) = Noise(4 * Odd);
        StereoBuffer whole = await RenderAsync(Values(settings), StereoWav.Encode(new StereoBuffer(l, r), Rate), 1, 4, Odd);
        byte[] tail = StereoWav.Encode(new StereoBuffer(l[Odd..], r[Odd..]), Rate);
        StereoBuffer range = await RenderAsync(Values(settings), tail, 2, 3, Odd);
        Assert.Equal(whole.Left[Odd..], range.Left);
        Assert.Equal(whole.Right[Odd..], range.Right);

        // the test can tell where a cycle does not line up with the bar line (a free rate, a dotted eighth: 5 1/3 cycles a bar): the same tail built as
        // if it were the start of the song differs; a synced cycle of a plain or triplet note value starts again at every bar line, so there both agree
        if (!settings.Contains("rate=", StringComparison.Ordinal) && !settings.Contains("1/8d", StringComparison.Ordinal)) return;
        StereoBuffer restarted = await RenderAsync(Values(settings), tail, 1, 3, Odd);
        Assert.NotEqual(range.Left, restarted.Left);
    }

    [Theory]
    [MemberData(nameof(Settings))]
    public async Task The_live_twin_makes_the_samples_of_the_build(string settings)
    {
        // the twin plays the take of a range that starts at bar 4, in buffers of an odd size, from the take frame
        (short[] l, short[] r) = Noise(3 * Odd);
        StereoBuffer build = await RenderAsync(Values(settings), StereoWav.Encode(new StereoBuffer(l, r), Rate), 4, 3, Odd);
        Dictionary<string, string> map = Values(settings);
        IStreamingEffect twin = StreamingEffects.Create("tremolo", n => map.GetValueOrDefault(n) ?? string.Empty, Rate, 2, timing: Ample.Testing.TwinTimings.Sixteen(4, Odd, Rate, Rate))
            ?? throw new InvalidOperationException("no twin");
        int[] frames = new int[l.Length * 2];
        for (int i = 0; i < l.Length; i++) (frames[2 * i], frames[(2 * i) + 1]) = (l[i], r[i]);
        for (int at = 0; at < l.Length; at += 377)
        {
            int n = Math.Min(377, l.Length - at);
            ((IStatefulEffect)twin).Process(frames.AsSpan(at * 2, n * 2), n, at);
        }

        Assert.Equal(build.Left.Select(s => (int)s), Enumerable.Range(0, l.Length).Select(i => frames[2 * i]));
        Assert.Equal(build.Right.Select(s => (int)s), Enumerable.Range(0, l.Length).Select(i => frames[(2 * i) + 1]));
    }

    [Theory]
    [InlineData("rate")]
    [InlineData("depth")]
    [InlineData("phase")]
    [InlineData("width")]
    public void A_curve_and_a_fade_have_a_live_twin(string name)
    {
        // the samples of the curves: LiveMovingEffectsTests; of the fades: LiveFadesAndControlsTests
        Dictionary<string, string> map = Values("mode=autopan;depth=50;rate=2");
        IStreamingEffect? Twin(string value)
        {
            map[name] = value;
            return StreamingEffects.Create("tremolo", n => map.GetValueOrDefault(n) ?? string.Empty, Rate, 2, timing: Ample.Testing.TwinTimings.Sixteen(1, Rate, Rate, Rate));
        }

        Assert.NotNull(Twin("auto(1:10, 2:30)"));
        Assert.NotNull(Twin("fadein(2)"));
    }
}
