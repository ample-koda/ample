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

    private static byte[] Riff(int chunks)
    {
        byte[] bytes = new byte[chunks];
        System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BitConverter.GetBytes(chunks - 8).CopyTo(bytes, 4);
        System.Text.Encoding.ASCII.GetBytes("WAVE").CopyTo(bytes, 8);
        return bytes;
    }

    [Fact]
    public void A_truncated_extensible_header_gives_null_and_does_not_throw()
    {
        byte[] wav = Riff(44);   // 12 + 8 + 24: the fmt chunk says 40 bytes, the file ends before the sub-format
        System.Text.Encoding.ASCII.GetBytes("fmt ").CopyTo(wav, 12);
        BitConverter.GetBytes(40).CopyTo(wav, 16);
        BitConverter.GetBytes((ushort)0xFFFE).CopyTo(wav, 20);
        BitConverter.GetBytes((short)1).CopyTo(wav, 22);
        BitConverter.GetBytes(44100).CopyTo(wav, 24);
        BitConverter.GetBytes((short)32).CopyTo(wav, 34);
        Assert.Null(FloatWavReader.Read(wav));
    }

    [Fact]
    public void A_chunk_size_of_int_max_does_not_overflow_the_next_offset()
    {
        byte[] wav = Riff(48);
        System.Text.Encoding.ASCII.GetBytes("junk").CopyTo(wav, 12);
        BitConverter.GetBytes(int.MaxValue).CopyTo(wav, 16);
        Assert.Null(FloatWavReader.Read(wav));
    }
}
