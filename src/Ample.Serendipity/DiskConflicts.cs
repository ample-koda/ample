namespace Ample.Serendipity;

/// <summary>What the Studio finds when it looks at a file that is open and was changed by another program (M13).</summary>
public enum DiskState
{
    /// <summary>Nothing to decide: the file is what the Studio knows, or the person already decided about this text.</summary>
    Same,

    /// <summary>The file changed and the open text has no changes of its own: the new text can simply be loaded.</summary>
    ChangedClean,

    /// <summary>The file changed and the open text has changes too: the person decides which text stays.</summary>
    ChangedDirty,
}

/// <summary>The rule of M13 (no window): when does a changed file need a question.</summary>
public static class DiskConflicts
{
    /// <summary>Decides what to do with an open document after a look at its file.</summary>
    /// <param name="disk">The text in the file now.</param>
    /// <param name="known">The text of the file as the Studio last knew it (read, saved or loaded on purpose).</param>
    /// <param name="text">The text in the editor.</param>
    /// <param name="dirty">Whether the editor has changes that are not saved.</param>
    /// <param name="ignored">The file text the person already chose to ignore, or null.</param>
    /// <returns>The state.</returns>
    public static DiskState Decide(string disk, string known, string text, bool dirty, string? ignored)
    {
        ArgumentNullException.ThrowIfNull(disk);
        if (ignored is not null && string.Equals(disk, ignored, StringComparison.Ordinal)) return DiskState.Same;
        if (string.Equals(disk, text, StringComparison.Ordinal)) return DiskState.Same;   // the editor already shows what is in the file
        if (!dirty) return DiskState.ChangedClean;
        return string.Equals(disk, known, StringComparison.Ordinal) ? DiskState.Same : DiskState.ChangedDirty;
    }
}
