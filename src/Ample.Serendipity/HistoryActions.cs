namespace Ample.Serendipity;

/// <summary>
/// The acts of the history as a person does them in the window: each one asks what it needs (a name, unsaved work, a dangerous act's acceptance), runs, reloads
/// the open files when their text changed and says what happened. The Branches tab and the graph call these and nothing else.
/// </summary>
public interface IHistoryActions
{
    /// <summary>The checkpoint dialog.</summary>
    /// <returns>When it is done or given up.</returns>
    Task CheckpointAsync();

    /// <summary>Saves the open files and makes a checkpoint with a name that is known already; no dialog.</summary>
    /// <param name="message">The name of the checkpoint.</param>
    /// <param name="paths">The changed files that go into it, or null for all of them.</param>
    /// <returns>True when one was made.</returns>
    Task<bool> CheckpointWithAsync(string message, IReadOnlyList<string>? paths = null);

    /// <summary>Asks, and puts all files back as in a revision, as a new checkpoint on the open branch.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>When it is done or given up.</returns>
    Task RestoreRevisionAsync(string nodeId);

    /// <summary>Asks for another name for a branch.</summary>
    /// <param name="line">The branch.</param>
    /// <returns>When it is done or given up.</returns>
    Task RenameLineAsync(string line);

    /// <summary>Goes to a revision: to the branch that ends there, a choice when there are several, or a new branch.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>When it is done or given up.</returns>
    Task GoToNodeAsync(string nodeId);

    /// <summary>Goes to the tip of a branch.</summary>
    /// <param name="line">The branch.</param>
    /// <returns>When it is done or given up.</returns>
    Task GoToLineAsync(string line);

    /// <summary>Asks for a name and makes a branch at a revision.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <param name="andGo">Whether to go there too.</param>
    /// <returns>True when the branch was made (and gone to).</returns>
    Task<bool> ForkFromAsync(string nodeId, bool andGo);

    /// <summary>Asks for a name and tags a revision.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>When it is done or given up.</returns>
    Task TagAsync(string nodeId);

    /// <summary>Asks for a name and makes a branch at the newest revision of the branch that is open, and goes there.</summary>
    /// <returns>True when the branch was made and gone to.</returns>
    Task<bool> ForkHereAsync();

    /// <summary>Asks for a name and tags the newest revision of the branch that is open.</summary>
    /// <returns>When it is done or given up.</returns>
    Task TagHereAsync();

    /// <summary>Asks where a tag goes and moves it (a dangerous act).</summary>
    /// <param name="tag">The tag.</param>
    /// <returns>When it is done or given up.</returns>
    Task MoveTagAsync(string tag);

    /// <summary>Removes a tag (a dangerous act).</summary>
    /// <param name="tag">The tag.</param>
    /// <returns>When it is done or given up.</returns>
    Task RemoveTagAsync(string tag);

    /// <summary>Shows what a branch brings into the open one, asks which side is taken where both changed the same, and merges it.</summary>
    /// <param name="line">The branch, or null: the person says which.</param>
    /// <returns>When it is done or given up.</returns>
    Task MergeAsync(string? line = null);

    /// <summary>Shows what a branch would change in studio and makes it the main branch.</summary>
    /// <param name="line">The branch, or null for the open one (on studio itself the person says which).</param>
    /// <returns>When it is done or given up.</returns>
    Task PromoteAsync(string? line = null);

    /// <summary>Drops a branch (a dangerous act; it can be brought back).</summary>
    /// <param name="line">The branch.</param>
    /// <returns>When it is done or given up.</returns>
    Task DropLineAsync(string line);

    /// <summary>Brings a dropped branch back.</summary>
    /// <param name="line">The branch.</param>
    /// <returns>When it is done.</returns>
    Task BringBackAsync(string line);

    /// <summary>Removes the content of unreachable revisions (a dangerous act).</summary>
    /// <returns>When it is done or given up.</returns>
    Task CleanupAsync();
}
