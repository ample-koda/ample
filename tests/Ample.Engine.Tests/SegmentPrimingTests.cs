namespace Ample.Core.Tests;

// The start rule of SegmentInput (priming): a fake clock and a fake producer, both advanced by the test, so the order is the test's, not the machine's.
// Units: a bar is 100 frames and one second is 1000 frames (real time), so a take of 100 bars is 10 s.
public sealed class SegmentPrimingTests
{
    private const long Bar = 100;
    private const long Total = 100;   // bars of the take
    private const int Step = 10;      // frames per audio callback: 10 ms of real time

    private static short Value(long frame, int channel) => unchecked((short)((frame * 31) + (channel * 7) + 5));

    private static string Key(long start, long end) => $"seg|{start}|{end}";

    private static readonly SegmentPriming Rule = new(SampleRate: 1000, HorizonSeconds: 10, MaxWaitSeconds: 8, Margin: 1.25, MinMeasureSeconds: 0.5);

    private sealed class Clock
    {
        public double Now;
    }

    private static void PublishBar(SegmentStore store, long bar)
    {
        long a = bar * Bar, b = a + Bar;
        short[][] samples = [new short[Bar], new short[Bar]];
        for (long f = a; f < b; f++)
        {
            samples[0][f - a] = Value(f, 0);
            samples[1][f - a] = Value(f, 1);
        }

        Assert.True(store.Publish(Key(a, b), a, b, samples, Bar));
    }

    private static SegmentStore NewStore() => new(1 << 24, Bar, maxSegmentBars: 1);

    private static SegmentInput NewInput(SegmentStore store, Clock clock, SegmentPriming rule) =>
        new(store, Key, Total * Bar, windowBars: 32, priming: rule, clock: () => clock.Now);

    private sealed record Run(double FirstAudio, int Gaps, long Delivered, bool Exact, double HeldSeconds);

    // A producer that first shows a bar at `first` seconds and then makes `framesPerSecond` frames per second, from the bar the place begins at.
    // Plays `seconds` of real time with an audio callback every 10 ms, and counts a gap only after the first audio.
    private static Run Play(SegmentInput input, SegmentStore store, Clock clock, long fromBar, double first, double framesPerSecond, double seconds)
    {
        double t0 = clock.Now, firstAudio = -1;
        int gaps = 0;
        long made = 0, delivered = 0;
        bool exact = true;
        short[] l = new short[Step], r = new short[Step];
        for (int k = 0; k < seconds * 100; k++)
        {
            clock.Now = t0 + (k * 0.01);
            double since = clock.Now - t0;
            long due = since < first ? 0 : 1 + (long)((since - first) * framesPerSecond / Bar);
            while (made < due && fromBar + made < Total) PublishBar(store, fromBar + made++);
            input.Feed();
            int n = input.Pull(l, r);
            for (int i = 0; i < n; i++)
            {
                long f = (fromBar * Bar) + delivered + i;
                exact &= l[i] == Value(f, 0) && r[i] == Value(f, 1);
            }

            if (n > 0 && firstAudio < 0) firstAudio = since;
            if (firstAudio >= 0 && n < Step && !input.Finished && (fromBar * Bar) + delivered + n < Total * Bar) gaps++;
            delivered += n;
        }

        return new Run(firstAudio, gaps, delivered, exact, input.HeldFrames / 1000.0);
    }

