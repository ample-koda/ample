namespace Ample.Serendipity.Tests;

/// <summary>Protects unsaved edits made during a slow save and preserves save failures.</summary>
public sealed class SaveGuardTests
{
    [Fact]
    public async Task Edits_made_while_the_write_is_pending_prevent_close()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool dirty = false;
        async Task<bool> SaveAsync() { await release.Task; return true; }
        Task<SaveResult> save = SaveGuard.SaveAsync(SaveAsync, () => dirty);
        dirty = true;
        release.SetResult();
        Assert.Equal(SaveResult.Changed, await save);
    }

    [Fact]
    public async Task Failed_writes_are_not_reported_as_successful()
    {
        SaveResult result = await SaveGuard.SaveAsync(() => Task.FromResult(false), () => true);
        Assert.Equal(SaveResult.Failed, result);
    }

    [Fact]
    public async Task A_saved_and_unchanged_document_can_close()
    {
        SaveResult result = await SaveGuard.SaveAsync(() => Task.FromResult(true), () => false);
        Assert.Equal(SaveResult.Saved, result);
    }
}
