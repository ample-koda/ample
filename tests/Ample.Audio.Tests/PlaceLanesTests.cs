using System.Collections;
using System.Reflection;
using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>The threads that work out the places of running counts: a count that throws does not take one of them away, and its fault can be read.</summary>
// alone: PlaceLanes.Running counts the threads of the whole process, and the counts of another test class keep them busy
[Collection("Wall-clock limits (measured alone)")]
public sealed class PlaceLanesTests
{
    // the counts that other tests made are worked out for ten minutes of song each, and a cache keeps them: on four processors one thread does them all, for minutes
    public PlaceLanesTests()
    {
        Clear(typeof(StreamingEffects), "RingPlaces");
        Clear(typeof(StreamingEffects).GetNestedType("RunningCount", BindingFlags.NonPublic)!, "Shared");
        EndAll();
        Assert.True(SpinWait.SpinUntil(() => PlaceLanes.Running == 0, TimeSpan.FromSeconds(30)), "counts of other tests are still worked out");   // test-pattern-ok: a hang limit
    }

    // a count with a fault is left alone. Collecting the garbage is not enough: the thread holds the count that it works on
    private static void EndAll()
    {
        lock ((Lock)Of("Gate"))
        {
            foreach (string list in new[] { "Waiting", "Busy" })
            {
                foreach (WeakReference<PlaceLanes.IFill> held in (List<WeakReference<PlaceLanes.IFill>>)Of(list))
                {
                    if (held.TryGetTarget(out PlaceLanes.IFill? fill)) fill.Fault ??= "ended by PlaceLanesTests";
                }
            }
        }

        static object Of(string field) => typeof(PlaceLanes).GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
    }

