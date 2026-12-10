using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>K4: the capture buffers the recorder reads (written while builds were stopped, not run yet).</summary>
public sealed class AudioRecorderTests
{
    [Fact]
    public void A_float_buffer_is_read_as_its_samples()
    {
        byte[] bytes = new byte[8];
        BitConverter.GetBytes(0.5f).CopyTo(bytes, 0);
        BitConverter.GetBytes(-0.25f).CopyTo(bytes, 4);
        Assert.Equal([0.5f, -0.25f], AudioRecorder.Samples(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2), bytes));
    }

    [Fact]
    public void A_16_bit_buffer_is_scaled_to_minus_1_to_1()
    {
        byte[] bytes = new byte[4];
        BitConverter.GetBytes((short)16384).CopyTo(bytes, 0);
        BitConverter.GetBytes(short.MinValue).CopyTo(bytes, 2);
        Assert.Equal([0.5f, -1f], AudioRecorder.Samples(new WaveFormat(44100, 16, 1), bytes));
    }

    [Fact]
    public void Another_format_gives_no_samples_instead_of_noise()
    {
        Assert.Empty(AudioRecorder.Samples(new WaveFormat(44100, 24, 1), new byte[6]));
    }
}
