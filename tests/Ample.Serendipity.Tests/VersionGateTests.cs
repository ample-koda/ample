namespace Ample.Serendipity.Tests;

/// <summary>Protects async publication from an edit, newer request or close while work is suspended.</summary>
public sealed class VersionGateTests
{
    [Fact]
    public async Task A_late_older_result_cannot_replace_a_newer_result()
    {
        VersionGate gate = new();
        TaskCompletionSource olderReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource newerReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string? published = null;

        async Task PublishAfterAsync(Task ready, long ticket, string value)
        {
            await ready;
            if (gate.Owns(ticket)) published = value;
        }

        Task older = PublishAfterAsync(olderReady.Task, gate.Next(), "older");
        Task newer = PublishAfterAsync(newerReady.Task, gate.Next(), "newer");
        newerReady.SetResult();
        await newer;
        olderReady.SetResult();
        await older;
        Assert.Equal("newer", published);
    }

    [Fact]
    public void An_edit_or_close_invalidates_an_inflight_check()
    {
        VersionGate gate = new();
        long pending = gate.Next();
        gate.Next();
        Assert.False(gate.Owns(pending));
    }

    [Fact]
    public void A_different_owner_does_not_invalidate_the_original_owner()
    {
        VersionGate songA = new();
        VersionGate songB = new();
        long ticket = songA.Next();
        songB.Next();
        Assert.True(songA.Owns(ticket));
    }
}
