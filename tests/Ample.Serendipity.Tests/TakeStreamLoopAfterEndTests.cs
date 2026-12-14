using System.IO;
using Ample.Audio.Engine;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>#2548: a take shorter than the read-ahead ring that was read to its end before its loop was set still laps.</summary>
public sealed class TakeStreamLoopAfterEndTests
{
    private const int Rate = 44100;
    private const int Length = 4000;

    [Fact]
    public void A_short_take_read_to_its_end_before_its_loop_is_set_plays_its_second_lap()
    {
        short[] samples = new short[Length];
        Array.Fill(samples, (short)8000);
        using TakeStream take = new(new WaveFileReader(new MemoryStream(Wav.Encode(samples, Rate))), Rate, 1, "short");

        // the order the feeder thread can take: the whole sound is read ahead (and ends, no loop yet) before the loop is set
        while (take.Pump())
        {
        }

        Assert.False(take.Pump());
        Assert.Equal((Length + TakeStream.ChunkFrames - 1) / TakeStream.ChunkFrames, take.Available);

        take.SetLoop(0, take.LengthFrames);

        float[] laps = new float[2 * Length];
        int got = 0;
        for (int round = 0; round < 1000 && got < laps.Length; round++)
        {
            take.Pump();
            got += take.ReadAdd(laps.AsSpan(got), Math.Min(441, laps.Length - got));
        }

        Assert.Equal(laps.Length, got);
        Assert.Equal(8000f / 32768f, laps[100], 3);
        Assert.Equal(8000f / 32768f, laps[Length + 100], 3);
        Assert.Equal(8000f / 32768f, laps[^1], 3);
    }
}
