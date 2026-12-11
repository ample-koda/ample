using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The galactic block (Airwindows Galactic port). The numbers are worked out by hand from the plugin: the three blocks of delay lines add up to the
/// first moment the room can answer an impulse, and the options of the plugin map to its 0 to 1 values.
/// </summary>
[Trait("Category", "Effects")]
public sealed class GalacticTests
{
    private const int Rate = 44100;

    // the pre-delay tap of the left channel with the vibrato held still (detune 0): (sin 3 + 1) * 127 = 144.9, so the nearest tap is 255 - 144 = 111 samples
    private const int FirstTapLeft = 111;

    // the right channel reads at (cos 3 + 1) * 127 = 1.27: the nearest tap is 255 - 1 = 254 samples
    private const int FirstTapRight = 254;

    private static (double[] Left, double[] Right) Impulse(GalacticCore core, int frames)
    {
        double[] l = new double[frames], r = new double[frames];
        for (int i = 0; i < frames; i++) (l[i], r[i]) = core.Next(i == 0 ? 1.0 : 0.0, i == 0 ? 1.0 : 0.0);
        return (l, r);
    }

    private static int FirstNonZero(double[] x) => Array.FindIndex(x, v => v != 0);

    [Fact]
    public void The_room_answers_an_impulse_after_the_shortest_line_of_each_block_plus_the_pre_delay()
    {
        // bigness 100 %: size 1.87, the shortest lines are L 331, D 461 and H 1597 samples, cut to 618, 862 and 2986
        GalacticCore core = new(Rate, 1.0, 1.0, 0.0, 1.0, 1.0);
        (double[] l, double[] r) = Impulse(core, 5200);
        Assert.Equal(618 + 862 + 2986 + FirstTapLeft, FirstNonZero(l));
        Assert.Equal(618 + 862 + 2986 + FirstTapRight, FirstNonZero(r));
    }

    [Fact]
    public void Bigness_sets_the_length_of_the_lines()
    {
        // bigness 0 %: size 0.1, the shortest lines are 33, 46 and 159 samples
        GalacticCore core = new(Rate, 1.0, 1.0, 0.0, 0.0, 1.0);
        (double[] l, _) = Impulse(core, 1000);
        Assert.Equal(33 + 46 + 159 + FirstTapLeft, FirstNonZero(l));
    }

    [Fact]
    public void Replace_at_0_sends_nothing_into_the_room_and_at_100_it_does()
    {
        // attenuate = (1 - regen / 0.125) * 1.333 and regen = 0.0625 + (1 - replace) * 0.0625: replace 0 gives 0, replace 1 gives 0.6665
        (double[] silent, _) = Impulse(new GalacticCore(Rate, 0.0, 1.0, 0.0, 0.0, 1.0), 2000);
        Assert.All(silent, v => Assert.Equal(0.0, v));
        (double[] sound, _) = Impulse(new GalacticCore(Rate, 1.0, 1.0, 0.0, 0.0, 1.0), 2000);
        Assert.Contains(sound, v => v != 0);
    }

    [Fact]
    public void Brightness_is_the_squared_low_pass_coefficient()
    {
        // brightness 0 gives a coefficient of 1e-10: the wet sound is below one step of 16 bit
        (double[] dark, _) = Impulse(new GalacticCore(Rate, 1.0, 0.0, 0.0, 0.0, 1.0), 3000);
        Assert.True(dark.Max(Math.Abs) < 1e-9);
        (double[] bright, _) = Impulse(new GalacticCore(Rate, 1.0, 1.0, 0.0, 0.0, 1.0), 3000);
        Assert.True(bright.Max(Math.Abs) > 1e-4);
    }

    [Fact]
    public void Mix_is_one_minus_the_cube_of_the_dry_part()
    {
        // mix 50 %: wet = 1 - 0.5^3 = 0.875, dry = 0.125; at the first frame the room is still silent, so the output is 0.125 of the input
        GalacticCore half = new(Rate, 0.5, 0.5, 0.5, 1.0, 0.5);
        Assert.Equal(0.125 * 0.8, half.Next(0.8, -0.4).Left, 12);
        GalacticCore dry = new(Rate, 0.5, 0.5, 0.5, 1.0, 0.0);
        (double l, double r) = dry.Next(0.8, -0.4);
        Assert.Equal(0.8, l, 12);
        Assert.Equal(-0.4, r, 12);
    }

    [Theory]
    [InlineData(44100, 1)]
    [InlineData(48000, 1)]
    [InlineData(88200, 2)]
    [InlineData(96000, 2)]
    [InlineData(132300, 3)]
    [InlineData(176400, 4)]
    [InlineData(192000, 4)]
    [InlineData(16000, 1)]
    public void The_room_steps_once_per_cycle_of_the_rate(int rate, int expected)
        => Assert.Equal(expected, new GalacticCore(rate, 0.5, 0.5, 0.5, 1.0, 1.0).CycleEnd);

    [Fact]
    public void A_double_rate_room_answers_at_the_same_time_in_seconds()
    {
        // at 88.2 kHz the reverb runs every second sample on the same line lengths, so the first answer comes twice as late in samples
        GalacticCore core = new(88200, 1.0, 1.0, 0.0, 0.0, 1.0);
        (double[] l, _) = Impulse(core, 2000);
        int first = FirstNonZero(l);
        Assert.InRange(first, 2 * (33 + 46 + 159), 2 * (33 + 46 + 159) + 2 * FirstTapLeft + 4);
    }

