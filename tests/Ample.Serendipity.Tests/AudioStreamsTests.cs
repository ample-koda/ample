using System.IO;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>Protects take ownership and the seek of the playback stream.</summary>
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
    public void The_playback_stream_reads_from_the_requested_position()
    {
        using MemoryStream bytes = new([1, 2, 3, 4]);
        using RawSourceWaveStream wave = new(bytes, new WaveFormat(8000, 8, 1));
        using PlaybackStream locked = new(wave, new object());
        locked.Position = 2;
        byte[] result = new byte[2];
        Assert.Equal(2, locked.Read(result, 0, result.Length));
        Assert.Equal(new byte[] { 3, 4 }, result);
    }
}
