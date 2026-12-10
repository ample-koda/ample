using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>Z73: the input monitor reads only 32-bit float, also when the device says so through an Extensible format.</summary>
public sealed class InputMonitorFormatTests
{
    [Fact]
    public void Plain_float_at_32_bits_is_read()
    {
        Assert.True(InputMonitor.IsFloat32(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)));
    }

    [Fact]
    public void Pcm_is_refused_plain_and_extensible()
    {
        Assert.False(InputMonitor.IsFloat32(new WaveFormat(48000, 16, 2)));
        Assert.False(InputMonitor.IsFloat32(new WaveFormatExtensible(48000, 16, 2)));
        Assert.False(InputMonitor.IsFloat32(new WaveFormatExtensible(48000, 24, 2)));
    }

    [Fact]
    public void Extensible_float_at_32_bits_is_read()
    {
        Assert.True(InputMonitor.IsFloat32(new WaveFormatExtensible(48000, 32, 2)));   // NAudio gives 32 bits the float subtype
    }
}
