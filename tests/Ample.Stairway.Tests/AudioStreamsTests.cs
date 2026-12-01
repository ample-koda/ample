using System.IO;
using NAudio.Wave;

namespace Ample.Stairway.Tests;

/// <summary>Protects take ownership and the WAV stream's synchronized position.</summary>
public sealed class AudioStreamsTests
{
    [Fact]
    public void Closing_a_wav_view_does_not_close_its_take()
    {
        using MemoryStream take = new([1, 2, 3]);
        using (LeaveOpenStream view = new(take)) Assert.Equal(1, view.ReadByte());
        Assert.True(take.CanRead);
        Assert.Equal(2, take.ReadByte());
    }

    [Fact]
    public void The_locked_wave_stream_reads_from_the_requested_position()
    {
        using MemoryStream bytes = new([1, 2, 3, 4]);
        using RawSourceWaveStream wave = new(bytes, new WaveFormat(8000, 8, 1));
        using SynchronizedWaveStream locked = new(wave, new object());
        locked.Position = 2;
        byte[] result = new byte[2];
        Assert.Equal(2, locked.Read(result, 0, result.Length));
        Assert.Equal(new byte[] { 3, 4 }, result);
    }
}