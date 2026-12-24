namespace Ample.Assistant.Codex.Tests;

/// <summary>One Codex account does one task at a time, across processes, unless the person chose sessions at the same time.</summary>
[Collection("Working directory")]
public sealed class CodexGateTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-codexgate-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
    }

    [Fact]
    public async Task The_second_task_on_an_account_says_once_that_it_waits_and_goes_on_when_the_first_is_done()
    {
        IDisposable first = await CodexGate.AcquireAsync(home, CodexGate.KeyOf(null), CancellationToken.None);
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int said = 0;
        Task<IDisposable> second = CodexGate.AcquireAsync(home, CodexGate.KeyOf(null), CancellationToken.None, () => { Interlocked.Increment(ref said); waits.TrySetResult(); });
        await waits.Task.WaitAsync(Patience);
        Assert.False(second.IsCompleted);
        first.Dispose();
        using IDisposable now = await second.WaitAsync(Patience);
        Assert.Equal(1, said);
    }

    [Fact]
    public async Task Another_account_does_not_wait()
    {
        using IDisposable one = await CodexGate.AcquireAsync(home, CodexGate.KeyOf(null), CancellationToken.None);
        using IDisposable other = await CodexGate.AcquireAsync(home, CodexGate.KeyOf("/a/home"), CancellationToken.None, () => Assert.Fail("it waited")).WaitAsync(Patience);
    }

    [Fact]
    public void Every_way_to_name_the_same_codex_home_is_the_same_account()
    {
        string usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        string? set = Environment.GetEnvironmentVariable("CODEX_HOME");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_HOME", null);
            Assert.Equal("server-account", CodexGate.KeyOf(null));   // the name that older versions lock
            Assert.Equal("server-account", CodexGate.KeyOf(string.Empty));
            Assert.Equal("server-account", CodexGate.KeyOf(usual));
            Assert.Equal("server-account", CodexGate.KeyOf(Path.Combine(usual, "x", "..") + Path.DirectorySeparatorChar));
            string own = Path.Combine(home, "own");
            Directory.CreateDirectory(own);
            Assert.NotEqual("server-account", CodexGate.KeyOf(own));
            Assert.Equal(CodexGate.KeyOf(own), CodexGate.KeyOf(Path.Combine(home, ".", "own") + Path.DirectorySeparatorChar));
            Environment.SetEnvironmentVariable("CODEX_HOME", own);
            Assert.Equal(CodexGate.KeyOf(own), CodexGate.KeyOf(null));   // Codex itself takes that folder when none is given
        }
        finally
        {
            Environment.SetEnvironmentVariable("CODEX_HOME", set);
        }
    }

    [UnixFact("a link needs a right that a person has not got on Windows")]
    public void A_link_to_a_codex_home_or_above_it_is_the_same_account()
    {
        string own = Path.Combine(home, "real", "own");
        Directory.CreateDirectory(own);
        File.CreateSymbolicLink(Path.Combine(home, "above"), Path.Combine(home, "real"));
        File.CreateSymbolicLink(Path.Combine(home, "itself"), own);
        Assert.Equal(CodexGate.KeyOf(own), CodexGate.KeyOf(Path.Combine(home, "above", "own")));
        Assert.Equal(CodexGate.KeyOf(own), CodexGate.KeyOf(Path.Combine(home, "itself")));
    }

    [Fact]
    public async Task Together_waits_for_nobody_and_nobody_waits_for_it()
    {
        using IDisposable held = await CodexGate.AcquireAsync(home, "account", CancellationToken.None);
        using IDisposable at = await CodexGate.AcquireAsync(home, "account", CancellationToken.None, () => Assert.Fail("it waited"), together: true).WaitAsync(Patience);
        held.Dispose();
        using IDisposable next = await CodexGate.AcquireAsync(home, "account", CancellationToken.None, () => Assert.Fail("it waited")).WaitAsync(Patience);
    }

    [Fact]
    public async Task A_task_that_waits_can_be_stopped_and_leaves_the_account_to_the_others()
    {
        IDisposable first = await CodexGate.AcquireAsync(home, "account", CancellationToken.None);
        using CancellationTokenSource stop = new();
        TaskCompletionSource waits = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IDisposable> second = CodexGate.AcquireAsync(home, "account", stop.Token, waits.SetResult);
        await waits.Task.WaitAsync(Patience);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(Patience));
        first.Dispose();
        using IDisposable third = await CodexGate.AcquireAsync(home, "account", CancellationToken.None).WaitAsync(Patience);
    }

    [Fact]
    public async Task Of_many_tasks_only_one_has_the_account_at_a_time()
    {
        int inside = 0, most = 0;
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            using IDisposable account = await CodexGate.AcquireAsync(home, "account", CancellationToken.None);
            int now = Interlocked.Increment(ref inside);
            InterlockedMax(ref most, now);
            await Task.Yield();
            Interlocked.Decrement(ref inside);
        }))).WaitAsync(Patience);
        Assert.Equal(1, most);
        Assert.Single(Directory.GetFiles(Path.Combine(home, "codex-locks")));   // the file stays: removed, two tasks could each lock a file of that name
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }
}
