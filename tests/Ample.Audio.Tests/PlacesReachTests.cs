using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>
/// The places of a running count late in a long song: what is said to be reached is worked out, so a reader that jumps there walks less than one
/// place. The count is its own sample (the state after n steps is n), so a wrong place shows as a wrong number, and the steps of the reader are counted.
/// </summary>
public sealed class PlacesReachTests
{
    private const int Eager = 10 * 60 * 44100;   // what is worked out without being asked

    private static StreamTiming Timing(int rate) => new(1, 2 * rate, rate, rate, 4, 4, false, false);

    [Theory]
    [InlineData(20, 44100)]
    [InlineData(45, 44100)]
    [InlineData(20, 48000)]
    [InlineData(45, 48000)]
    [InlineData(20, 96000)]
    [InlineData(45, 96000)]
    public void A_reader_at_a_place_that_is_said_to_be_reached_walks_less_than_one_place(int minutes, int rate)
    {
        Counted count = new(Timing(rate));
        long frame = ((long)minutes * 60 * rate) + 12345;
        Assert.True(SpinWait.SpinUntil(() => count.Ahead.Reach(frame), TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
        Assert.Equal(frame, count.Reader.At(frame));
        Assert.InRange(count.Steps, 0, PlaceLanes.Every);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Places_that_were_not_asked_for_are_not_said_to_be_reached(int rate)
    {
        Counted count = new(Timing(rate));
        StreamingEffects.Places<long> fill = count.Places;
        Assert.True(SpinWait.SpinUntil(() => fill.Reaches(Eager), TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
        Assert.False(fill.Reaches(45L * 60 * rate));
    }

    [Fact]
    public void Seeks_back_and_forth_in_a_long_song_each_walk_less_than_one_place()
    {
        const int Rate = 96000;
        Counted count = new(Timing(Rate));
        long last = 45L * 60 * Rate;
        Assert.True(SpinWait.SpinUntil(() => count.Ahead.Reach(last), TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
        long[] seeks =
        [
            last, 0, last - 1, 7, (30L * 60 * Rate) + 1, (2L * 60 * Rate) + 99, 44L * 60 * Rate, PlaceLanes.Every - 1, PlaceLanes.Every,
            (12L * 60 * Rate) + PlaceLanes.Every + 1, last, (12L * 60 * Rate) + 5,
        ];
        foreach (long seek in seeks)
        {
            long before = count.Steps;
            Assert.Equal(seek, count.Reader.At(seek));
            Assert.InRange(count.Steps - before, 0, PlaceLanes.Every);
        }
    }

    [Fact]
    public void A_reader_reads_right_values_while_the_list_of_places_grows()
    {
        const int Rate = 96000;
        Counted count = new(Timing(Rate));
        long last = 45L * 60 * Rate;
        int reads = 0;
        bool reached = false;
        long limit = Environment.TickCount64 + 60_000;   // a hang limit
        while (!reached && Environment.TickCount64 < limit)
        {
            reached = count.Ahead.Reach(last);
            // places that are there, places that are being made and places past them: the reader walks from the last one it can see
            foreach (long seek in new[] { last / 7 * (reads % 7), PlaceLanes.Every * (long)count.Places.Done, (PlaceLanes.Every * (long)count.Places.Done) - 3, 5 })
            {
                long at = Math.Clamp(seek, 0, last);
                if (!count.Places.Reaches(at)) continue;   // not there yet: it would walk for minutes
                long before = count.Steps;
                Assert.Equal(at, count.Reader.At(at));
                Assert.InRange(count.Steps - before, 0, PlaceLanes.Every);
                reads++;
            }
        }

        Assert.True(reached, "the places never came");
        Assert.True(reads > 4, $"{reads} reads");
    }

    /// <summary>A count that is its own sample, with one reader whose steps are counted. Its places are filled with sums, not with steps.</summary>
    private sealed class Counted
    {
        private long steps;

        public Counted(StreamTiming timing)
        {
            Places = new StreamingEffects.Places<long>(
                () => (state, _) =>
                {
                    steps++;
                    return state + 1;
                },
                0,
                (state, samples) => state + samples);
            StreamingEffects.Running<long>? reader = null;
            StreamingEffects.WithPlaces(
                () =>
                {
                    reader = new StreamingEffects.Running<long>(Places, timing);
                    return null;
                },
                out PlacesAhead ahead);
            (Reader, Ahead) = (reader!, ahead);
        }

        public StreamingEffects.Places<long> Places { get; }

        public StreamingEffects.Running<long> Reader { get; }

        public PlacesAhead Ahead { get; }

        public long Steps => steps;
    }
}
