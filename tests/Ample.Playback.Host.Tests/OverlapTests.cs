namespace Ample.Playback.Host.Tests;

/// <summary>The project read that runs beside the parse of a song (C4). All of these fail on main: there is no Overlap there and the steps ran one after the other.</summary>
public class OverlapTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);   // test-pattern-ok: liveness bound, not a speed claim

    [Fact]
    public async Task The_two_steps_run_at_the_same_time_and_give_their_own_results()
    {
        using ManualResetEventSlim backgroundStarted = new(false);
        using ManualResetEventSlim foregroundStarted = new(false);
        int backgroundRuns = 0, foregroundRuns = 0;

        (string background, int foreground) = await Overlap.BothAsync(
            async () =>
            {
                Interlocked.Increment(ref backgroundRuns);
                backgroundStarted.Set();
                // it can only finish when the foreground step has begun: run one after the other, this wait would never end
                Assert.True(foregroundStarted.Wait(Limit));
                await Task.Yield();
                return "id";
            },
            () =>
            {
                Interlocked.Increment(ref foregroundRuns);
                foregroundStarted.Set();
                Assert.True(backgroundStarted.Wait(Limit));
                return 42;
            });

        Assert.Equal(("id", 42), (background, foreground));
        Assert.Equal((1, 1), (backgroundRuns, foregroundRuns));   // each step ran once
    }

    [Fact]
    public async Task A_foreground_error_is_thrown_after_the_background_step_has_ended()
    {
        bool backgroundEnded = false;

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => Overlap.BothAsync<int, int>(
            async () =>
            {
                await Task.Delay(50);   // test-pattern-ok: a floor, the step must still be waited for; it cannot fail by being slow
                backgroundEnded = true;
                return 1;
            },
            () => throw new InvalidOperationException("parse failed")));

        Assert.Equal("parse failed", error.Message);
        Assert.True(backgroundEnded);
    }

    [Fact]
    public async Task A_background_error_is_thrown_when_the_foreground_step_went_well()
    {
        await Assert.ThrowsAsync<IOException>(() => Overlap.BothAsync<int, int>(() => throw new IOException("manifest"), () => 1));
    }

    [Fact]
    public async Task When_both_steps_fail_the_foreground_error_wins_and_nothing_is_left_unobserved()
    {
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => Overlap.BothAsync<int, int>(
            () => throw new IOException("manifest"),
            () => throw new InvalidOperationException("parse")));

        Assert.Equal("parse", error.Message);
    }
}