    [Fact]
    public void A_producer_a_little_slower_than_real_time_gets_a_lead_and_no_gap_after_the_start()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        Run run = Play(input, store, clock, 0, first: 0.2, framesPerSecond: 900, seconds: 10);
        Assert.Equal(0, run.Gaps);
        Assert.True(run.Exact);
        Assert.True(run.FirstAudio > 1.5, $"it waited for a lead: {run.FirstAudio}");
        Assert.True(run.FirstAudio < 5, $"and not for ever: {run.FirstAudio}");
        Assert.InRange(run.Delivered, ((10 - run.FirstAudio) * 1000) - 20, ((10 - run.FirstAudio) * 1000) + 20);   // all the rest of the time was audio
        Assert.True(input.PrimedRate > 0);
    }

    [Fact]
    public void Without_priming_the_same_producer_gives_gaps()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, SegmentPriming.Off);
        input.Seek(0);
        Run run = Play(input, store, clock, 0, first: 0.2, framesPerSecond: 900, seconds: 10);
        Assert.True(run.Gaps > 0, "the control: the producer falls behind without a lead");
        Assert.True(run.FirstAudio < 0.5);
    }

    [Fact]
    public void A_producer_faster_than_real_time_starts_with_the_second_look_at_its_rate()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        Run run = Play(input, store, clock, 0, first: 3.0, framesPerSecond: 3000, seconds: 8);
        Assert.Equal(0, run.Gaps);
        Assert.InRange(run.FirstAudio, 3.0, 4.0);   // after the state pass (3 s) and the measuring time, not later
    }

    [Fact]
    public void A_warm_seek_with_the_window_in_the_store_starts_at_once()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        for (long b = 0; b < Total; b++) PublishBar(store, b);
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        short[] l = new short[Step], r = new short[Step];
        Assert.Equal(0, input.Pull(l, r));   // nothing is fed yet
        input.Feed();
        Assert.Equal(Step, input.Pull(l, r));   // the same instant on the clock
        Assert.Equal(0, input.PrimedRate);   // not measured: a whole window was there
        Assert.Equal(Value(0, 0), l[0]);
    }

    [Fact]
    public void A_seek_during_priming_starts_the_wait_again_and_plays_the_new_place_only()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        short[] l = new short[Step], r = new short[Step];
        input.Seek(0);
        PublishBar(store, 0);
        input.Feed();
        clock.Now = 0.1;
        Assert.Equal(0, input.Pull(l, r));   // one bar is not a rate yet
        for (long b = 1; b < 33; b++) PublishBar(store, b);
        clock.Now = 0.2;
        input.Feed();
        Assert.True(input.Primed);   // a whole window: the old place may start
        input.Seek(50 * Bar);
        Assert.False(input.Primed);
        Assert.Equal(0, input.Pull(l, r));   // the old frames are not played, and the new place has not started
        PublishBar(store, 50);
        input.Feed();
        clock.Now = 0.3;
        Assert.Equal(0, input.Pull(l, r));   // a bar of the new place: unknown rate, waits
        for (long b = 51; b < 60; b++) PublishBar(store, b);
        clock.Now = 3.0;
        input.Feed();   // 9 bars in 2.8 s: slower than real time, the lead is not enough yet
        int got = input.Pull(l, r);
        Assert.Equal(0, got);
        Assert.True(input.HeldFrames >= 3 * Step);
        for (long b = 60; b < 83; b++) PublishBar(store, b);
        clock.Now = 3.1;
        input.Feed();   // a whole window of the new place (the window of bars 49 to 80 and then part of the next)
        input.Feed();
        Assert.Equal(Step, input.Pull(l, r));
        Assert.Equal(Value(50 * Bar, 0), l[0]);
        Assert.Equal(Value(50 * Bar, 1), r[0]);
    }

    [Fact]
    public void The_wait_has_a_cap_and_then_plays_what_there_is()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        PublishBar(store, 0);
        input.Feed();
        short[] l = new short[Step], r = new short[Step];
        clock.Now = 7.9;
        input.Feed();
        Assert.Equal(0, input.Pull(l, r));
        clock.Now = 8.1;
        Assert.Equal(Step, input.Pull(l, r));
        Assert.Equal(Value(0, 0), l[0]);
    }

    private static short[][] Approximate(long frames, short value) => [Enumerable.Repeat(value, (int)frames).ToArray(), Enumerable.Repeat(value, (int)frames).ToArray()];

    [Fact]
    public void Approximate_frames_alone_start_the_place_as_exact_ones_do()
    {
        // pulse.mode quick: nothing calls Feed, the adaptive thread is the only writer
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        int epoch = input.SeekGeneration;
        short[] l = new short[Step], r = new short[Step];
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(epoch, 0, Approximate(Bar, 300)));
        clock.Now = 0.1;
        Assert.Equal(0, input.Pull(l, r));   // one bar and no rate: waits
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(epoch, Bar, Approximate(31 * Bar, 300)));
        Assert.True(input.Primed);   // a whole window
        Assert.Equal(Step, input.Pull(l, r));   // the same instant, not the wait cap
        Assert.Equal(300, l[0]);
    }

    [Fact]
    public void After_a_seek_approximate_frames_of_the_old_place_neither_play_nor_start_the_new_one()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        int old = input.SeekGeneration;
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(old, 0, Approximate(32 * Bar, 300)));
        input.Seek(50 * Bar);
        Assert.Equal(ApproximatePut.Stale, input.PutApproximate(old, 32 * Bar, Approximate(32 * Bar, 300)));
        Assert.False(input.Primed);
        short[] l = new short[Step], r = new short[Step];
        Assert.Equal(0, input.Pull(l, r));
        int epoch = input.SeekGeneration;
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(epoch, 50 * Bar, Approximate(32 * Bar, 700)));
        Assert.Equal(Step, input.Pull(l, r));
        Assert.All(l, v => Assert.Equal(700, v));
    }

    [Fact]
    public void An_approximate_unit_made_fast_enough_starts_with_its_own_frames_and_a_slow_one_waits()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput fast = NewInput(store, clock, Rule);
        fast.Seek(0);
        short[] l = new short[Step], r = new short[Step];
        Assert.Equal(ApproximatePut.Taken, fast.PutApproximate(fast.SeekGeneration, 0, Approximate(Bar, 300), framesPerSecond: 10 * 1000));
        Assert.Equal(Step, fast.Pull(l, r));   // ten times real time: no lead needed, no measuring time
        Assert.Equal(10 * 1000, fast.PrimedRate);

        SegmentInput slow = NewInput(store, clock, Rule);
        slow.Seek(0);
        Assert.Equal(ApproximatePut.Taken, slow.PutApproximate(slow.SeekGeneration, 0, Approximate(Bar, 300), framesPerSecond: 900));
        Assert.Equal(0, slow.Pull(l, r));   // slower than real time: it needs a lead of several seconds
        Assert.False(slow.Primed);
    }

    [Fact]
    public void The_wait_is_not_counted_as_underruns()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        PublishBar(store, 0);
        input.Feed();
        short[] l = new short[Step], r = new short[Step];
        Assert.Equal(0, input.Pull(l, r));
        Assert.Equal(0, input.Underruns);
        Assert.Equal(Step, input.HeldFrames);
    }

    // review 5, finding 17: the ring is two windows; a take played through it many times, and a read larger than the ring, stay exact
    [Fact]
    public void A_take_played_through_a_ring_of_two_small_windows_stays_exact_at_the_boundary()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        for (long b = 0; b < Total; b++) PublishBar(store, b);
        SegmentInput input = new(store, Key, Total * Bar, windowBars: 1, priming: Rule, clock: () => clock.Now);   // a ring of 256 frames
        input.Seek(0);
        short[] l = new short[1000], r = new short[1000];   // a read larger than the whole ring
        long delivered = 0;
        for (int k = 0; k < 4000 && delivered < Total * Bar; k++)
        {
            clock.Now = k * 0.01;
            input.Feed();
            int n = input.Pull(l, r);
            Assert.True(n <= 256, $"a read gave {n} frames from a ring of 256");
            for (int j = 0; j < n; j++)
            {
                Assert.Equal(Value(delivered + j, 0), l[j]);
                Assert.Equal(Value(delivered + j, 1), r[j]);
            }

            delivered += n;
        }

        Assert.Equal(Total * Bar, delivered);
    }

    // a producer that is fast, then very slow, then fast again: every frame played is the right one, in order, and the wait stays under its cap
    [Fact]
    public void A_producer_whose_rate_varies_widely_plays_only_right_frames_in_order()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        short[] l = new short[Step], r = new short[Step];
        double made = 0, firstAudio = -1;
        long delivered = 0;
        for (int k = 0; k < 3000 && delivered < Total * Bar; k++)
        {
            double t = k * 0.01;
            clock.Now = t;
            double rate = t < 1 ? 5000 : t < 4 ? 150 : 8000;   // frames per second
            made = Math.Min(Total * Bar, made + (rate * 0.01));
            long bars = (long)(made / Bar);
            for (long b = PublishedBars; b < bars; b++) PublishBar(store, b);
            PublishedBars = Math.Max(PublishedBars, bars);
            input.Feed();
            int n = input.Pull(l, r);
            for (int j = 0; j < n; j++)
            {
                Assert.Equal(Value(delivered + j, 0), l[j]);
                Assert.Equal(Value(delivered + j, 1), r[j]);
            }

            if (n > 0 && firstAudio < 0) firstAudio = t;
            delivered += n;
        }

        Assert.True(firstAudio >= 0 && firstAudio <= 8.1, $"first audio at {firstAudio}");
        Assert.Equal(Total * Bar, delivered);
    }

    private long PublishedBars;

    // exact and approximate frames for the same place: what is played is one or the other, in order, and once the exact frames are there the approximate ones are gone
    [Fact]
    public void Exact_and_approximate_producers_for_the_same_place_never_play_a_mixture_of_one_frame()
    {
        Clock clock = new();
        SegmentStore store = NewStore();
        SegmentInput input = NewInput(store, clock, Rule);
        input.Seek(0);
        int epoch = input.SeekGeneration;
        Assert.Equal(ApproximatePut.Taken, input.PutApproximate(epoch, 0, Approximate(32 * Bar, 300), framesPerSecond: 10 * 1000));
        for (long b = 0; b < Total; b++) PublishBar(store, b);
        short[] l = new short[Step], r = new short[Step];
        long delivered = 0;
        for (int k = 0; k < 2000 && delivered < Total * Bar; k++)
        {
            clock.Now = k * 0.01;
            input.Feed();
            int n = input.Pull(l, r);
            for (int j = 0; j < n; j++)
            {
                long f = delivered + j;
                bool exact = l[j] == Value(f, 0) && r[j] == Value(f, 1);
                bool approx = l[j] == 300 && r[j] == 300;
                Assert.True(exact || approx, $"frame {f} is neither the exact nor the approximate frame");
                if (f >= 32 * Bar) Assert.True(exact, $"frame {f} is past the approximate frames and must be exact");
            }

            delivered += n;
        }

        Assert.Equal(Total * Bar, delivered);
    }
}