    [Fact]
    public void Below_44100_the_lines_shrink_with_the_rate()
    {
        // 22050 Hz: lines of half the length, so the same time in seconds
        GalacticCore core = new(22050, 1.0, 1.0, 0.0, 0.0, 1.0);
        (double[] l, _) = Impulse(core, 1000);
        Assert.Equal((int)(331 * 0.1 * 0.5) + (int)(461 * 0.1 * 0.5) + (int)(1597 * 0.1 * 0.5) + FirstTapLeft, FirstNonZero(l));
    }

    [Fact]
    public void The_tail_dies_away_and_the_same_input_gives_the_same_bytes()
    {
        (double[] a, _) = Impulse(new GalacticCore(Rate, 1.0, 0.7, 0.5, 1.0, 1.0), 6 * Rate);
        (double[] b, _) = Impulse(new GalacticCore(Rate, 1.0, 0.7, 0.5, 1.0, 1.0), 6 * Rate);
        Assert.Equal(a, b);
        double early = Energy(a, Rate, 2 * Rate), late = Energy(a, 4 * Rate, 6 * Rate);
        Assert.True(early > 0 && late < early, $"early {early}, late {late}");
    }

    private static double Energy(double[] x, int from, int to)
    {
        double e = 0;
        for (int i = from; i < to; i++) e += x[i] * x[i];
        return e;
    }

    // the renderer, with parameters written as in a song

    private static async Task<(short[] Left, short[] Right)> RenderAsync(Dictionary<string, string> parameters, short[] input)
    {
        BlockNode block = new() { Type = "galactic", Name = "g" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["galactic"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "galactic").RenderAsync(request, CancellationToken.None);
        byte[] data = outputs.Single(o => o.Role == "out").Data;
        (StereoBuffer channels, _) = ChannelAudio.Decode(data);
        return (channels.Left, channels.Right);
    }

    private static short[] Clicks()
    {
        short[] x = new short[2 * Rate];
        x[0] = 20000;
        x[Rate / 2] = -15000;
        return x;
    }

    [Fact]
    public async Task Writing_every_default_equals_leaving_the_options_out()
    {
        (short[] l0, short[] r0) = await RenderAsync(new(), Clicks());
        (short[] l1, short[] r1) = await RenderAsync(
            new()
            {
                ["enabled"] = "on",
                ["replace"] = "50 %",
                ["brightness"] = "50 %",
                ["detune"] = "50 %",
                ["bigness"] = "100 %",
                ["mix"] = "100 %",
            },
            Clicks());
        Assert.Equal(l0, l1);
        Assert.Equal(r0, r1);
        Assert.Contains(l0, v => v != 0);
    }

    [Theory]
    [InlineData("replace", "90 %")]
    [InlineData("brightness", "90 %")]
    [InlineData("detune", "0 %")]
    [InlineData("bigness", "40 %")]
    [InlineData("mix", "40 %")]
    public async Task Every_option_changes_the_output(string name, string value)
    {
        (short[] l0, short[] r0) = await RenderAsync(new(), Clicks());
        (short[] l1, short[] r1) = await RenderAsync(new() { [name] = value }, Clicks());
        Assert.True(!l0.SequenceEqual(l1) || !r0.SequenceEqual(r1), $"{name} {value} left the output as it was");
    }

    [Fact]
    public async Task A_mono_source_gets_a_stereo_room_and_off_passes_the_sound_through()
    {
        (short[] l, short[] r) = await RenderAsync(new(), Clicks());
        Assert.False(l.SequenceEqual(r));
        BlockNode off = new() { Type = "galactic", Name = "g" };
        off.Parameters.Add(new Parameter("enabled", "off", 0));
        byte[] input = Wav.Encode(Clicks(), Rate);
        RenderRequest request = new(
            off, EngineRig.Spec.Templates["galactic"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(x => x.BlockType == "galactic").RenderAsync(request, CancellationToken.None);
        Assert.Equal(input, outputs.Single(o => o.Role == "out").Data);
    }

    [Fact]
    public async Task Mix_0_gives_back_the_dry_sound()
    {
        (short[] l, short[] r) = await RenderAsync(new() { ["mix"] = "0 %" }, Clicks());
        Assert.Equal(Clicks(), l);
        Assert.Equal(Clicks(), r);
    }

    [Fact]
    public void The_core_matches_the_browser_twin_on_a_short_render()
    {
        // the same numbers stand in web/lib/test/galactic-core.test.mjs (printed from the JS twin; both run the same steps, so they agree to the last bit)
        GalacticCore core = new(Rate, 0.5, 0.5, 0.5, 0.1, 1.0);
        double[] l = new double[6000], r = new double[6000];
        double sum = 0;
        for (int i = 0; i < 6000; i++)
        {
            (l[i], r[i]) = core.Next(i == 0 ? 0.5 : 0.0, i == 0 ? -0.25 : 0.0);
            sum += (l[i] * l[i]) + (r[i] * r[i]);
        }

        Assert.Equal(0.000063426823121389447, l[1000], 1e-15);
        Assert.Equal(-0.00015996894300953149, r[1000], 1e-15);
        Assert.Equal(-0.00034143913985557826, l[3000], 1e-15);
        Assert.Equal(-0.000038521307602997293, r[3000], 1e-15);
        Assert.Equal(0.00011002607396317871, l[5999], 1e-15);
        Assert.Equal(-0.00036077365314836043, r[5999], 1e-15);
        Assert.Equal(0.0048022232680573597, sum, 1e-14);
    }
}
