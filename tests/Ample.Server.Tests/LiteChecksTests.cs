using Ample.Server.Lite;

namespace Ample.Server.Tests;

/// <summary>The turns of the public language tooling (security finding 164): a few at a time, one per client, the longest waiting first.</summary>
public sealed class LiteChecksTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);   // only so that a broken test ends

    private static string[] Client(int n) => [$"c:{n}", $"ip:10.0.0.{n}"];

    [Fact]
    public async Task Never_more_run_than_allowed_and_a_place_goes_to_the_longest_waiting()
    {
        LiteChecks checks = new(new LiteLimits(ConcurrentChecks: 2));
        IDisposable one = await checks.EnterAsync(Client(1), default), two = await checks.EnterAsync(Client(2), default);
        Task<IDisposable> three = checks.EnterAsync(Client(3), default), four = checks.EnterAsync(Client(4), default);
        Assert.Equal(2, checks.Waiting);
        one.Dispose();
        one.Dispose();   // twice gives one place
        using IDisposable third = await three.WaitAsync(Patience);
        Assert.Equal(1, checks.Waiting);
        Assert.False(four.IsCompleted);
        two.Dispose();
        using IDisposable fourth = await four.WaitAsync(Patience);
        Assert.Equal(0, checks.Waiting);
    }

    [Fact]
    public async Task A_client_with_a_check_running_does_not_take_the_place_of_others()
    {
        LiteChecks checks = new(new LiteLimits(ConcurrentChecks: 2));
        IDisposable slow = await checks.EnterAsync(["c:a", "ip:10.0.0.1"], default);
        Task<IDisposable> again = checks.EnterAsync(["c:b", "ip:10.0.0.1"], default);   // another cookie, the same address
        using (await checks.EnterAsync(Client(2), default).WaitAsync(Patience)) Assert.False(again.IsCompleted);
        Assert.Equal(1, checks.Waiting);
        slow.Dispose();
        using IDisposable next = await again.WaitAsync(Patience);
    }

    [Fact]
    public async Task Who_goes_away_gives_the_place_up_and_who_waits_too_long_is_told_to_come_back()
    {
        LiteChecks checks = new(new LiteLimits(ConcurrentChecks: 1, CheckWaitSeconds: 0));
        IDisposable running = await checks.EnterAsync(Client(1), default);
        using CancellationTokenSource gone = new();
        Task<IDisposable> left = checks.EnterAsync(Client(2), gone.Token);
        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left.WaitAsync(Patience));

        LiteRejectedException busy = await Assert.ThrowsAsync<LiteRejectedException>(() => checks.EnterRequestAsync(Client(3), default).WaitAsync(Patience));
        Assert.Equal((429, "AMPL930"), (busy.Status, busy.Code));
        Assert.True(busy.RetryAfterSeconds > 0);
        Assert.Equal(0, checks.Waiting);
        running.Dispose();
        using IDisposable free = await checks.EnterAsync(Client(4), default).WaitAsync(Patience);   // nobody who left holds the place
    }

    [Fact]
    public async Task Many_at_once_keep_to_the_number_and_to_one_per_client()
    {
        LiteChecks checks = new(new LiteLimits(ConcurrentChecks: 3));
        int[] perClient = new int[5];
        int running = 0, most = 0, broken = 0;
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(async () =>
        {
            int client = i % perClient.Length;
            using IDisposable turn = await checks.EnterAsync(Client(client), default);
            int now = Interlocked.Increment(ref running);
            if (now > 3 || Interlocked.Increment(ref perClient[client]) > 1) Interlocked.Increment(ref broken);
            InterlockedMax(ref most, now);
            await Task.Yield();
            Interlocked.Decrement(ref perClient[client]);
            Interlocked.Decrement(ref running);
        }))).WaitAsync(Patience);
        Assert.Equal(0, broken);
        Assert.InRange(most, 1, 3);
        Assert.Equal(0, checks.Waiting);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        for (int seen = Volatile.Read(ref target); value > seen; seen = Volatile.Read(ref target))
        {
            if (Interlocked.CompareExchange(ref target, value, seen) == seen) return;
        }
    }
}
