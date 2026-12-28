using System.IO;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>The lane names of a mixer and the peak envelope that drives the strip meters.</summary>
public sealed class LaneLevelsTests
{
    [Theory]
    [InlineData("audio1", 0)]
    [InlineData("in1", 0)]
    [InlineData("audio64", 63)]
    [InlineData("audio512", 511)]
    [InlineData("in12", 11)]
    [InlineData("audio0", -1)]
    [InlineData("audio513", -1)]
    [InlineData("audio", -1)]
    [InlineData("input1", -1)]
    [InlineData("in-1", -1)]
    public void A_lane_is_read_from_audioN_or_inN(string input, int lane) => Assert.Equal(lane, LaneLevels.LaneOf(input));

    private static MemoryStream Wav(int sampleRate, params (double Seconds, float Level)[] parts)
    {
        MemoryStream stream = new();
        using (WaveFileWriter writer = new(stream, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2)))
        {
            foreach ((double seconds, float level) in parts)
            {
                int frames = (int)(seconds * sampleRate);
                for (int i = 0; i < frames; i++) writer.WriteSamples([level, -level / 2], 0, 2);
            }
        }

        return new MemoryStream(stream.ToArray());   // the writer closed its stream: the bytes are still there
    }

    [Fact]
    public void The_envelope_follows_the_loudest_channel_per_step()
    {
        using MemoryStream wav = Wav(48000, (0.5, 0.25f), (0.5, 0.75f));
        float[] envelope = LaneLevels.Envelope(wav, CancellationToken.None);
        Assert.Equal(20, envelope.Length);   // one second in steps of 50 ms
        Assert.Equal(0.25f, envelope[0], 3);
        Assert.Equal(0.75f, envelope[19], 3);
        Assert.Equal(0.25f, LaneLevels.PeakAt(envelope, TimeSpan.FromMilliseconds(120)), 3);
        Assert.Equal(0.75f, LaneLevels.PeakAt(envelope, TimeSpan.FromMilliseconds(900)), 3);
    }

    [Fact]
    public void A_position_outside_the_envelope_has_no_level()
    {
        float[] envelope = [0.5f, 0.5f];
        Assert.Equal(0f, LaneLevels.PeakAt(envelope, TimeSpan.FromSeconds(5)));
        Assert.Equal(0f, LaneLevels.PeakAt(envelope, TimeSpan.FromMilliseconds(-10)));
    }

    // a synth at bar 9 has a take from bar 9 on, and the meters ask by the time of the song
    [Fact]
    public void A_take_that_begins_later_is_silent_until_its_start()
    {
        float[] take = [0.5f, 0.25f];
        float[] song = LaneLevels.InSong(take, 16);
        Assert.Equal(0f, LaneLevels.PeakAt(song, TimeSpan.Zero));
        Assert.Equal(0f, LaneLevels.PeakAt(song, TimeSpan.FromSeconds(15.9)));
        Assert.Equal(0.5f, LaneLevels.PeakAt(song, TimeSpan.FromSeconds(16.01)));
        Assert.Equal(0.25f, LaneLevels.PeakAt(song, TimeSpan.FromSeconds(16.06)));
        Assert.Same(take, LaneLevels.InSong(take, 0));
        Assert.Same(take, LaneLevels.InSong(take, double.NaN));
        Assert.Empty(LaneLevels.InSong([], 16));
    }

    [Fact]
    public void Something_that_is_not_a_wav_gives_an_empty_envelope()
    {
        using MemoryStream junk = new([1, 2, 3, 4, 5]);
        Assert.Empty(LaneLevels.Envelope(junk, CancellationToken.None));
    }

    [Fact]
    public void A_cancelled_read_stops()
    {
        using MemoryStream wav = Wav(48000, (1.0, 0.5f));
        using CancellationTokenSource cancel = new();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => LaneLevels.Envelope(wav, cancel.Token));
    }
}
