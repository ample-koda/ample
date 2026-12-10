
namespace Ample.Core.Tests;

/// <summary>
/// T11 step S2: the guards of the <see cref="PlanPool"/>. Each test is written so that removing the guard it names makes it fail (not hang: every wait has a limit).
/// </summary>
public sealed class PlanPoolTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static Action<Func<bool>> Work(Action work) => _ => work();

    [Fact]
    public void The_caller_alone_runs_every_task_once_in_the_order_given()
    {
        using PlanPool pool = new(0);
        List<int> order = [];
        pool.Run([.. Enumerable.Range(0, 12).Select(i => Work(() => order.Add(i)))]);
        Assert.Equal(Enumerable.Range(0, 12), order);
        Assert.Equal(12, pool.Helped);
    }

    [Fact]
    public void The_pool_threads_and_the_caller_work_on_one_batch_at_the_same_time()
    {
        using PlanPool pool = new(3);
        int arrived = 0, met = 0;
        // four tasks that each wait until all four are inside: only a batch that is really worked on by four threads gets through
        pool.Run([.. Enumerable.Range(0, 4).Select(_ => Work(() =>
        {
            Interlocked.Increment(ref arrived);
            SpinWait.SpinUntil(() => Volatile.Read(ref arrived) == 4, Patience);
            if (Volatile.Read(ref arrived) == 4) Interlocked.Increment(ref met);
        }))]);
        Assert.Equal(4, met);
        Assert.Equal(4, pool.PeakConcurrency);
    }

    [Fact]
    public void A_task_cannot_start_a_batch_so_a_full_pool_never_starves_its_caller()
    {
        using PlanPool pool = new(0);
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => pool.Run([Work(() => pool.Run([Work(() => { })]))]));
        Assert.Contains("nested", e.Message, StringComparison.Ordinal);
        using PlanPool busy = new(2);
        Assert.Throws<InvalidOperationException>(() => busy.Run([.. Enumerable.Range(0, 6).Select(_ => Work(() => busy.Run([Work(() => { })])))]));
    }

    [Fact]
    public void A_failed_task_stops_the_rest_and_its_exception_comes_out_of_Run()
    {
        using PlanPool pool = new(0);
        int ran = 0;
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => pool.Run([.. Enumerable.Range(0, 20).Select(i => Work(() =>
        {
            Interlocked.Increment(ref ran);
            if (i == 3) throw new InvalidOperationException("boom");
        }))]));
        Assert.Equal("boom", e.Message);
        Assert.Equal(4, ran);
        Assert.Equal(16, pool.Skipped);
    }

    [Fact]
    public void An_obsolete_batch_starts_nothing_more_and_is_cancelled()
    {
        using PlanPool pool = new(0);
        int ran = 0;
        Action<Func<bool>>[] tasks = [.. Enumerable.Range(0, 10).Select(_ => Work(() => Interlocked.Increment(ref ran)))];
        Assert.Throws<OperationCanceledException>(() => pool.Run(tasks, PlanPriority.Foreground, () => Volatile.Read(ref ran) >= 2));
        Assert.Equal(2, ran);
    }

    [Fact]
    public void A_task_sees_the_stop_of_its_batch_while_it_runs()
    {
        using PlanPool pool = new(1);
        using ManualResetEventSlim started = new(false);
        bool sawStop = false;
        Assert.Throws<InvalidOperationException>(() => pool.Run(
        [
            stopped =>
            {
                started.Set();
                sawStop = SpinWait.SpinUntil(stopped, Patience);
            },
            _ =>
            {
                Assert.True(started.Wait(Patience));
                throw new InvalidOperationException("failed");
            },
        ]));
        Assert.True(sawStop, "the running task was never told that the batch had failed");
    }

    [Fact]
    public void A_real_failure_comes_out_before_a_cancellation()
    {
        using PlanPool pool = new(1);
        using ManualResetEventSlim cancelling = new(false), failed = new(false);
        Assert.Throws<InvalidOperationException>(() => pool.Run(
        [
            _ =>
            {
                cancelling.Set();
                Assert.True(failed.Wait(Patience));
                throw new OperationCanceledException();
            },
            _ =>
            {
                Assert.True(cancelling.Wait(Patience));
                try
                {
                    throw new InvalidOperationException("real");
                }
                finally
                {
                    failed.Set();
                }
            },
        ]));
    }

    [Fact]
    public async Task A_worker_takes_foreground_tasks_before_background_ones()
    {
        using PlanPool pool = new(1);
        using ManualResetEventSlim release = new(false), bg0 = new(false), fg0 = new(false);
        int holding = 0;
        List<string> order = [];
        Action<Func<bool>> Mark(string name) => _ =>
        {
            lock (order) order.Add(name);
        };

        // both threads that could work (the one worker and the caller of this batch) are busy, so what is queued next waits for the worker
        Task hold = Task.Run(() => pool.Run([.. Enumerable.Range(0, 2).Select(_ => (Action<Func<bool>>)(_ =>
        {
            Interlocked.Increment(ref holding);
            Assert.True(release.Wait(Patience));
        }))]));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref holding) == 2, Patience));
        // the callers of the next two batches stay in their first task, so the other tasks of both batches can only be taken by the worker
        Task background = Task.Run(() => pool.Run([_ => Assert.True(bg0.Wait(Patience)), Mark("bg1"), Mark("bg2")], PlanPriority.Background));
        Assert.True(SpinWait.SpinUntil(() => pool.Batches == 2, Patience));
        Task foreground = Task.Run(() => pool.Run([_ => Assert.True(fg0.Wait(Patience)), Mark("fg1"), Mark("fg2")], PlanPriority.Foreground));
        Assert.True(SpinWait.SpinUntil(() => pool.Batches == 3, Patience));
        Thread.Sleep(100);   // both callers are inside their first task
        release.Set();
        Assert.True(SpinWait.SpinUntil(() =>
        {
            lock (order) return order.Count == 4;
        }, Patience));
        bg0.Set();
        fg0.Set();
        await Task.WhenAll(hold, background, foreground).WaitAsync(Patience);
        lock (order) Assert.Equal(["fg1", "fg2", "bg1", "bg2"], order);
    }

    [Fact]
    public async Task Many_callers_at_once_get_every_task_run_exactly_once()
    {
        using PlanPool pool = new(3);
        const int Callers = 4, Batches = 150, Tasks = 25;
        int[] counts = new int[Callers * Batches * Tasks];
        Task[] callers = [.. Enumerable.Range(0, Callers).Select(c => Task.Factory.StartNew(() =>
        {
            for (int b = 0; b < Batches; b++)
            {
                int batch = (c * Batches) + b;
                Action<Func<bool>>[] tasks = [.. Enumerable.Range(0, Tasks).Select(t => Work(() => Interlocked.Increment(ref counts[(batch * Tasks) + t])))];
                pool.Run(tasks, b % 3 == 0 ? PlanPriority.Background : PlanPriority.Foreground);
            }
        }, TaskCreationOptions.LongRunning))];
        await Task.WhenAll(callers).WaitAsync(TimeSpan.FromMinutes(2));
        Assert.All(counts, n => Assert.Equal(1, n));
        Assert.Equal(Callers * Batches * Tasks, pool.TasksRun);
    }

    [Fact]
    public void A_disposed_pool_refuses_a_batch()
    {
        PlanPool pool = new(2);
        pool.Dispose();
        Assert.Throws<ObjectDisposedException>(() => pool.Run([Work(() => { })]));
    }
}
