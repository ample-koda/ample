using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>The rule of <see cref="AudioThreadBytes"/>: when may a pass that counted bytes be tried again (plan D step 10, piece 3b).</summary>
[Collection("Shared array pools (emptied for the whole process)")]
public sealed class AudioThreadBytesTests
{
    private static AudioThreadBytes.Pass Counted(params long[] bytes) => new([.. bytes.Select((b, i) => ((long)i * 256, b))], "");

    // passes in turn: the k-th call of prepare gives the k-th pass, and a gen2 collection runs in the passes that ask for one
    private static (Func<Func<AudioThreadBytes.Pass>> Prepare, Func<int> Made) Passes(params (bool Gen2, long[] Bytes)[] passes)
    {
        int made = 0;
        return (() =>
        {
            (bool gen2, long[] bytes) = passes[made++];
            return () =>
            {
                if (gen2) GC.Collect(2, GCCollectionMode.Forced, blocking: true);
                return Counted(bytes);
            };
        }, () => made);
    }

    [Fact]
    public void A_pass_that_counts_nothing_passes_at_once()
    {
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((false, []));
        Assert.Null(AudioThreadBytes.Measure(prepare));
        Assert.Equal(1, made());
    }

    [Fact]
    public void Bytes_counted_in_a_region_that_held_fail_without_another_pass()
    {
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((false, [24]), (false, []));
        Assert.StartsWith("allocated on this thread while no GC could run: pass 1 (", AudioThreadBytes.Measure(prepare), StringComparison.Ordinal);   // xUnit cuts a long message: the reason is first
        Assert.Equal(1, made());
    }

    [Fact]
    public void Less_than_a_quantum_with_a_gen2_in_the_pass_is_tried_again_and_a_clean_pass_passes()
    {
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((true, [8128]), (false, []));
        Assert.Null(AudioThreadBytes.Measure(prepare, region: false));
        Assert.Equal(2, made());
    }

    [Fact]
    public void A_buffer_of_a_quantum_or_more_fails_although_a_gen2_ran()
    {
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((true, [AudioThreadBytes.Quantum]), (false, []));
        Assert.NotNull(AudioThreadBytes.Measure(prepare, region: false));
        Assert.Equal(1, made());
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Bytes_without_a_gen2_fail()
    {
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((false, [40]), (false, []));
        Assert.StartsWith("no gen2 collection completed: pass 1 (", AudioThreadBytes.Measure(prepare, region: false, patience: TimeSpan.FromMilliseconds(200)), StringComparison.Ordinal);
        Assert.Equal(1, made());
    }

    [Fact]
    public void A_gen2_that_completes_seconds_after_the_pass_is_waited_for()
    {
        // the counter moves while a background collection runs, and that one is counted when it is done: on a busy machine more than 3 s later
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((false, [7912]), (false, []));
        using Timer late = new(_ => GC.Collect(2, GCCollectionMode.Forced, blocking: true), null, 3000, Timeout.Infinite);
        Assert.Null(AudioThreadBytes.Measure(prepare, region: false));
        Assert.Equal(2, made());
    }

    [Fact]
    public void Three_passes_that_each_count_fail()
    {
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((true, [100]), (true, [100]), (true, [100]), (false, []));
        Assert.Contains("pass 3", AudioThreadBytes.Measure(prepare, region: false));
        Assert.Equal(3, made());
    }

    [Fact]
    public void Bytes_in_two_buffers_of_one_pass_fail_although_a_gen2_ran()
    {
        // a collection moves the counter once; an allocation on the audio thread counts in buffer after buffer
        (Func<Func<AudioThreadBytes.Pass>> prepare, Func<int> made) = Passes((true, [32, 32]), (false, []));
        Assert.NotNull(AudioThreadBytes.Measure(prepare, region: false));
        Assert.Equal(1, made());
    }

    [Fact]
    public void Steady_counts_each_buffer_and_names_the_one_that_allocated()
    {
        int calls = 0;
        object? keep = null;
        Assert.Null(AudioThreadBytes.Steady(50, _ => calls++));
        Assert.Equal(50, calls);
        string? why = AudioThreadBytes.Steady(50, k => { if (k == 7) keep = new byte[100]; }, () => " detail");
        Assert.NotNull(keep);
        Assert.Contains("[frame 7:", why, StringComparison.Ordinal);
        Assert.Contains(" detail", why, StringComparison.Ordinal);
    }
}
