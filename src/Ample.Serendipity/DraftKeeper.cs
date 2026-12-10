namespace Ample.Serendipity;

/// <summary>
/// Keeps the recovery draft of one document up to date: after a pause it writes the draft (or removes it when the file has no changes) off the UI thread. Writes can be asked
/// for in quick succession; the newest request wins, so an older write that runs late can never put back a draft that was already removed or replaced.
/// </summary>
/// <param name="drafts">The drafts of the project.</param>
/// <param name="relativePath">The project-relative path of the document.</param>
public sealed class DraftKeeper(RecoveryDrafts drafts, string relativePath)
{
    private readonly object gate = new();
    private long issued;
    private long done;

    /// <summary>Writes the state of the document in the background: a draft when it has changes, no draft when it has none.</summary>
    /// <param name="savedText">The saved text.</param>
    /// <param name="text">The text now.</param>
    /// <param name="dirty">Whether the document has changes.</param>
    /// <returns>The background write (a test waits for it; the Studio does not).</returns>
    public Task KeepLater(string savedText, string text, bool dirty)
    {
        long mine = Interlocked.Increment(ref issued);
        return Task.Run(() => Write(mine, savedText, text, dirty));
    }

    /// <summary>Writes the state of the document now (when the window or the file closes).</summary>
    /// <param name="savedText">The saved text.</param>
    /// <param name="text">The text now.</param>
    /// <param name="dirty">Whether the document has changes.</param>
    /// <returns>True when the draft is written (or correctly absent).</returns>
    public bool KeepNow(string savedText, string text, bool dirty) => Write(Interlocked.Increment(ref issued), savedText, text, dirty);

    private bool Write(long mine, string savedText, string text, bool dirty)
    {
        lock (gate)
        {
            if (mine < done) return true;   // a newer request has already been written
            done = mine;
            if (dirty) return drafts.Save(relativePath, savedText, text, DateTimeOffset.UtcNow);
            drafts.Delete(relativePath);
            return true;
        }
    }
}