    private static void Clear(Type owner, string cache) => ((IDictionary)owner.GetField(cache, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Clear();

    [Fact]
    public void Counts_that_somebody_still_holds_are_ended_before_a_test_begins()
    {
        Endless[] left = [.. Enumerable.Range(0, 20).Select(_ => new Endless())];
        foreach (Endless count in left) PlaceLanes.Add(count);
        Assert.True(SpinWait.SpinUntil(() => left.Any(c => c.Done > 0), TimeSpan.FromSeconds(30)), "no count was begun");   // test-pattern-ok: a hang limit
        EndAll();
        Assert.True(SpinWait.SpinUntil(() => PlaceLanes.Running == 0, TimeSpan.FromSeconds(30)), $"{PlaceLanes.Running} threads still run");   // test-pattern-ok: a hang limit
        GC.KeepAlive(left);
    }

    [Fact]
    public void A_count_that_throws_takes_no_worker_away_and_the_next_count_is_worked_out()
    {
        Thrower[] throwers = [.. Enumerable.Range(0, 16).Select(_ => new Thrower())];   // more than there are workers
        foreach (Thrower thrower in throwers) PlaceLanes.Add(thrower);
        bool tried = SpinWait.SpinUntil(() => throwers.All(t => t.Calls > 0), TimeSpan.FromSeconds(10));   // test-pattern-ok: a hang limit
        Assert.True(tried, $"{throwers.Count(t => t.Calls > 0)} of 16 counts were tried: the workers are gone");
        Steady good = new(40);
        PlaceLanes.Add(good);
        Assert.True(SpinWait.SpinUntil(() => good.Reaches(39), TimeSpan.FromSeconds(10)), $"{good.Done} of 40 places");   // test-pattern-ok: a hang limit
        // each was tried once and is left alone, with what it threw; no thread is kept by them
        Assert.All(throwers, t => Assert.Equal(1, t.Calls));
        Assert.All(throwers, t => Assert.Contains("the curve was readable", t.Fault, StringComparison.Ordinal));
        Assert.True(SpinWait.SpinUntil(() => PlaceLanes.Running == 0, TimeSpan.FromSeconds(30)), $"{PlaceLanes.Running} threads still run");   // test-pattern-ok: a hang limit
        GC.KeepAlive(throwers);
    }

    [Fact]
    public void A_count_has_at_most_the_most_places_and_a_place_past_them_is_never_reached()
    {
        const int Most = StreamingEffects.Places<long>.Most;
        StreamingEffects.Places<long> count = new(() => (state, _) => state + 1, 0, (state, samples) => state + samples);
        long last = ((long)Most * PlaceLanes.Every) - 1, past = (long)Most * PlaceLanes.Every;
        count.Want(last);
        Assert.True(SpinWait.SpinUntil(() => count.Reaches(last), TimeSpan.FromSeconds(60)), $"{count.Done} places");   // test-pattern-ok: a hang limit
        count.Want(past);   // more than there can be: not asked for, so nothing more is wanted
        Assert.False(count.More);
        count.Want(long.MaxValue);
        Assert.False(count.More);
        Assert.Equal(Most, count.Done);
        Assert.False(count.Reaches(past));
        Assert.False(count.Reaches(long.MaxValue));
        Assert.Equal((last - (last % PlaceLanes.Every), last - (last % PlaceLanes.Every)), count.Before(last, 0, 0));
        Assert.Equal((last - (last % PlaceLanes.Every), last - (last % PlaceLanes.Every)), count.Before(long.MaxValue, 0, 0));   // the last one that is there
    }

    [Fact]
    public void A_count_with_a_fault_is_not_worked_on_again()
    {
        // its walker stopped in the middle of a place: what it would give from there is a wrong place, in silence
        int steps = 0;
        long stopAt = (2L * PlaceLanes.Every) + 5;
        StreamingEffects.Places<long> count = new(
            () => (state, sample) =>
            {
                Interlocked.Increment(ref steps);
                return sample == stopAt ? throw new InvalidOperationException("the curve was readable") : state + 1;
            },
            0);
        count.Want(4L * PlaceLanes.Every);
        Assert.True(SpinWait.SpinUntil(() => count.Fault is not null, TimeSpan.FromSeconds(30)), "no fault");   // test-pattern-ok: a hang limit
        Assert.True(SpinWait.SpinUntil(() => PlaceLanes.Running == 0, TimeSpan.FromSeconds(30)), "threads still run");   // test-pattern-ok: a hang limit
        (int done, int walked) = (count.Done, Volatile.Read(ref steps));
        count.Want(40L * PlaceLanes.Every);   // what a reader does that asks for a place further on
        PlaceLanes.Again(count);
        Assert.True(count.FillOne() is false, "a count with a fault gave a place");
        Assert.True(SpinWait.SpinUntil(() => PlaceLanes.Running == 0, TimeSpan.FromSeconds(30)), "threads still run");   // test-pattern-ok: a hang limit
        Assert.Equal(done, count.Done);
        Assert.Equal(walked, Volatile.Read(ref steps));
        Assert.False(count.Reaches(4L * PlaceLanes.Every));

        Thrower thrower = new();
        PlaceLanes.Add(thrower);
        Assert.True(SpinWait.SpinUntil(() => thrower.Fault is not null, TimeSpan.FromSeconds(30)), "no fault");   // test-pattern-ok: a hang limit
        PlaceLanes.Again(thrower);
        Assert.True(SpinWait.SpinUntil(() => PlaceLanes.Running == 0, TimeSpan.FromSeconds(30)), "threads still run");   // test-pattern-ok: a hang limit
        Assert.Equal(1, thrower.Calls);
    }

    private sealed class Thrower : PlaceLanes.IFill
    {
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public long Order { get; set; }

        public int Done => 0;

        public bool More => Fault is null;

        public string? Fault { get; set; }

        public bool Reaches(long sample) => false;

        public void Want(long sample)
        {
        }

        public bool FillOne()
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("the curve was readable");
        }
    }

    private sealed class Endless : PlaceLanes.IFill
    {
        private int done;

        public long Order { get; set; }

        public int Done => Volatile.Read(ref done);

        public bool More => Fault is null;

        public string? Fault { get; set; }

        public bool Reaches(long sample) => false;

        public void Want(long sample)
        {
        }

        public bool FillOne()
        {
            Interlocked.Increment(ref done);
            Thread.Yield();
            return Fault is null;
        }
    }

    private sealed class Steady(int places) : PlaceLanes.IFill
    {
        private int done;

        public int Done => Volatile.Read(ref done);

        public bool More => Done < places;

        public string? Fault { get; set; }

        public void Want(long sample)
        {
        }

        public long Order { get; set; }

        public bool Reaches(long sample) => Done > sample;

        public bool FillOne() => Interlocked.Increment(ref done) < places;
    }
}
