using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>
/// A running count that is read at a place which is not worked out yet (a jump late in a long song), for each choice of the project
/// (<see cref="LiveNotReady"/>): it waits and walks there, or it goes on from the last place that is there, says so, and is right again as soon as
/// its place is. The count is its own sample, so a count that is not the build's shows as a wrong number.
/// </summary>
public sealed class RunningNotReadyTests
{
    private const int Rate = 44100;
    private const long Far = (45L * 60 * Rate) + 12345;   // past what is worked out without being asked
    private static readonly StreamTiming Timing = new(1, 2 * Rate, Rate, Rate, 4, 4, false, false);

    [Fact]
    public void A_count_that_waits_walks_to_its_sample_and_is_right()
    {
        (StreamingEffects.Running<long> reader, _) = Count(LiveNotReady.Wait);
        PlacesAhead.NotReadySeen = false;
        Assert.Equal(Far, reader.At(Far));
        Assert.False(PlacesAhead.NotReadySeen);
    }

    [Theory]
    [InlineData(LiveNotReady.Inexact)]
    [InlineData(LiveNotReady.Dry)]
    public void A_count_that_does_not_wait_goes_on_from_a_place_that_is_there_says_so_and_is_right_when_its_place_is(string choice)
    {
        (StreamingEffects.Running<long> reader, StreamingEffects.Places<long> places) = Count(choice);
        Assert.False(places.Reaches(Far));
        PlacesAhead.NotReadySeen = false;
        long first = reader.At(Far);
        Assert.True(PlacesAhead.NotReadySeen, "a count that was not the build's was not said");
        Assert.NotEqual(Far, first);
        Assert.InRange(first, 0, Far - PlaceLanes.Every);   // the count of a place that was there: nothing was walked on this thread
        // the jump wished for the place without a lock (this can be the playing thread); a timer hands the wish to the workers, whoever plays
        Assert.True(SpinWait.SpinUntil(() => places.Reaches(Far + 100), TimeSpan.FromSeconds(60)), $"{places.Done} places");   // test-pattern-ok: a hang limit
        PlacesAhead.NotReadySeen = false;
        Assert.Equal(Far + 100, reader.At(Far + 100));
        Assert.False(PlacesAhead.NotReadySeen);
        Assert.Equal(Far + 101, reader.At(Far + 101));
    }

    /// <summary>
    /// The sound goes on while the places are worked out, and can be past the last one that was asked for when that one is there: more are wished
    /// for then, or the count would never be the build's again.
    /// </summary>
    /// <param name="choice">The choice of the project.</param>
    [Theory]
    [InlineData(LiveNotReady.Inexact)]
    [InlineData(LiveNotReady.Dry)]
    public void A_count_that_is_read_past_the_places_that_were_asked_for_asks_for_more(string choice)
    {
        (StreamingEffects.Running<long> reader, StreamingEffects.Places<long> places) = Count(choice);
        // the workers are done with what they do without being asked, so nothing is worked out until it is handed over: no race with them
        Assert.True(SpinWait.SpinUntil(() => places.Done >= StreamingEffects.Places<long>.Eager, TimeSpan.FromSeconds(60)));   // test-pattern-ok: a hang limit
        long at = Far + ((StreamingEffects.Places<long>.WishAhead + 3L) * PlaceLanes.Every);
        for (long s = Far; s < at; s += 480) reader.At(s);
        reader.At(at);
        bool exact = SpinWait.SpinUntil(   // test-pattern-ok: a hang limit
            () =>
            {
                PlacesAhead.NotReadySeen = false;
                return reader.At(at) == at && !PlacesAhead.NotReadySeen;
            },
            TimeSpan.FromSeconds(20));
        Assert.True(exact, $"the count never became the build's: {places.Done} places");
    }

    [Fact]
    public void A_jump_that_is_set_asks_every_count_that_is_read_for_its_places()
    {
        (_, StreamingEffects.Places<long> places) = Count(LiveNotReady.Dry);
        long sample = Timing.SongSample(Far);
        Assert.False(places.Reaches(sample));
        PlacesAhead.AskAll(Far);
        Assert.True(SpinWait.SpinUntil(() => places.Reaches(sample), TimeSpan.FromSeconds(60)), $"{places.Done} places");   // test-pattern-ok: a hang limit
    }

    /// <summary>
    /// An effect that is made without the choice of a project (a build in segments, a phone) waits, whatever else its values say: the build is
    /// exact. (That a block of a song cannot say live-not-ready itself is the parser's rule, tested with the option.)
    /// </summary>
    [Fact]
    public void An_effect_that_is_made_without_the_choice_of_a_project_waits_and_is_the_build()
    {
        static string Values(string name) => name switch { "wobble_rate" => "auto(1:6, 200:12)", "wobble_depth" => "40", _ => string.Empty };
        IStreamingEffect plain = StreamingEffects.Create("ringmod", Values, Rate, 2, timing: Timing)!;
        IStreamingEffect waits = StreamingEffects.Create("ringmod", LiveNotReady.With(Values, () => LiveNotReady.Wait), Rate, 2, timing: Timing)!;
        int[] got = [.. Enumerable.Repeat(9000, 2 * 512)], want = [.. got];
        PlacesAhead.NotReadySeen = false;
        plain.Process(got, 512, Far);
        Assert.False(PlacesAhead.NotReadySeen, "a count of an effect without a choice did not wait");
        waits.Process(want, 512, Far);
        Assert.Equal(want, got);
    }

    /// <summary>A jump asks the newest counts only: a process that still holds the counts of many older trees does not work all of them out.</summary>
    [Fact]
    public void A_jump_asks_no_more_than_the_newest_counts()
    {
        (_, StreamingEffects.Places<long> old) = Count(LiveNotReady.Dry);
        List<StreamingEffects.Running<long>> kept = [];
        for (int i = 0; i < PlacesAhead.AskMost; i++) kept.Add(Count(LiveNotReady.Dry).Reader);
        (StreamingEffects.Running<long> last, StreamingEffects.Places<long> newest) = Count(LiveNotReady.Dry);
        long sample = Timing.SongSample(Far);
        PlacesAhead.AskAll(Far);
        Assert.True(SpinWait.SpinUntil(() => newest.Reaches(sample), TimeSpan.FromSeconds(120)), $"{newest.Done} places");   // test-pattern-ok: a hang limit
        Assert.False(old.Reaches(sample));
        GC.KeepAlive(kept);
        GC.KeepAlive(last);
    }

    private static (StreamingEffects.Running<long> Reader, StreamingEffects.Places<long> Places) Count(string choice)
    {
        StreamingEffects.Places<long> places = new(() => (state, _) => state + 1, 0, (state, samples) => state + samples);
        StreamingEffects.Running<long>? reader = null;
        StreamingEffects.MadeAs(choice, () =>
        {
            reader = new StreamingEffects.Running<long>(places, Timing);
            return null;
        });
        return (reader!, places);
    }
}
