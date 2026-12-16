using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>Full-depth WAV reading for the float path of import-audio (plan/float-ample4 step 8).</summary>
public sealed class FloatWavReaderTests
{
    private static byte[] Pcm24(int[] samples, int rate)
    {
        byte[] bytes = new byte[44 + (samples.Length * 3)];
        System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BitConverter.GetBytes(36 + (samples.Length * 3)).CopyTo(bytes, 4);
        System.Text.Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
        BitConverter.GetBytes(16).CopyTo(bytes, 16);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 20);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 22);
        BitConverter.GetBytes(rate).CopyTo(bytes, 24);
        BitConverter.GetBytes(rate * 3).CopyTo(bytes, 28);
        BitConverter.GetBytes((short)3).CopyTo(bytes, 32);
        BitConverter.GetBytes((short)24).CopyTo(bytes, 34);
        System.Text.Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BitConverter.GetBytes(samples.Length * 3).CopyTo(bytes, 40);
        for (int i = 0; i < samples.Length; i++)
        {
            bytes[44 + (i * 3)] = (byte)samples[i];
            bytes[45 + (i * 3)] = (byte)(samples[i] >> 8);
            bytes[46 + (i * 3)] = (byte)(samples[i] >> 16);
        }

        return bytes;
    }

    [Fact]
    public void A_24_bit_file_keeps_its_steps_and_signs()
    {
        (float[] left, float[]? right, int rate, int bits) = FloatWavReader.Read(Pcm24([0, 1, -1, 4194304, -8388608], 44100))!.Value;
        Assert.Equal(44100, rate);
        Assert.Equal(24, bits);
        Assert.Null(right);
        Assert.Equal([0f, 1f / 8388608f, -1f / 8388608f, 0.5f, -1f], left);
    }

    [Fact]
    public void A_float_file_is_read_as_it_was_written_and_a_16_bit_file_by_its_own_scale()
    {
        byte[] floats = FloatTake.Encode([0.25f, 1.5f], [-0.25f, -1.5f], 48000);
        (float[] left, float[]? right, int _, int bits) = FloatWavReader.Read(floats)!.Value;
        Assert.Equal(33, bits);
        Assert.Equal([0.25f, 1.5f], left);
        Assert.NotNull(right);
        Assert.Equal([-0.25f, -1.5f], right);
        (float[] sixteen, _, _, int sixteenBits) = FloatWavReader.Read(Wav.Encode([16384, -32768], 8000))!.Value;
        Assert.Equal(16, sixteenBits);
        Assert.Equal([0.5f, -1f], sixteen);
    }

    [Fact]
    public void Something_that_is_not_a_wav_gives_null() => Assert.Null(FloatWavReader.Read(new byte[100]));
}
