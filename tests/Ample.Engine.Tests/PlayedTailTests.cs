using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>Where the tail of a song ends, found in the frames that play (<see cref="PlayedTail"/>): the same place as over the whole take.</summary>
public sealed class PlayedTailTests
{
    private const int Rate = 44100, SongEnd = 100_000;

    // a sound that dies away after the last bar, in units of these sizes that overlap a little, as quick makes them
    [Theory]
    [InlineData(0.9999, 30_000, true)]
    [InlineData(0.9999, 88_200, false)]
    [InlineData(0.99999, 17_001, true)]
    [InlineData(1.0, 88_200, true)]   // it never dies away: cut at the cap
    public void The_end_is_the_one_over_the_whole_take(double falls, int unit, bool wide)
    {
        int length = SongEnd + (32 * Rate);
        float[] sound = new float[length];
        for (int i = 0; i < length; i++) sound[i] = (float)(0.5 * Math.Sin(i * 0.05) * Math.Pow(falls, Math.Max(0, i - SongEnd)));
        short[] steps = [.. sound.Select(v => (short)Math.Round(v * 32768))];
        long want = Math.Min(
            SongEnd + (long)(MasterTail.CapSeconds * Rate), wide ? MasterTail.EndFloat([sound, sound], SongEnd, Rate) : MasterTail.EndFloat([[.. steps.Select(v => v / 32768f)]], SongEnd, Rate));
        PlayedTail tail = new(SongEnd, length, Rate);
        List<long> told = [];
        for (int at = 50_000; at < length; at += unit - 512)
        {
            int end = Math.Min(length, at + unit);
            if (tail.Heard(at, [steps[at..end], steps[at..end]], wide ? [sound[at..end], sound[at..end]] : null) is { } cut) told.Add(cut);
            if (told.Count == 1 && at < want) Assert.True(end >= want);   // known before it plays
        }

        Assert.Equal([want], told);
    }

    [Fact]
    public void Play_that_begins_inside_the_tail_does_not_tell_and_from_before_it_does()
    {
        short[] none = new short[Rate];
        PlayedTail tail = new(SongEnd, SongEnd + (32 * Rate), Rate);
        Assert.Null(tail.Heard(SongEnd + 5000, [none, none], null));
        Assert.Null(tail.Heard(SongEnd - Rate, [none, none], null));
        Assert.Equal(SongEnd, tail.Heard(SongEnd - 10, [none, none], null));
    }
}
