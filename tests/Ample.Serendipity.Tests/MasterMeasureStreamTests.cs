using System.IO;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The measure reads the master piece by piece and gives the same bits as the functions that hold the whole song.</summary>
public sealed class MasterMeasureStreamTests
{
    [Theory]
    [InlineData(2, 44100, 44100 * 5 + 1234)]
    [InlineData(1, 44100, 44100 * 4)]
    [InlineData(2, 48000, 48000 * 3)]
    [InlineData(2, 22050, 22050 / 3)]     // shorter than one block
    [InlineData(1, 44100, 5)]             // shorter than the true peak filter
    public void The_same_numbers_as_over_the_whole_song(int count, int rate, int length)
    {
        Random random = new(length);
        short[][] channels = new short[count][];
        for (int c = 0; c < count; c++)
        {
            channels[c] = new short[length];
            for (int i = 0; i < length; i++) channels[c][i] = (short)(random.Next(-32768, 32768) * (0.1 + (0.9 * i / length)));
        }

        byte[] wav = count == 2 ? StereoWav.Encode(new StereoBuffer(channels[0], channels[1]), rate) : Wav.Encode(channels[0], rate);
        using MemoryStream stream = new(wav);
        MasterMeasure measured = MasterMeasure.Measure(stream, CancellationToken.None);

        Assert.Equal(Loudness.IntegratedLufs(channels, rate, SampleMath.Legacy), measured.Lufs);
        Assert.Equal(Loudness.ShortTermMaxLufs(channels, rate), measured.ShortTermLufs);
        Assert.Equal(Loudness.TruePeakDb(channels), measured.TruePeakDb);
        int peak = channels.Max(c => c.Max(s => Math.Abs((int)s)));
        Assert.Equal(20 * Math.Log10(peak / 32768.0), measured.PeakDb);
    }

    [Fact]
    public void A_cancelled_measure_stops()
    {
        using MemoryStream stream = new(Wav.Encode(new short[44100], 44100));
        Assert.Throws<OperationCanceledException>(() => MasterMeasure.Measure(stream, new CancellationToken(canceled: true)));
    }
}
