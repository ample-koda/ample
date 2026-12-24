using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Float takes between blocks (ample 2). (1) The noise floor of a quiet block followed by gain: a sine synth 2.0 at -34 dB with +18 dB of volume after it is the
/// same song as the synth at -16 dB, within the dither; under ample 1 the 16-bit step of the quiet take is raised 18 dB (about 2.3 steps RMS of extra noise).
/// (2) Peaks above full scale between blocks: +12 dB after a synth at -6 dB, then -18 dB, keeps the peaks (no flat tops); under ample 1 the take clips.
/// </summary>
public sealed class FloatTakeFloorTests
{
    private static string Song(int version, int synthDb, params int[] volumes)
    {
        string text = $"composition \"floor\" {{ ample {version}{(version >= 2 ? "  takes float" : string.Empty)}  tempo 120  master-seed 7 }}\n" +
            "midi-clip line at 1 for 2 {\n  chords C\n  bars 2\n}\n" +
            $"synth tone {{\n  osc 1 {{ wave sine }}\n  gain {synthDb} dB\n  from line.notes -> notes\n}}\n";
        string last = "tone";
        for (int k = 0; k < volumes.Length; k++)
        {
            text += $"volume v{k} {{\n  gain {volumes[k]} dB\n  from {last}.audio -> audio\n}}\n";
            last = "v" + k;
        }

        return text + $"mixer mix {{\n  from {last}.audio -> audio1\n}}\nmaster out {{\n  limiter -1 dB\n  from mix.audio -> audio\n}}\n";
    }

    /// <summary>Builds both songs; gives the RMS and the largest difference of the two masters in 16-bit steps, and the RMS of the second.</summary>
    internal static async Task<(double Rms, double Max, double Level)> DifferenceAsync(string a, string b)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        StereoBuffer x = Channels(rig.Master(await BuiltAsync(rig, a)));
        StereoBuffer y = Channels(rig.Master(await BuiltAsync(rig, b)));
        Assert.Equal(y.Length, x.Length);
        double sum = 0, max = 0, level = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double dl = x.Left[i] - y.Left[i], dr = x.Right[i] - y.Right[i];
            sum += (dl * dl) + (dr * dr);
            max = Math.Max(max, Math.Max(Math.Abs(dl), Math.Abs(dr)));
            level += ((double)y.Left[i] * y.Left[i]) + ((double)y.Right[i] * y.Right[i]);
        }

        return (Math.Sqrt(sum / (2.0 * x.Length)), max, Math.Sqrt(level / (2.0 * x.Length)));
    }

    // the synth 2.0 (sections) is parsed with the implemented syntax; every block must render (a refused value would leave a silent master)
    private static async Task<BuildReport> BuiltAsync(EngineRig rig, string text)
    {
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = EngineRig.Parse(text);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status is "failed" or "skipped");
        return report;
    }

    private static StereoBuffer Channels(byte[] wav)
    {
        if (wav[22] == 2) return StereoWav.Decode(wav).Buffer;
        short[] mono = Wav.Decode(wav).Samples;
        return new StereoBuffer(mono, mono);
    }

    private static Task<(double Rms, double Max, double Level)> FloorAsync(int version) => DifferenceAsync(Song(version, -34, 18), Song(version, -16));

    private static Task<(double Rms, double Max, double Level)> OverAsync(int version) => DifferenceAsync(Song(version, -6, 12, -18), Song(version, -12));

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Under_ample_2_a_quiet_block_with_gain_after_it_has_the_floor_of_one_block_at_that_level()
    {
        (double rms, _, double level) = await FloorAsync(2);
        Assert.True(level > 1000, $"the one-block master is {level:F1} steps RMS, expected a tone near -16 dB");
        // the same dither at the same frames: what is left is the float rounding of the gain (well under a step), not a raised 16-bit floor
        Assert.True(rms < 0.3, $"difference {rms:F3} steps RMS (ample 1 gives about 2.3)");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Under_ample_1_the_16_bit_step_of_the_quiet_block_is_raised_by_the_gain()
    {
        (double rms, _, _) = await FloorAsync(1);
        Assert.True(rms > 1.5, $"difference {rms:F3} steps RMS, expected the raised 16-bit floor of ample 1");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Under_ample_2_a_take_above_full_scale_keeps_its_peaks_for_the_next_block()
    {
        (double rms, double max, double level) = await OverAsync(2);
        Assert.True(level > 1000, $"the one-block master is {level:F1} steps RMS");
        // +12 dB and -18 dB are two Q15 gains whose product is not exactly the one of -6 dB (about 1e-4 apart, 1 to 2 steps at the peaks of this tone);
        // a cut peak is hundreds of steps (ample 1: more than 100)
        Assert.True(max <= 2 && rms < 1, $"difference {rms:F3} steps RMS, {max} at most: the peaks above full scale were cut between the blocks");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Under_ample_1_a_take_above_full_scale_clips_before_the_next_block()
    {
        (_, double max, _) = await OverAsync(1);
        Assert.True(max > 100, $"largest difference {max} steps, expected the flat tops of the clipped take");
    }
}
