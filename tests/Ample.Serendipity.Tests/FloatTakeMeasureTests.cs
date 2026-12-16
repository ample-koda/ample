using System.IO;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The Studio's measure of a take (the assistant, the master readout) reads a float take as it is (plan/float-ample4): within a hair of its 16-bit steps for a
/// loud sound, and a level below one 16-bit step is measured instead of read as silence.
/// </summary>
public sealed class FloatTakeMeasureTests
{
    private static float[] Tone(int length, double scale, double hz) =>
        [.. Enumerable.Range(0, length).Select(i => (float)(Math.Sin(i * 2 * Math.PI * hz / 44100) * scale))];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_float_take_measures_as_it_is_within_a_hair_of_its_16_bit_steps(bool stereo)
    {
        float[] left = Tone(44100 * 2, 0.3, 440), right = Tone(44100 * 2, 0.9, 211);
        short[] l = [.. left.Select(FloatTake.Round)], r = [.. right.Select(FloatTake.Round)];
        byte[] pcm = stereo ? StereoWav.Encode(new StereoBuffer(l, r), 44100) : Wav.Encode(l, 44100);
        using MemoryStream floats = new(FloatTake.Encode(left, stereo ? right : null, 44100)), steps = new(pcm);
        MasterMeasure a = MasterMeasure.Measure(floats, CancellationToken.None), b = MasterMeasure.Measure(steps, CancellationToken.None);
        Assert.InRange(a.Lufs!.Value - b.Lufs!.Value, -0.001, 0.001);   // rounding to 16 bits moves a -4 dB sine by about 2e-6 dB
        Assert.InRange(a.PeakDb - b.PeakDb, -0.001, 0.001);
        Assert.InRange(a.TruePeakDb - b.TruePeakDb, -0.01, 0.01);
        // the louder side (0.9 is -0.9 dB; mono 0.3 is -10.5 dB), not noise from reading float bytes as 16-bit
        double expected = 20 * Math.Log10(stereo ? 0.9 : 0.3);
        Assert.InRange(a.PeakDb, expected - 0.1, expected + 0.1);
    }

    [Fact]
    public void A_level_below_one_16_bit_step_is_measured()
    {
        float[] quiet = Tone(44100, 1e-5, 440);   // -100 dBFS: a third of a 16-bit step, every sample rounds to 0
        using MemoryStream floats = new(FloatTake.Encode(quiet, null, 44100));
        MasterMeasure m = MasterMeasure.Measure(floats, CancellationToken.None);
        Assert.InRange(m.PeakDb, -100.1, -99.9);
    }

    [Fact]
    public void The_channels_of_float_sample_bytes_are_the_16_bit_steps()
    {
        float[] left = Tone(1000, 0.5, 440), right = Tone(1000, 1.3, 100);
        byte[] wav = FloatTake.Encode(left, right, 44100);
        short[][] channels = FloatTake.Channels16(wav.AsSpan(44), 2, isFloat: true);
        Assert.Equal(left.Select(FloatTake.Round), channels[0]);
        Assert.Equal(right.Select(FloatTake.Round), channels[1]);
        short[] pcm = Wav.Decode(Wav.Encode(channels[0], 44100)).Samples;
        Assert.Equal(pcm, FloatTake.Channels16(Wav.Encode(channels[0], 44100).AsSpan(44), 1, isFloat: false)[0]);
    }
}
