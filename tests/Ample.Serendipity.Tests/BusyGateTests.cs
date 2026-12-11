namespace Ample.Serendipity.Tests;

/// <summary>The count of work that keeps the Studio busy, behind the grey busy screen.</summary>
public sealed class BusyGateTests
{
    [Fact]
    public void A_gate_is_busy_while_work_runs_and_free_after_it_ended()
    {
        BusyGate gate = new();
        Assert.False(gate.IsBusy);
        IDisposable work = gate.Begin("Opening project…");
        Assert.True(gate.IsBusy);
        Assert.Equal("Opening project…", gate.Message);
        work.Dispose();
        Assert.False(gate.IsBusy);
        Assert.Equal(string.Empty, gate.Message);
    }

    [Fact]
    public void Progress_from_a_worker_thread_raises_Changed_on_the_thread_of_the_gate()
    {
        Recording context = new();
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            BusyGate gate = new();
            using BusyGate.BusyWork work = gate.BeginWork("Exporting…");
            int raised = 0;
            gate.Changed += () => raised++;
            Thread worker = new(() => work.Report(0.5));
            worker.Start();
            worker.Join();
            Assert.Equal(0, raised);   // not raised on the worker thread
            Assert.Single(context.Posted)();
            Assert.Equal(1, raised);
            Assert.Equal(0.5, gate.Progress);
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }

    private sealed class Recording : SynchronizationContext
    {
        public List<Action> Posted { get; } = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (Posted) Posted.Add(() => d(state));
        }
    }

    [Fact]
    public void Ending_twice_does_not_end_other_work()
    {
        BusyGate gate = new();
        IDisposable first = gate.Begin("first");
        using IDisposable second = gate.Begin("second");
        first.Dispose();
        first.Dispose();
        Assert.Equal(1, gate.Count);
        Assert.Equal("second", gate.Message);
    }

    [Fact]
    public void The_message_is_the_newest_work_that_still_runs()
    {
        BusyGate gate = new();
        using IDisposable outer = gate.Begin("outer");
        IDisposable inner = gate.Begin("inner");
        Assert.Equal("inner", gate.Message);
        inner.Dispose();
        Assert.Equal("outer", gate.Message);
    }

    [Fact]
    public void Work_that_ends_in_another_order_leaves_the_right_message()
    {
        BusyGate gate = new();
        IDisposable a = gate.Begin("a");
        using IDisposable b = gate.Begin("b");
        a.Dispose();
        Assert.Equal("b", gate.Message);
    }

    [Fact]
    public void Every_change_is_announced_once_and_a_second_dispose_is_not()
    {
        BusyGate gate = new();
        int changes = 0;
        gate.Changed += () => changes++;
        IDisposable work = gate.Begin("x");
        work.Dispose();
        work.Dispose();
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Work_that_fails_still_frees_the_gate_in_a_using_block()
    {
        BusyGate gate = new();
        try
        {
            using (gate.Begin("x")) throw new InvalidOperationException("failed");
        }
        catch (InvalidOperationException)
        {
        }

        Assert.False(gate.IsBusy);
    }

    [Fact]
    public void Work_that_gave_a_cancel_can_be_cancelled_and_work_without_one_cannot()
    {
        BusyGate gate = new();
        using IDisposable plain = gate.Begin("plain");
        Assert.False(gate.CanCancel);
        gate.RequestCancel();   // nothing to call: nothing happens
        int cancelled = 0;
        using IDisposable cancellable = gate.Begin("cancellable", () => cancelled++);
        Assert.True(gate.CanCancel);
        gate.RequestCancel();
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public void Cancel_goes_to_the_newest_work_and_the_button_follows_what_is_newest()
    {
        BusyGate gate = new();
        int outer = 0, inner = 0;
        using IDisposable first = gate.Begin("outer", () => outer++);
        IDisposable second = gate.Begin("inner", () => inner++);
        gate.RequestCancel();
        Assert.Equal((0, 1), (outer, inner));
        second.Dispose();
        Assert.True(gate.CanCancel);   // the outer work can be cancelled again
        gate.RequestCancel();
        Assert.Equal((1, 1), (outer, inner));
    }

    [Fact]
    public async Task A_token_source_cancel_stops_a_waiting_task_through_the_gate()
    {
        BusyGate gate = new();
        using CancellationTokenSource source = new();
        using IDisposable work = gate.Begin("waiting", source.Cancel);
        Task waiting = Task.Delay(Timeout.Infinite, source.Token);
        gate.RequestCancel();
        await Assert.ThrowsAsync<TaskCanceledException>(() => waiting);
    }
}
