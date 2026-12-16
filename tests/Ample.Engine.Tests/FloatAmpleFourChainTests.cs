using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Float between blocks, as ample 3 reads a song with nothing written about takes (FloatTakes true) against the 16-bit takes of ample 2 (FloatTakes false).
/// Two volume blocks stand for the chain; the other blocks of the plan (eq, compressor, reverb) have no float path yet (plan/float-ample4, step 4).
/// </summary>
public sealed class FloatAmpleFourChainTests
{
    private const int Rate = 44100, Frames = 22050;

    private static async Task<byte[]> VolumeAsync(byte[] input, string gain, bool floatTakes)
    {
        BlockNode block = new() { Type = "volume", Name = "v" };
        block.Parameters.Add(new Parameter("gain", gain, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["volume"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["in"] = input }, 0, Path.GetTempPath())
        { AmpleVersion = floatTakes ? 4 : 3, FloatTakes = floatTakes };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "volume").RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out").Data;
    }

    // a sine whose samples are exact 16-bit steps, so both chains start from the same numbers
    private static short[] Sine(double level) => [.. Enumerable.Range(0, Frames).Select(i => (short)Math.Round(level * 32768 * Math.Sin(2 * Math.PI * 441 * i / Rate)))];

    // the error of a result against the input times the two Q15 gains the blocks apply, in dB below full scale of the expected signal (rms)
    private static double ErrorDb(float[] got, short[] input, int firstCenti, int secondCenti)
    {
        double g = (double)FixedAudio.GainFromCentiDb(firstCenti) / 32768 * FixedAudio.GainFromCentiDb(secondCenti) / 32768;
        double sum = 0;
        for (int i = 0; i < input.Length; i++)
        {
            double want = input[i] / 32768.0 * g, d = got[i] - want;
            sum += d * d;
        }

        return 10 * Math.Log10((sum / input.Length) + 1e-30);
    }

    [Fact]
    public async Task A_quiet_sine_down_40_dB_and_up_40_dB_comes_back_in_float_and_not_in_16_bit()
    {
        short[] input = Sine(0.5);
        byte[] wav = Wav.Encode(input, Rate);
        byte[] viaFloat = await VolumeAsync(await VolumeAsync(wav, "-40 dB", true), "40 dB", true);
        byte[] via16 = await VolumeAsync(await VolumeAsync(wav, "-40 dB", false), "40 dB", false);
        Assert.True(FloatTake.Is(viaFloat));
        Assert.False(FloatTake.Is(via16));
        double floatError = ErrorDb(FloatTake.Decode(viaFloat).Left, input, -4000, 4000), error16 = ErrorDb(FloatTake.Decode(via16).Left, input, -4000, 4000);
        Assert.True(floatError < -130, $"float chain error {floatError:F1} dBFS");
        // the step of 16 bits at 0.5 x 0.01 is about 3e-5 of full scale; the second block lifts it by 100 times
        Assert.True(error16 > -90, $"16-bit chain error {error16:F1} dBFS");
    }

    [Fact]
    public async Task A_value_above_0_dBFS_passes_the_float_chain_and_is_clipped_in_16_bit()
    {
        short[] input = Sine(0.9);
        byte[] wav = Wav.Encode(input, Rate);
        byte[] viaFloat = await VolumeAsync(await VolumeAsync(wav, "12 dB", true), "-12 dB", true);
        byte[] via16 = await VolumeAsync(await VolumeAsync(wav, "12 dB", false), "-12 dB", false);
        Assert.True(ErrorDb(FloatTake.Decode(viaFloat).Left, input, 1200, -1200) < -110);
        // 0.9 x 3.98 is clipped to full scale in 16 bit, then -12 dB leaves 0.25 at most
        Assert.True(FloatTake.Decode(via16).Left.Max(Math.Abs) < 0.3f);
        Assert.True(FloatTake.Decode(viaFloat).Left.Max(Math.Abs) > 0.85f);
    }

    [Fact]
    public async Task The_noise_floor_after_many_neutral_stages_stays_zero_in_float_and_grows_in_16_bit()
    {
        short[] input = Sine(0.0003);   // about 10 steps high: the rounding of each 16-bit stage shows
        byte[] float32 = Wav.Encode(input, Rate), pcm = float32;
        for (int stage = 0; stage < 8; stage++)
        {
            float32 = await VolumeAsync(float32, stage % 2 == 0 ? "-0.5 dB" : "0.5 dB", true);
            pcm = await VolumeAsync(pcm, stage % 2 == 0 ? "-0.5 dB" : "0.5 dB", false);
        }

        double floatError = ErrorDb(FloatTake.Decode(float32).Left, input, 0, 0), error16 = ErrorDb(FloatTake.Decode(pcm).Left, input, 0, 0);
        Assert.True(floatError < -135, $"float {floatError:F1}");
        Assert.True(error16 > floatError + 30, $"16-bit {error16:F1}, float {floatError:F1}");
    }
}
