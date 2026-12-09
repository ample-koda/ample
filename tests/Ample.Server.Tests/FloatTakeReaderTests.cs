using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Server.Tests;

/// <summary>
/// Readers of the server that get the take of a block (the waveform route, the slices of the assistant) read the float take of an ample 2 block as the
/// 16-bit step the next block reads: the same result as for the 16-bit take of the rounded samples.
/// </summary>
public sealed class FloatTakeReaderTests
{
    private static float[] Tone(int length, double scale, double hz) =>
        [.. Enumerable.Range(0, length).Select(i => (float)(Math.Sin(i * 2 * Math.PI * hz / 44100) * scale))];

    private static (byte[] Float, byte[] Pcm) Takes(bool stereo)
    {
        float[] left = Tone(44100 * 3, 0.37, 441.3), right = Tone(44100 * 3, 1.4, 97.1);   // the right side goes past full scale
        byte[] floats = FloatTake.Encode(left, stereo ? right : null, 44100);
        short[] l = [.. left.Select(FloatTake.Round)], r = [.. right.Select(FloatTake.Round)];
        return (floats, stereo ? StereoWav.Encode(new StereoBuffer(l, r), 44100) : Wav.Encode(l, 44100));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_waveform_of_a_float_take_is_the_waveform_of_its_16_bit_steps(bool stereo)
    {
        (byte[] floats, byte[] pcm) = Takes(stereo);
        string Peaks(byte[] wav)
        {
            using MemoryStream stream = new(wav);
            return JsonSerializer.Serialize(Routes.Peaks(stream, 200));
        }

        Assert.Equal(Peaks(pcm), Peaks(floats));
        Assert.Contains("\"seconds\":3", Peaks(floats), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_slice_of_a_float_take_is_the_slice_of_its_16_bit_steps(bool stereo)
    {
        (byte[] floats, byte[] pcm) = Takes(stereo);
        (byte[] Wav, double From, double To, double Seconds)? a = AiService.Slice(floats, 0.5, 2, bars: false, barSeconds: 2);
        (byte[] Wav, double From, double To, double Seconds)? b = AiService.Slice(pcm, 0.5, 2, bars: false, barSeconds: 2);
        Assert.NotNull(a);
        Assert.Equal(b!.Value.Wav, a!.Value.Wav);
        Assert.Equal(1.5, a.Value.Seconds, 3);
    }
}
